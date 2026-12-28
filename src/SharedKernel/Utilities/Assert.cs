using System.Collections;
using System.Globalization;
using Common.Resources.Messages;

namespace SharedKernel.Utilities;

public static class Assert
{
    public static void NotNull<T>(T obj, string name, string? message = null)
        where T : class
    {
        if (obj is null)
            throw new ArgumentNullException($"{name} : {typeof(T)}", message ?? Diagnostics.ArgumentRequired);
    }

    public static void NotNull<T>(T? obj, string name, string? message = null)
        where T : struct
    {
        if (!obj.HasValue)
            throw new ArgumentNullException($"{name} : {typeof(T)}", message ?? Diagnostics.ArgumentRequired);

    }

    public static void NotEmpty<T>(T obj, string name, string? message = null, T? defaultValue = null)
        where T : class
    {
        if (obj == defaultValue
            || (obj is string str && string.IsNullOrWhiteSpace(str))
            || (obj is IEnumerable list && !list.Cast<object>().Any()))
        {
            throw new ArgumentException(string.IsNullOrEmpty(message)
                ? Diagnostics.ArgumentEmpty
                : string.Format(CultureInfo.CurrentCulture, Diagnostics.ArgumentEmptyWithDetail, message),
                $"{name} : {typeof(T)}");
        }
    }
}