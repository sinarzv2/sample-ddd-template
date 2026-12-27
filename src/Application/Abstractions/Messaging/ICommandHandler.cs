using SharedKernel.Results;
using MediatR;

namespace Application.Abstractions.Messaging;

public interface ICommandHandler<in TRequest> : IRequestHandler<TRequest, FluentResult> where TRequest : IRequest<FluentResult>
{
}

public interface ICommandHandler<in TRequest, TResponse> : IRequestHandler<TRequest, FluentResult<TResponse>> where TResponse : class where TRequest : IRequest<FluentResult<TResponse>>
{
}