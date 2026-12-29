using SharedKernel.Results;

namespace Application.Abstractions.Messaging;

public interface IQueryHandler<in TRequest> where TRequest : IQuery
{
    Task<FluentResult> Handle(TRequest request, CancellationToken cancellationToken = default);
}

public interface IQueryHandler<in TRequest, TResponse> where TRequest : IQuery<TResponse>
{
    Task<FluentResult<TResponse>> Handle(TRequest request, CancellationToken cancellationToken = default);
}
