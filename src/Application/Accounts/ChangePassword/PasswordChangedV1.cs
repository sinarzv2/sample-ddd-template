using System.Text.Json.Serialization;

namespace Application.Accounts.ChangePassword;

public sealed record PasswordChangedV1(Guid EventId, PasswordChangedV1.Body Payload)
{
    public const string MessageType = "identity.password-changed";
    public const int SchemaVersion = 1;

    public sealed record Body(
        [property: JsonPropertyName("userId")] Guid UserId,
        [property: JsonPropertyName("occurredAtUtc")] DateTimeOffset OccurredAtUtc);
}
