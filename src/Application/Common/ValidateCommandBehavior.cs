using Application.Common.Exceptions;
using FluentValidation;
using MediatR;

namespace Application.Common;

public class ValidateCommandBehavior<TRequest, TResponse> : IPipelineBehavior<TRequest, TResponse> where TRequest : notnull
{
    private readonly IList<IValidator<TRequest>> _validators;

    public ValidateCommandBehavior(IList<IValidator<TRequest>> validators)
    {
        _validators = validators;
    }


    public async Task<TResponse> Handle(TRequest request, RequestHandlerDelegate<TResponse> next, CancellationToken cancellationToken)
    {
        var list = new List<string>();
        foreach (var validator in _validators)
        {
            var validation = await validator.ValidateAsync(request, cancellationToken);
            list.AddRange(validation.Errors.Select(ResourceValidationMessage.ForFailure));
        }

        if (list.Any())
            throw new MultiplyMessageException(list);

        return await next(cancellationToken);
    }
}
