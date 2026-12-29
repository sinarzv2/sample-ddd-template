namespace Application.Common.Exceptions;

// The request validation raises this subtype for callers that depend on the original exception type.
public class MultiplyMessageException : MultipleMessageException
{
    public MultiplyMessageException(List<string> messages)
        : base(messages)
    {
    }
}
