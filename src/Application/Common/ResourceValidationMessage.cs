using Common.Resources.Messages;
using FluentValidation;
using FluentValidation.Results;

namespace Application.Common;

internal static class ResourceValidationMessage
{
    private static readonly object PublicMessageMarker = new();

    // Opt in only with a resource template that formats display names or rule limits.
    public static IRuleBuilderOptions<T, TProperty> WithResourceMessage<T, TProperty>(
        this IRuleBuilderOptions<T, TProperty> rule, string template)
        => rule.WithMessage(template).WithState(_ => PublicMessageMarker);

    public static string ForFailure(ValidationFailure failure)
        => ReferenceEquals(failure.CustomState, PublicMessageMarker)
            ? failure.ErrorMessage
            : Errors.InvalidRequest;
}
