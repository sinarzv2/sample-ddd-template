namespace Infrastructure.Seeding;

public sealed class DataInitializationException : Exception
{
    public DataInitializationException(string message) : base(message) { }
}
