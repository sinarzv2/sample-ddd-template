using System.ComponentModel.DataAnnotations;
using Common.Resources;
using Common.Resources.Messages;

namespace Application.Accounts.Refresh;

public class RefreshTokenRequestDto
{
    [Required(ErrorMessageResourceType = typeof(Validations), ErrorMessageResourceName = nameof(Validations.Required))]
    [Display(ResourceType = typeof(DataDictionary), Name = nameof(DataDictionary.AccessToken))]
    public string? AccessToken { get; set; }
    [Required(ErrorMessageResourceType = typeof(Validations), ErrorMessageResourceName = nameof(Validations.Required))]
    [Display(ResourceType = typeof(DataDictionary), Name = nameof(DataDictionary.RefreshToken))]
    public string? RefreshToken { get; set; }
}
