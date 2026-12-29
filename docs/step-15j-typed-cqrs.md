# Step 15J typed CQRS handlers

The Account controllers receive one typed command handler per action.
`RequestPermissionLookup` receives the typed claims query handler. New
command and query handlers go in Application and implement the appropriate
`ICommandHandler` or `IQueryHandler` interface. Use the one-parameter interface
for `FluentResult` and the two-parameter interface for `FluentResult<T>`.

Before 15J, MediatR discovered the concrete request handlers and ran validation
before invoking them. Validation awaited each validator in registration order,
collected resource-backed messages in failure order, and threw
`MultiplyMessageException`, a subtype of `MultipleMessageException`, before
running the handler on invalid input. The request token went to validation and
to the handler. With no validators, the handler ran directly. The coupon
summary query covered cancellation before database access.

Application now uses a layer-local Scrutor scan for closed handler contracts.
The registration strategy rejects conflicts for the same request type. Scrutor
applies one decorator to each registered handler. The decorator awaits
FluentValidation with the caller's token, retains message order and exception
type, and checks cancellation before validation and before invoking the handler.
An empty validator collection permits a live request to proceed. MediatR's
publisher and notification handlers support domain events in the API and CLI.
The CLI composes only the domain event services from Application.

The HTTP contracts retain their existing bindings and response bodies. V1
accepts form login and returns the token DTO for successful login, a result
envelope for successful refresh, and HTTP 204 for successful register, change
password, and revoke. V2 accepts JSON login and returns result envelopes
with HTTP 200 on success. The existing middleware formats validation failures
for each API version.
