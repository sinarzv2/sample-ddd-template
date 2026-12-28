using System.Collections;
using System.Globalization;
using System.Reflection;
using System.Resources;
using System.Text;
using System.Text.RegularExpressions;
using Application.Common;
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
        Assert.Equal(Errors.DuplicateUsername, Errors.DublicateUsername);
        Assert.Equal("خطا در دیسریالایز کردن", Errors.Deserilize);
        Assert.Equal("توکن دسترسی", DataDictionary.AccessToken);
        Assert.Equal("توکن تمدید", DataDictionary.RefreshToken);
        AssertResource(Successes.ResourceManager, "Common.Resources.Messages.Successes",
            nameof(Successes.EmailAddressVerified), "نشانی پست الکترونیکی با موفقیت تایید گردید.");
        AssertResource(Validations.ResourceManager, "Common.Resources.Messages.Validations",
            nameof(Validations.Required), "تکمیل {0} الزامی است!");
    }

    [Theory]
    [InlineData("fa-IR")]
    [InlineData("en-US")]
    public void Resources_match_their_typed_keys_and_placeholder_contracts(string cultureName)
    {
        var culture = CultureInfo.GetCultureInfo(cultureName);
        foreach (var (type, manager) in new[]
        {
            (typeof(DataDictionary), DataDictionary.ResourceManager), (typeof(Errors), Errors.ResourceManager),
            (typeof(Validations), Validations.ResourceManager), (typeof(Successes), Successes.ResourceManager)
        })
        {
            var keys = type.GetProperties(BindingFlags.Public | BindingFlags.Static)
                .Where(property => property.PropertyType == typeof(string))
                .Select(property => property.Name).Order();
            var neutral = manager.GetResourceSet(CultureInfo.InvariantCulture, true, false)!;
            Assert.Equal(keys, neutral.Cast<DictionaryEntry>().Select(entry => (string)entry.Key).Order());

            foreach (var key in keys)
            {
                var value = manager.GetString(key, culture);
                Assert.False(string.IsNullOrWhiteSpace(value), $"{type.Name}.{key} is missing for {cultureName}.");
                Assert.Matches("[آ-ی]", value);
                var arity = (type.Name, key) switch
                {
                    (nameof(Validations), nameof(Validations.Range)) => 3,
                    (nameof(Validations), nameof(Validations.FixLengthNumeric) or
                        nameof(Validations.GreaterThanOrEqualTo_FieldValue) or nameof(Validations.GreaterThanOrEqualTo_TwoFields) or
                        nameof(Validations.GreaterThan_FieldValue) or nameof(Validations.GreaterThan_TwoFields) or
                        nameof(Validations.MaxLength) or nameof(Validations.MinLength)) => 2,
                    (nameof(Validations), not nameof(Validations.ConfirmPassword)) => 1,
                    (nameof(Successes), nameof(Successes.SuccessCreate) or nameof(Successes.SuccessDelete) or
                        nameof(Successes.SuccessUpdate)) => 1,
                    _ => 0
                };
                Assert.Equal(arity, CompositeFormat.Parse(value).MinimumArgumentCount);
                var indexes = Regex.Matches(value, @"\{(\d+)\}").Select(m => int.Parse(m.Groups[1].Value)).Distinct().Order();
                Assert.Equal(Enumerable.Range(0, arity), indexes);
            }
        }
    }

    [Fact]
    public void FluentValidation_templates_only_use_display_names_and_rule_limits()
    {
        AssertTokens(ConstantValidation.Required, "PropertyName");
        AssertTokens(ConstantValidation.MaxLength, "PropertyName", "MaxLength");
        AssertTokens(ConstantValidation.MinLength, "PropertyName", "MinLength");
        AssertTokens(ConstantValidation.RegularExpression, "PropertyName");
        AssertTokens(ConstantValidation.Range, "PropertyName", "From", "To");
        AssertTokens(ConstantValidation.InvalidCode, "PropertyName");
        AssertTokens(ConstantValidation.ContainNumber, "PropertyName");
        AssertTokens(ConstantValidation.FixLengthNumeric(11), "PropertyName");
    }

    [Fact]
    public void Public_failure_messages_are_resource_backed()
    {
        var root = new DirectoryInfo(AppContext.BaseDirectory);
        while (root is not null && !File.Exists(Path.Combine(root.FullName, "sample-ddd-template.sln")))
            root = root.Parent;
        Assert.NotNull(root);
        var sources = Path.Combine(root.FullName, "src");

        // Check public message sinks. ILogger/Serilog templates, operational exceptions, CLI diagnostics
        // and schema migrations are internal diagnostics. The HTTP boundary is tested independently.
        var violations = new List<string>();
        foreach (var file in Directory.EnumerateFiles(sources, "*.cs", SearchOption.AllDirectories))
        {
            var path = Path.GetRelativePath(sources, file).Replace('\\', '/');
            if (path.Split('/').Any(part => part is "bin" or "obj" or "Migrations") ||
                path.EndsWith(".Designer.cs", StringComparison.Ordinal))
                continue;

            var source = File.ReadAllText(file);
            var literalAtPublicSink = Regex.IsMatch(source,
                """\b(?:AddErrors?|WithResourceMessage|WithName|BadRequest|Problem|Forbid|Unauthorized)\s*\(\s*(?:(?:detail|title):\s*)?[$@]*["]""");
            var directFluentValidationMessage = path != "Application/Common/ResourceValidationMessage.cs" &&
                Regex.IsMatch(source, @"\.WithMessage\s*\(");
            var unapprovedValidationResource = Regex.Matches(source, @"\.WithResourceMessage\s*\(\s*([^\s();,]+)")
                .Any(match => !Regex.IsMatch(match.Groups[1].Value,
                    @"^(?:ConstantValidation|Errors|Validations)\.\w+$"));
            var rawIdentityDescription = path == "Infrastructure/Identity/IdentityAccounts.cs" &&
                Regex.IsMatch(source, @"\.Description\b");
            if (literalAtPublicSink || directFluentValidationMessage || unapprovedValidationResource || rawIdentityDescription)
                violations.Add(path);
        }

        Assert.Empty(violations);
    }

    private static void AssertTokens(string template, params string[] expected)
    {
        var actual = Regex.Matches(template, @"\{([^{}]+)\}").Select(m => m.Groups[1].Value);
        Assert.Equal(expected.Order(), actual.Order());
    }

    private static void AssertResource(ResourceManager manager, string baseName, string key, string expected)
    {
        Assert.Equal(baseName, manager.BaseName);
        Assert.Equal(expected, manager.GetString(key, CultureInfo.GetCultureInfo("fa-IR")));
    }
}
