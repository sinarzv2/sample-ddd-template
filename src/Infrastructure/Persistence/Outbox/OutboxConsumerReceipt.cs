using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Infrastructure.Persistence.Outbox;

internal sealed record OutboxConsumerReceipt(Guid MessageId, string ConsumerName);

internal sealed class OutboxConsumerReceiptConfiguration : IEntityTypeConfiguration<OutboxConsumerReceipt>
{
    public void Configure(EntityTypeBuilder<OutboxConsumerReceipt> builder)
    {
        builder.ToTable("OutboxConsumerReceipts");
        builder.HasKey(receipt => new { receipt.MessageId, receipt.ConsumerName });
        builder.Property(receipt => receipt.ConsumerName).HasMaxLength(128).IsUnicode(false);
    }
}

internal sealed class PasswordChangedDemoEffect
{
    public long Id { get; init; }
    public Guid MessageId { get; init; }
    public DateTimeOffset OccurredAtUtc { get; init; }
}

internal sealed class PasswordChangedDemoEffectConfiguration : IEntityTypeConfiguration<PasswordChangedDemoEffect>
{
    public void Configure(EntityTypeBuilder<PasswordChangedDemoEffect> builder)
    {
        builder.ToTable("PasswordChangedDemoEffects");
        builder.HasIndex(effect => effect.MessageId);
    }
}
