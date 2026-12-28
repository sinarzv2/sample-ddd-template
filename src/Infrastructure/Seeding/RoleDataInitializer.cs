using System.Globalization;
using Common.Resources.Messages;
using Infrastructure.Identity;
using Domain.Aggregates.Identity;
using Infrastructure.Identity.Persistence;
using Infrastructure.Registration;
using Microsoft.AspNetCore.Identity;

namespace Infrastructure.Seeding;

public sealed class RoleDataInitializer : ISeedingScopedService
{
    private readonly RoleManager<IdentityRoleRecord> _roles;

    public RoleDataInitializer(RoleManager<IdentityRoleRecord> roles) => _roles = roles;

    public async Task InitializeDataAsync()
    {
        foreach (var roleName in new[] { ConstantRoles.Admin, ConstantRoles.User })
        {
            if (await _roles.RoleExistsAsync(roleName))
                continue;

            var role = Role.Create(roleName);
            if (!role.IsSuccess || !(await _roles.CreateAsync(IdentityRoleRecord.FromDomain(role.Data))).Succeeded)
                throw DataInitializationException.ForOperator(string.Format(CultureInfo.CurrentCulture,
                    Diagnostics.BootstrapRoleCreationFailed, roleName));
        }
    }
}
