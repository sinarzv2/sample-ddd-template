namespace Application.Registration;

/// <summary>Validates opt-in service conventions used by the composition roots.</summary>
public static class ServiceConvention
{
    public static bool RequireMatchingInterface(Type implementation, params Type[] markers)
    {
        RequireConcreteService(implementation, markers);

        var matches = implementation.GetInterfaces()
            .Where(contract => contract.Name == "I" + implementation.Name)
            .ToArray();
        if (matches.Length != 1 || markers.Contains(matches[0]))
            throw new InvalidOperationException(
                $"Service '{implementation.FullName}' must implement exactly one non-marker interface named 'I{implementation.Name}'.");

        return true;
    }

    public static bool RequireConcreteService(Type implementation, params Type[] markers)
    {
        if (markers.Count(marker => marker.IsAssignableFrom(implementation)) != 1)
            throw new InvalidOperationException(
                $"Service '{implementation.FullName}' must use exactly one registration marker.");

        if (implementation.ContainsGenericParameters)
            throw new InvalidOperationException(
                $"Service '{implementation.FullName}' must be closed. Register open generics explicitly.");

        return true;
    }
}
