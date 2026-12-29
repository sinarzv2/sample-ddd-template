using Application.Abstractions.Messaging;
using FluentValidation;
using SharedKernel.Results;

namespace Application.Common;

internal sealed class ValidatingCommandHandler<TRequest>(
    ICommandHandler<TRequest> inner, IEnumerable<IValidator<TRequest>> validators)
    : ICommandHandler<TRequest> where TRequest : ICommand
{
    public async Task<FluentResult> Handle(TRequest request, CancellationToken cancellationToken)
    {
        await RequestValidation.ValidateAsync(validators, request, cancellationToken);
        return await inner.Handle(request, cancellationToken);
    }
}

internal sealed class ValidatingCommandHandler<TRequest, TResponse>(
    ICommandHandler<TRequest, TResponse> inner, IEnumerable<IValidator<TRequest>> validators)
    : ICommandHandler<TRequest, TResponse> where TRequest : ICommand<TResponse>
    where TResponse : class
{
    public async Task<FluentResult<TResponse>> Handle(TRequest request, CancellationToken cancellationToken)
    {
        await RequestValidation.ValidateAsync(validators, request, cancellationToken);
        return await inner.Handle(request, cancellationToken);
    }
}
