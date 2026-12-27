using SharedKernel.Results;
using MediatR;

namespace Application.Abstractions.Messaging;

public interface IQueryHandler<in TRequest> : IRequestHandler<TRequest, FluentResult> where TRequest : IRequest<FluentResult>
{
}

public interface IQueryHandler<in TRequest, TResponse> : IRequestHandler<TRequest, FluentResult<TResponse>>  where TRequest : IRequest<FluentResult<TResponse>>
{
}