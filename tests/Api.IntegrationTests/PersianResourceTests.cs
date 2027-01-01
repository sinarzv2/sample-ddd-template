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
    [InlineData("")]
    [InlineData("fa-IR")]
    [InlineData("en-US")]
    public void Resources_match_their_typed_keys_and_placeholder_contracts(string cultureName)
    {
        var culture = CultureInfo.GetCultureInfo(cultureName);
        foreach (var (type, manager) in new[]
        {
            (typeof(DataDictionary), DataDictionary.ResourceManager), (typeof(Errors), Errors.ResourceManager),
            (typeof(Validations), Validations.ResourceManager), (typeof(Successes), Successes.ResourceManager),
            (typeof(Diagnostics), Diagnostics.ResourceManager)
        })
        {
            var properties = type.GetProperties(BindingFlags.Public | BindingFlags.Static)
                .Where(property => property.PropertyType == typeof(string))
                .OrderBy(property => property.Name, StringComparer.Ordinal).ToArray();
            var neutral = manager.GetResourceSet(CultureInfo.InvariantCulture, true, false)!;
            Assert.Equal(properties.Select(property => property.Name),
                neutral.Cast<DictionaryEntry>().Select(entry => (string)entry.Key).Order(StringComparer.Ordinal));

            foreach (var property in properties)
            {
                var key = property.Name;
                var value = manager.GetString(key, culture);
                Assert.False(string.IsNullOrWhiteSpace(value), $"{type.Name}.{key} is missing for {cultureName}.");
                var previousCulture = CultureInfo.CurrentUICulture;
                try
                {
                    CultureInfo.CurrentUICulture = culture;
                    Assert.Equal(value, Assert.IsType<string>(property.GetValue(null)));
                }
                finally
                {
                    CultureInfo.CurrentUICulture = previousCulture;
                }
                // The three pre-existing registration diagnostics have English translations.
                if (!cultureName.StartsWith("en", StringComparison.Ordinal) || key is not
                    (nameof(Diagnostics.ServiceRequiresClosedType) or nameof(Diagnostics.ServiceRequiresMatchingInterface)
                    or nameof(Diagnostics.ServiceRequiresSingleMarker)))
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
                    (nameof(Diagnostics), nameof(Diagnostics.ServiceRequiresMatchingInterface) or
                        nameof(Diagnostics.ConfigurationSettingInvalid) or nameof(Diagnostics.PermissionCacheInvalidationFailed)) => 2,
                    (nameof(Diagnostics), nameof(Diagnostics.DuplicateRequestHandler) or nameof(Diagnostics.ServiceRequiresClosedType) or
                        nameof(Diagnostics.ServiceRequiresSingleMarker) or nameof(Diagnostics.SqlServerConfigurationInvalid) or
                        nameof(Diagnostics.ConfigurationSectionInvalid) or nameof(Diagnostics.BootstrapSettingsRequired) or
                        nameof(Diagnostics.BootstrapRoleCreationFailed) or nameof(Diagnostics.StoredNameInvalid) or
                        nameof(Diagnostics.StoredDiscountCouponDateHasTime) or nameof(Diagnostics.ArgumentEmptyWithDetail) or
                        nameof(Diagnostics.PermissionCacheScriptMissing) or nameof(Diagnostics.PermissionCacheTtlInvalid) or
                        nameof(Diagnostics.PermissionCacheLifetimeOutOfRange) or nameof(Diagnostics.PermissionCacheReadFailed)) => 1,
                    _ => 0
                };
                Assert.Equal(arity, CompositeFormat.Parse(value).MinimumArgumentCount);
                var indexes = Regex.Matches(value, @"\{(\d+)\}").Select(m => int.Parse(m.Groups[1].Value)).Distinct().Order();
                Assert.Equal(Enumerable.Range(0, arity), indexes);
                var arguments = Enumerable.Range(0, arity).Select(index => (object)$"[value-{index}]").ToArray();
                var formatted = string.Format(culture, value, arguments);
                foreach (var argument in arguments)
                    Assert.Contains((string)argument, formatted, StringComparison.Ordinal);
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
    public void Project_failure_messages_are_resource_backed()
    {
        var root = new DirectoryInfo(AppContext.BaseDirectory);
        while (root is not null && !File.Exists(Path.Combine(root.FullName, "sample-ddd-template.sln")))
            root = root.Parent;
        Assert.NotNull(root);
        var sources = Path.Combine(root.FullName, "src");

        // Check literals at known message sinks. ArgumentNullException's first argument is a parameter name.
        // Structured logs and generated files are outside this source check.
        const string literal = """[$@]*["]""";
        const string messageStart = """\s*(?:(?:message|detail|title):\s*)?(?:string\.Format\s*\(\s*(?:CultureInfo\.\w+\s*,\s*)?)?""";
        const string exceptionMessageSink = """\bnew\s+(?:[\w.]+\.)?(?!ArgumentNullException\b)\w*Exception\s*\(""";
        const string argumentNullMessageSink = """\bnew\s+(?:[\w.]+\.)?ArgumentNullException\s*\(\s*(?:[^,;]+,|message:)""";
        const string publicMessageSink = """\b(?:AddErrors?|WithResourceMessage|WithName|BadRequest|Problem|Forbid|Unauthorized)\s*\(""";
        const string operationalMessageSink = """\b(?:(?:Console\.Error\.Write(?:Line)?|DataInitializationException\.ForOperator)\s*\(|(?:StartupSettings\.)?InvalidSettings\s*\(\s*\[)""";
        const string invalidSettingReason = """\bInvalidSetting\s*\(\s*[^,;]+,\s*[^,;]+,\s*(?:reason:\s*)?""";
        var violations = new List<string>();
        foreach (var file in Directory.EnumerateFiles(sources, "*.cs", SearchOption.AllDirectories))
        {
            var path = Path.GetRelativePath(sources, file).Replace('\\', '/');
            if (path.Split('/').Any(part => part is "bin" or "obj" or "Migrations") ||
                path.EndsWith(".Designer.cs", StringComparison.Ordinal))
                continue;

            var source = File.ReadAllText(file);
            var literalAtMessageSink = Regex.IsMatch(source,
                $"(?:{publicMessageSink}|{exceptionMessageSink}|{argumentNullMessageSink}|{operationalMessageSink}){messageStart}{literal}");
            var literalOptionFailure = path == "Api/Common/Startup/StartupSettings.cs" &&
                Regex.IsMatch(source, $@"\berrors\.Add\s*\({messageStart}{literal}");
            var literalElasticsearchReason = path == "Api/Extensions/ElasticsearchLoggingExtensions.cs" &&
                Regex.IsMatch(source, $"{invalidSettingReason}{messageStart}{literal}");
            var literalValidationAttribute = Regex.IsMatch(source, $@"\bErrorMessage\s*=\s*{literal}");
            var rawCliException = Regex.IsMatch(source,
                """\bConsole\.Error\.Write(?:Line)?\s*\(\s*\w+\s*\.\s*(?:Message|ToString|GetType)\b""");
            var directFluentValidationMessage = path != "Application/Common/ResourceValidationMessage.cs" &&
                Regex.IsMatch(source, @"\.WithMessage\s*\(");
            var unapprovedValidationResource = Regex.Matches(source, @"\.WithResourceMessage\s*\(\s*([^\s();,]+)")
                .Any(match => !Regex.IsMatch(match.Groups[1].Value,
                    @"^(?:ConstantValidation|Errors|Validations)\.\w+$"));
            var rawIdentityDescription = path == "Infrastructure/Identity/IdentityAccounts.cs" &&
                Regex.IsMatch(source, @"\.Description\b");
            if (literalAtMessageSink || literalOptionFailure || literalElasticsearchReason || literalValidationAttribute ||
                rawCliException || directFluentValidationMessage || unapprovedValidationResource || rawIdentityDescription)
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
