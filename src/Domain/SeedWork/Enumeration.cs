using System.Reflection;
using System.Diagnostics.CodeAnalysis;
using Common.Resources.Messages;

namespace Domain.SeedWork;

public abstract class Enumeration : IComparable
{
    private readonly string? _name;

    public static IEnumerable<T> GetAll<T>() where T : Enumeration
    {
        var result = typeof(T).GetFields(BindingFlags.Public |
                                         BindingFlags.Static |
                                         BindingFlags.DeclaredOnly)
            .Where(current => current.IsLiteral == false)
            .Select(current => current.GetValue(null))
            .OfType<T>();

        return result;
    }

    private static bool TryParse<TEnumeration>(Func<TEnumeration, bool> predicate, [NotNullWhen(true)] out TEnumeration? enumeration) where TEnumeration : Enumeration
    {
        enumeration = GetAll<TEnumeration>().FirstOrDefault(predicate);

        return enumeration is not null;
    }


    private static TEnumeration? ParseByPredicate<TEnumeration>(Func<TEnumeration, bool> predicate) where TEnumeration : Enumeration
    {
        var matchingItem =
            GetAll<TEnumeration>()
                .FirstOrDefault(predicate);

        return matchingItem;
    }


    public static bool TryGetFromValueOrName<TEnumeration>
        (string? valueOrName, [NotNullWhen(true)] out TEnumeration? enumeration) where TEnumeration : Enumeration
    {
        return TryParse
                   (item => item.Name == valueOrName, out enumeration) ||
               int.TryParse(valueOrName, out var value) &&
               TryParse(item => item.Value == value, out enumeration);
    }


    public static TEnumeration? FromValue<TEnumeration>(int value) where TEnumeration : Enumeration
    {
        var matchingItem =
            ParseByPredicate<TEnumeration>(item => item.Value == value);
        return matchingItem;
    }




    protected Enumeration()
    {
    }

    protected Enumeration(int value, string name)
    {
        Value = value;
        _name = name ?? throw new ArgumentNullException(nameof(name), Diagnostics.ArgumentRequired);
    }

    public int Value { get; }

    public string Name => _name ?? throw new InvalidOperationException(string.Format(Validations.Required, nameof(Name)));

    public override string ToString()
    {
        return Name;
    }

    public override bool Equals(object? anotherObject)
    {
        if (anotherObject is not Enumeration anotherEnumeration)
        {
            return false;
        }

        if (ReferenceEquals(this, anotherObject))
        {
            return true;
        }

        // For EF Core!
        if (GetRealType() != anotherEnumeration.GetRealType())
        {
            return false;
        }

        if (GetType() == anotherEnumeration.GetType())
        {
            return Value == anotherEnumeration.Value;
        }

        return false;
    }

    public int CompareTo(object? otherObject)
    {
        if (otherObject is null)
            return 1;

        if (otherObject is not Enumeration other)
            throw new ArgumentException(Diagnostics.EnumerationComparisonInvalid, nameof(otherObject));

        return Value.CompareTo(other.Value);
    }

    public override int GetHashCode()
    {
        return Value.GetHashCode();
    }

    public static bool operator ==(Enumeration? left, Enumeration? right)
    {
        if (left is null)
        {
            return right is null;
        }

        return left.Equals(right);
    }

    public static bool operator !=(Enumeration? left, Enumeration? right)
    {
        return !(left == right);
    }

    public static bool operator <(Enumeration? left, Enumeration? right)
    {
        return left is null ? right is not null : left.CompareTo(right) < 0;
    }

    public static bool operator <=(Enumeration? left, Enumeration? right)
    {
        return left is null || left.CompareTo(right) <= 0;
    }

    public static bool operator >(Enumeration? left, Enumeration? right)
    {
        return left is not null && left.CompareTo(right) > 0;
    }

    public static bool operator >=(Enumeration? left, Enumeration? right)
    {
        return left is null ? right is null : left.CompareTo(right) >= 0;
    }

    /// <summary>
    /// For EF Core!
    /// </summary>
    private Type GetRealType()
    {
        Type type = GetType();

        if (type.ToString().Contains("Castle.Proxies.") && type.BaseType is { } baseType)
        {
            return baseType;
        }

        return type;
    }
}