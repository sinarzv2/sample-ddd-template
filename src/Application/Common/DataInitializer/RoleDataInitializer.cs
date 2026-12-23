using Common.Constant;
using Domain.Aggregates.Identity;
using Microsoft.AspNetCore.Identity;

namespace Application.Common.DataInitializer;

public sealed class RoleDataInitializer
{
    private readonly RoleManager<Role> _roles;

    public RoleDataInitializer(RoleManager<Role> roles) => _roles = roles;

    public async Task InitializeDataAsync()
    {
        foreach (var roleName in new[] { ConstantRoles.Admin, ConstantRoles.User })
        {
            if (await _roles.RoleExistsAsync(roleName))
                continue;

            var role = Role.Create(roleName);
            if (!role.IsSuccess || !(await _roles.CreateAsync(role.Data)).Succeeded)
                throw new DataInitializationException($"Could not create the required {roleName} role.");
        }
    }
}
