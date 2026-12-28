using Common.Resources.Messages;
using Domain.Aggregates.Identity;
using Domain.Aggregates.Identity.ValueObjects;
using Domain.SharedKernel.ValueObjects;
using Microsoft.AspNetCore.Identity;
using BirthDateValue = Domain.Aggregates.Identity.ValueObjects.BirthDate;

namespace Infrastructure.Identity.Persistence;

public sealed class IdentityUserRecord : IdentityUser<Guid>, IAuditedIdentityRecord
{
    public string FirstName { get; set; } = null!;
    public string LastName { get; set; } = null!;
    public int GenderId { get; set; }
    public DateTime BirthDate { get; set; }
    public bool IsActive { get; set; }
    public string? RefreshTokenDigest { get; set; }
    public DateTime? RefreshTokenExpiresAtUtc { get; set; }

    internal User? DomainEventSource { get; set; }

    public static IdentityUserRecord FromDomain(User user)
    {
        var record = new IdentityUserRecord
        {
            Id = user.Id,
            UserName = user.UserName,
            Email = user.Email,
            PhoneNumber = user.PhoneNumber,
            FirstName = user.FullName.FirstName.Value,
            LastName = user.FullName.LastName.Value,
            GenderId = user.FullName.Gender!.Value,
            BirthDate = user.BirthDate.Value!.Value,
            IsActive = user.IsActive,
            DomainEventSource = user
        };
        record.SetRefreshSession(user.RefreshToken);
        return record;
    }

    public User ToDomain()
    {
        try
        {
            return User.Rehydrate(Id, UserName, Email, PhoneNumber,
                FullName.Rehydrate(GenderId, FirstName, LastName),
                BirthDateValue.Rehydrate(BirthDate), IsActive, ReadRefreshSession());
        }
        catch (ArgumentException exception)
        {
            throw new InvalidOperationException(Diagnostics.StoredIdentityUserInvalid, exception);
        }
    }

    internal void SetRefreshSession(RefreshToken? session)
    {
        RefreshTokenDigest = session?.Digest;
        RefreshTokenExpiresAtUtc = session?.ExpiresAtUtc;
    }

    private RefreshToken? ReadRefreshSession()
    {
        if (RefreshTokenDigest is null && RefreshTokenExpiresAtUtc is null)
            return null;
        if (RefreshTokenDigest is null || RefreshTokenExpiresAtUtc is null)
            throw new ArgumentException(Diagnostics.StoredRefreshSessionIncomplete);

        return RefreshToken.Rehydrate(RefreshTokenDigest, RefreshTokenExpiresAtUtc.Value);
    }
}
