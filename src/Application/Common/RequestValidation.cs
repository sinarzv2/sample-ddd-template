using Application.Common.Exceptions;
using FluentValidation;

namespace Application.Common;

internal static class RequestValidation
{
    public static async Task ValidateAsync<TRequest>(
        IEnumerable<IValidator<TRequest>> validators, TRequest request, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var messages = new List<string>();
        foreach (var validator in validators)
        {
            var validation = await validator.ValidateAsync(request, cancellationToken);
            messages.AddRange(validation.Errors.Select(ResourceValidationMessage.ForFailure));
        }

        cancellationToken.ThrowIfCancellationRequested();
        if (messages.Count > 0)
            throw new MultiplyMessageException(messages);
    }
}
