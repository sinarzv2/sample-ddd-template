using System.Text.Json;
using Application.Accounts.ChangePassword;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;

namespace Infrastructure.Persistence.Outbox;

internal interface IOutboxHandler
{
    Task<OutboxFailureCode?> HandleAsync(OutboxMessage message, CancellationToken cancellationToken);
}

internal sealed class PasswordChangedOutboxHandler(ApplicationDbContext db, ILocalOutboxTransport transport)
    : IOutboxHandler
{
    internal const string ConsumerName = "demo.password-changed";

    public async Task<OutboxFailureCode?> HandleAsync(OutboxMessage message, CancellationToken cancellationToken)
    {
        PasswordChangedV1.Body? payload;
        try
        {
            payload = JsonSerializer.Deserialize<PasswordChangedV1.Body>(message.Payload);
        }
        catch (JsonException)
        {
            return OutboxFailureCode.InvalidPayload;
        }

        if (payload is null || payload.UserId == Guid.Empty || payload.OccurredAtUtc == default)
            return OutboxFailureCode.InvalidPayload;

        var failure = await transport.DeliverAsync(new(message.Id, payload), cancellationToken);
        if (failure is not null)
            return failure;

        var receipts = db.Set<OutboxConsumerReceipt>().AsNoTracking()
            .Where(receipt => receipt.ConsumerName == ConsumerName && receipt.MessageId == message.Id);
        if (await receipts.AnyAsync(cancellationToken))
            return null;

        try
        {
            // The receipt's primary key arbitrates concurrent deliveries in the same transaction as the effect.
            await db.ExecuteInTransactionAsync(async () =>
            {
                db.Add(new OutboxConsumerReceipt(message.Id, ConsumerName));
                db.Add(new PasswordChangedDemoEffect { MessageId = message.Id, OccurredAtUtc = payload.OccurredAtUtc });
                await db.SaveChangesAsync(cancellationToken);
                return true;
            }, saved => saved, cancellationToken);
        }
        catch (DbUpdateException exception) when (exception.InnerException is SqlException { Number: 2601 or 2627 })
        {
            if (!await receipts.AnyAsync(cancellationToken))
                throw;
        }
        return null;
    }
}
