using Application.AccountApplication.Dtos;
using Common.Models;
using Domain.Aggregates.Identity;

namespace Application.Abstractions;

public interface ITokenIssuer
{
    Task<TokenDto> GenerateAsync(User user);
    FluentResult<Guid> GetRefreshSubject(string accessToken);
}
