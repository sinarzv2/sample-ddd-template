using Application.Accounts.Dtos;
using SharedKernel.Results;
using Domain.Aggregates.Identity;

namespace Application.Abstractions;

public interface ITokenIssuer
{
    Task<TokenDto> GenerateAsync(User user);
    FluentResult<Guid> GetRefreshSubject(string accessToken);
}
