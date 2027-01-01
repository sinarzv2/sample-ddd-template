using System.ComponentModel.DataAnnotations;
using System.Reflection;

namespace SharedKernel.Utilities;

public static class EnumExtensions
{
    public static IEnumerable<T> GetEnumValues<T>(this T input) where T : struct
    {
        if (!typeof(T).IsEnum)
            throw new NotSupportedException();

        return Enum.GetValues(input.GetType()).Cast<T>();
    }

    public static IEnumerable<T> GetEnumFlags<T>(this T input) where T : struct
    {
        if (!typeof(T).IsEnum)
            throw new NotSupportedException();

        var flags = (Enum)(object)input;
        foreach (Enum value in Enum.GetValues(typeof(T)))
            if (flags.HasFlag(value))
                yield return (T)(object)value;
    }

    public static string ToDisplay(this Enum value, DisplayProperty property = DisplayProperty.Name)
    {
        Assert.NotNull(value, nameof(value));

        var name = value.ToString();
        var attribute = value.GetType().GetField(name)?.GetCustomAttribute<DisplayAttribute>(false);

        if (attribute == null)
            return name;

        return typeof(DisplayAttribute).GetProperty(property.ToString())?.GetValue(attribute)?.ToString() ?? name;
    }

    public static Dictionary<int, string> ToDictionary(this Enum value)
    {
        return Enum.GetValues(value.GetType()).Cast<Enum>().ToDictionary(p => Convert.ToInt32(p), q => ToDisplay(q));
    }
}

public enum DisplayProperty
{
    Description,
    GroupName,
    Name,
    Prompt,
    ShortName,
    Order
}
