using Microsoft.AspNetCore.Mvc.Filters;

namespace Api.Filters;

public class CustomAuthorizeAttribute : Attribute, IFilterMetadata
{
    public CustomAuthorizeAttribute(string permission) => Permission = permission;

    public string Permission { get; }
    public bool AllowPermissionCaching { get; set; }
}
