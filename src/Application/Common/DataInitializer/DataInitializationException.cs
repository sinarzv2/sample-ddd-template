namespace Application.Common.DataInitializer;

public sealed class DataInitializationException : Exception
{
    public DataInitializationException(string message) : base(message) { }
}
