using System.Text.Json;
using SharedKernel.Results;

namespace Domain.Tests.SharedKernel;

public sealed class FluentResultTests
{
    [Fact]
    public void Errors_are_normalized_and_success_is_restored_after_the_last_error_is_removed()
    {
        var result = new FluentResult();
        result.AddErrors(["  نام  كاربری ", "نام کاربری", "رمز عبور"]);

        Assert.False(result.IsSuccess);
        Assert.Equal(["نام کاربری", "رمز عبور"], result.Errors);
        result.RemoveError(" نام كاربری ");
        Assert.False(result.IsSuccess);
        Assert.Equal("رمز عبور", Assert.Single(result.Errors));
        result.RemoveError("رمز عبور");
        Assert.True(result.IsSuccess);
        Assert.Empty(result.Errors);

        result.AddError("توکن");
        result.CleareErrorMessages();
        Assert.True(result.IsSuccess);
        Assert.Empty(result.Errors);
    }

    [Fact]
    public void Success_messages_and_payload_can_be_updated_independently()
    {
        var result = new FluentResult<string>();
        Assert.Same(result, result.Success("initial", "  تایيد شد "));
        result.AddSuccess("تایید شد");
        result.AddSuccesses(["ذخیره شد", "ارسال شد"]);
        Assert.Equal(["تایید شد", "ذخیره شد", "ارسال شد"], result.Successes);

        result.RemoveSuccess("  ذخیره شد ");
        result.SetData("updated");
        Assert.Equal(["تایید شد", "ارسال شد"], result.Successes);
        result.CleareSuccessMessages();
        Assert.Empty(result.Successes);
        Assert.Equal("updated", result.Data);
        Assert.True(result.IsSuccess);
    }

    [Fact]
    public void Serialization_omits_a_missing_payload_and_includes_a_present_payload()
    {
        var result = new FluentResult<string>();
        using var missing = JsonDocument.Parse(JsonSerializer.Serialize(result));
        Assert.False(missing.RootElement.TryGetProperty("Data", out _));

        result.SetData("sample");
        using var present = JsonDocument.Parse(JsonSerializer.Serialize(result));
        Assert.Equal("sample", present.RootElement.GetProperty("Data").GetString());
    }
}
