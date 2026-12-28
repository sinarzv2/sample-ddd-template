using Common.Resources.Messages;
using SharedKernel.Results;
using Domain.Aggregates.Identity.Events;
using Domain.Aggregates.Identity.ValueObjects;
using Domain.SeedWork;
using Domain.SharedKernel.ValueObjects;
using System.Collections;
using System.Collections.ObjectModel;
using System.Text.Json.Serialization;

namespace Domain.Aggregates.Identity;

public sealed class User : IAggregateRoot
{

    [JsonIgnore]
    private readonly List<IDomainEvent> _domainEvents;

    [JsonIgnore]
    public IReadOnlyList<IDomainEvent> DomainEvents { get; }


    public static FluentResult<User> Create(string? username, string? password, string? emailAddress,
        string? phoneNumber, int? gender, string? firstName, string? lastName, DateTime? birthDate)
    {
        var result = new FluentResult<User>();

        var usernameResult = Username.Create(username);

        result.AddErrors(usernameResult.Errors);

        var passwordResult = Password.Create(password);

        result.AddErrors(passwordResult.Errors);

        var emailAddressResult = EmailAddress.Create(emailAddress);

        result.AddErrors(emailAddressResult.Errors);

        var phoneNumberResult = SharedKernel.ValueObjects.PhoneNumber.Create(phoneNumber);

        result.AddErrors(phoneNumberResult.Errors);

        var birthdateResult = BirthDate.Create(birthDate);

        result.AddErrors(birthdateResult.Errors);

        var fullNameResult = FullName.Create(gender, firstName, lastName);

        result.AddErrors(fullNameResult.Errors);

        if (result.IsSuccess == false)
        {
            return result;
        }


        // A new account receives its persistent identity when it is saved.
        result.SetData(new User(Guid.Empty, usernameResult.Data.Value, emailAddressResult.Data.Value,
            phoneNumberResult.Data.Value, fullNameResult.Data, birthdateResult.Data, true, null));
        return result;
    }

    public static User Rehydrate(Guid id, string? userName, string? email, string? phoneNumber,
        FullName fullName, BirthDate birthDate, bool isActive, RefreshToken? refreshToken)
    {
        if (id == Guid.Empty)
            throw new ArgumentException(Diagnostics.PersistentUserIdRequired, nameof(id));
        if (string.IsNullOrWhiteSpace(userName) || userName.Length > Username.MaxLength)
            throw new ArgumentException(Diagnostics.StoredUsernameInvalid, nameof(userName));
        if (fullName?.Gender is null || string.IsNullOrWhiteSpace(fullName.FirstName.Value) ||
            string.IsNullOrWhiteSpace(fullName.LastName.Value))
            throw new ArgumentException(Diagnostics.StoredFullNameInvalid, nameof(fullName));
        if (birthDate?.Value is null)
            throw new ArgumentException(Diagnostics.BirthDateRequired, nameof(birthDate));

        return new User(id, userName, email, phoneNumber, fullName, birthDate, isActive, refreshToken);
    }

    private User(Guid id, string userName, string? email, string? phoneNumber, FullName fullName,
        BirthDate birthDate, bool isActive, RefreshToken? refreshToken)
    {
        _domainEvents = new List<IDomainEvent>();
        DomainEvents = new DomainEventView(_domainEvents);
        Id = id;
        FullName = fullName;
        UserName = userName;
        Email = email;
        PhoneNumber = phoneNumber;
        BirthDate = birthDate;
        IsActive = isActive;
        RefreshToken = refreshToken;
    }

    public Guid Id { get; }
    public string UserName { get; }
    public string? Email { get; }
    public string? PhoneNumber { get; }
    public FullName FullName { get; }
    public BirthDate BirthDate { get; }
    public bool IsActive { get; }
    [JsonIgnore]
    public RefreshToken? RefreshToken { get; private set; }

    public void ClearDomainEvents()
    {
        _domainEvents.Clear();
    }

    public UserPasswordChangedEvent RaisePasswordChangedEvent()
    {
        var domainEvent = new UserPasswordChangedEvent(FullName, Email);
        _domainEvents.Add(domainEvent);
        return domainEvent;
    }

    public void RemoveDomainEvent(IDomainEvent? domainEvent)
    {
        if (domainEvent is not null)
            _domainEvents.Remove(domainEvent);
    }

    public string SetNewRefreshToken(DateTime utcNow)
    {
        var (session, token) = RefreshToken.Create(utcNow);
        RefreshToken = session;
        return token;
    }


    public void RevokeToken()
    {
        RefreshToken = null;
    }

    private sealed class DomainEventView : ReadOnlyCollection<IDomainEvent>, ICollection
    {
        public DomainEventView(List<IDomainEvent> events) : base(events)
        {
        }

        // The default SyncRoot forwards to the backing list.
        object ICollection.SyncRoot => this;
    }
}
