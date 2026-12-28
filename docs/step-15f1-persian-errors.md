# Persian failure messages

The neutral resources are Persian. Use the generated properties in
`Common.Resources.Messages` when adding project-owned messages.

| Area | Resource and boundary |
| --- | --- |
| HTTP errors, binding, API versioning and Identity outcomes | `Errors` supplies response text. The API maps framework failures to these messages and retains the negotiated status and response contract. Identity error codes select messages without using the provider descriptions. |
| Command and domain validation | `Validations`, `Errors` and `DataDictionary` supply rule messages and display names. FluentValidation messages designated by `WithResourceMessage` are safe for the validation response. Unmapped failures use `Errors.InvalidRequest`. |
| Startup options | `Diagnostics` supplies option failures. Substitutions contain project-defined configuration keys and section paths. Connection-string and binder details stay out of these failures. |
| Provisioning and seed failures | `Diagnostics` supplies CLI guidance on UTF-8 stderr. The command displays option failures only while reading its own settings. The seed initializers designate resource-backed operator messages with `DataInitializationException.ForOperator`. Other failures receive the generic provisioning message. |
| Identity rehydration, persistence, transaction and cache guards | `Diagnostics` supplies technical exceptions. The HTTP boundary maps unexpected exceptions to `Errors.UnexpectedError`, including exceptions with an inner cause. |
| Domain invariants and assertion utilities | `Diagnostics` supplies messages for thrown guards. Argument names, exception types and result-based validation remain part of their existing contracts. |

Use positional placeholders with known identifiers or display names. Never insert
configuration values, submitted values, provider descriptions or exception details
in public or operator messages. The existing three service registration diagnostics
also have English translations. New 15F1 messages use the Persian neutral fallback.

The scoped source check in `PersianResourceTests` covers direct literals at known
exception, validation, option failure and CLI error sinks. Resource tests check
typed keys and placeholder indexes. Boundary tests exercise CLI stderr and V1 and
V2 HTTP payloads. The source check does not attempt to trace arbitrary variables
through application code.

Structured ILogger and Serilog templates serve log queries and preserve stable
template fields. They are outside the localization check. Framework and provider
messages, including default exception text and standard HTTP reason phrases in
OpenAPI, belong to their respective libraries. Generated code, migrations,
protocol keys, CLI success output and test fixture text are outside the error
inventory. The service-registration factories and aliases are documented in
[Scrutor registration conventions](step-15b-scrutor-registration.md).
