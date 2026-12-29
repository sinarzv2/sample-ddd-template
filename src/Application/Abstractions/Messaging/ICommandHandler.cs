using SharedKernel.Results;

namespace Application.Abstractions.Messaging;

public interface ICommandHandler<in TRequest> where TRequest : ICommand
{
    Task<FluentResult> Handle(TRequest request, CancellationToken cancellationToken = default);
}

public interface ICommandHandler<in TRequest, TResponse> where TRequest : ICommand<TResponse> where TResponse : class
{
    Task<FluentResult<TResponse>> Handle(TRequest request, CancellationToken cancellationToken = default);
}
