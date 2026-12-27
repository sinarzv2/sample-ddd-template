namespace Domain.SeedWork;

public abstract class ValueObject
{
    public static bool operator ==(ValueObject? leftObject, ValueObject? rightObject) =>
        object.Equals(leftObject, rightObject);

    public static bool operator !=(ValueObject? leftObject, ValueObject? rightObject) =>
        !(leftObject == rightObject);

    protected abstract IEnumerable<object?> GetEqualityComponents();

    public override bool Equals(object? anotherObject) =>
        ReferenceEquals(this, anotherObject) ||
        (anotherObject is ValueObject other && GetType() == other.GetType() &&
         GetEqualityComponents().SequenceEqual(other.GetEqualityComponents()));

    public override int GetHashCode()
    {
        var hash = new HashCode();
        hash.Add(GetType());
        foreach (var component in GetEqualityComponents())
            hash.Add(component);

        return hash.ToHashCode();
    }
}
