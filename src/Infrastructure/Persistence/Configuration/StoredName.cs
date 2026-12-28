using System.Globalization;
using Common.Resources.Messages;
using Domain.SharedKernel.ValueObjects;

namespace Infrastructure.Persistence.Configuration;

internal static class StoredName
{
    public static Name Read(string value, string property)
    {
        var result = Name.Create(value);
        if (!result.IsSuccess || !string.Equals(value, result.Data.Value, StringComparison.Ordinal))
            throw new InvalidOperationException(string.Format(CultureInfo.CurrentCulture,
                Diagnostics.StoredNameInvalid, property));

        return result.Data;
    }
}
