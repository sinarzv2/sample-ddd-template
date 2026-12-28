using System.Globalization;
using Common.Resources.Messages;

namespace Application.Registration;

/// <summary>Validates opt-in service conventions used by the composition roots.</summary>
public static class ServiceConvention
{
    public static bool RequireMatchingInterface(Type implementation, params Type[] markers)
    {
        RequireConcreteService(implementation, markers);

        var requiredInterfaceName = "I" + implementation.Name;
        var matches = implementation.GetInterfaces()
            .Where(contract => contract.Name == requiredInterfaceName)
            .ToArray();
        if (matches.Length != 1 || markers.Contains(matches[0]))
            throw new InvalidOperationException(string.Format(CultureInfo.CurrentCulture,
                Diagnostics.ServiceRequiresMatchingInterface, implementation.FullName, requiredInterfaceName));

        return true;
    }

    public static bool RequireConcreteService(Type implementation, params Type[] markers)
    {
        if (markers.Count(marker => marker.IsAssignableFrom(implementation)) != 1)
            throw new InvalidOperationException(string.Format(CultureInfo.CurrentCulture,
                Diagnostics.ServiceRequiresSingleMarker, implementation.FullName));

        if (implementation.ContainsGenericParameters)
            throw new InvalidOperationException(string.Format(CultureInfo.CurrentCulture,
                Diagnostics.ServiceRequiresClosedType, implementation.FullName));

        return true;
    }
}
