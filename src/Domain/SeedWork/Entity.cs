using System.Runtime.CompilerServices;

namespace Domain.SeedWork;

public abstract class Entity : IEntity
{
    protected Entity()
    {
        Id = Guid.NewGuid();
    }

    public Guid Id { get; init; }

    public bool IsTransient() => Id == Guid.Empty;

    public override bool Equals(object? obj) =>
        ReferenceEquals(this, obj) ||
        (obj is Entity other && GetType() == other.GetType() && !IsTransient() && Id == other.Id);

    public override int GetHashCode() =>
        IsTransient() ? RuntimeHelpers.GetHashCode(this) : HashCode.Combine(GetType(), Id);

    public static bool operator ==(Entity? left, Entity? right) => object.Equals(left, right);

    public static bool operator !=(Entity? left, Entity? right) => !(left == right);
}
