namespace Infrastructure.Seeding;

public sealed class DataInitializationException : Exception
{
    public DataInitializationException(string message) : base(message) { }

    public string? OperatorMessage { get; private init; }

    internal static DataInitializationException ForOperator(string message) =>
        new(message) { OperatorMessage = message };
}
