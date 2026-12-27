using SharedKernel.Results;
using MediatR;

namespace Application.Abstractions.Messaging;

public interface IQuery : IRequest<FluentResult>
{
}

public interface IQuery<TResponse> : IRequest<FluentResult<TResponse>>
{
}