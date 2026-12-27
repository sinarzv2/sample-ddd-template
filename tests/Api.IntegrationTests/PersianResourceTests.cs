using System.Globalization;
using System.Resources;
using Common.Resources;
using Common.Resources.Messages;
using Xunit;

namespace Api.IntegrationTests;

public sealed class PersianResourceTests
{
    [Fact]
    public void Generated_resource_managers_resolve_the_original_persian_resources()
    {
        AssertResource(DataDictionary.ResourceManager, "Common.Resources.DataDictionary",
            nameof(DataDictionary.Username), "نام کاربری");
        AssertResource(Errors.ResourceManager, "Common.Resources.Messages.Errors",
            nameof(Errors.InvalidToken), "توکن معتبر نمی باشد.");
        const string authorizationFailed = "شما مجوز دسترسی ندارید.";
        AssertResource(Errors.ResourceManager, "Common.Resources.Messages.Errors",
            nameof(Errors.AuthorizationFailed), authorizationFailed);
        AssertResource(Errors.ResourceManager, "Common.Resources.Messages.Errors",
            nameof(Errors.AuthorizationFaild), authorizationFailed);
        Assert.Equal(authorizationFailed, Errors.AuthorizationFailed);
        Assert.Equal(authorizationFailed, Errors.AuthorizationFaild);
        AssertResource(Successes.ResourceManager, "Common.Resources.Messages.Successes",
            nameof(Successes.EmailAddressVerified), "نشانی پست الکترونیکی با موفقیت تایید گردید.");
        AssertResource(Validations.ResourceManager, "Common.Resources.Messages.Validations",
            nameof(Validations.Required), "تکمیل {0} الزامی است!");
    }

    private static void AssertResource(ResourceManager manager, string baseName, string key, string expected)
    {
        Assert.Equal(baseName, manager.BaseName);
        Assert.Equal(expected, manager.GetString(key, CultureInfo.GetCultureInfo("fa-IR")));
    }
}
