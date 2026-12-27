namespace Application.Common.Exceptions;

public class MultipleMessageException : Exception
{
    public MultipleMessageException(List<string> messages)
    {
        Messages = messages;
    }

    public List<string> Messages { get; set; }
}
