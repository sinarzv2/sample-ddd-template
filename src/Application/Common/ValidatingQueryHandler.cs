using Application.Abstractions.Messaging;
using FluentValidation;
using SharedKernel.Results;

namespace Application.Common;

internal sealed class ValidatingQueryHandler<TRequest>(
    IQueryHandler<TRequest> inner, IEnumerable<IValidator<TRequest>> validators)
    : IQueryHandler<TRequest> where TRequest : IQuery
{
    public async Task<FluentResult> Handle(TRequest request, CancellationToken cancellationToken)
    {
        await RequestValidation.ValidateAsync(validators, request, cancellationToken);
        return await inner.Handle(request, cancellationToken);
    }
}

internal sealed class ValidatingQueryHandler<TRequest, TResponse>(
    IQueryHandler<TRequest, TResponse> inner, IEnumerable<IValidator<TRequest>> validators)
    : IQueryHandler<TRequest, TResponse> where TRequest : IQuery<TResponse>
{
    public async Task<FluentResult<TResponse>> Handle(TRequest request, CancellationToken cancellationToken)
    {
        await RequestValidation.ValidateAsync(validators, request, cancellationToken);
        return await inner.Handle(request, cancellationToken);
    }
}
