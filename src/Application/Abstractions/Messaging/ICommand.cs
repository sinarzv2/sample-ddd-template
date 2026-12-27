using SharedKernel.Results;
using MediatR;

namespace Application.Abstractions.Messaging;

public interface ICommand : IRequest<FluentResult>
{
}

public interface ICommand<TResponse> : IRequest<FluentResult<TResponse>> where TResponse : class
{
}