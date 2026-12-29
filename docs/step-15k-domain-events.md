# Step 15K domain events

The API discovers domain event handlers through `AddApplication`. The
`--migrate`, `--bootstrap`, and `--bootstrap-admin` commands use
`AddApplicationDomainEvents` to discover the same handlers without composing
command and query handlers. Scrutor scans Application for transient
`IDomainEventHandler<TEvent>` implementations and the scoped
`IDomainEventPublisher`.

## Step 15K1 handler registration and decorators

Discovery uses `TryAddEnumerable` to register each pair of closed
`IDomainEventHandler<TEvent>` contract and concrete implementation once.
An existing registration of that pair keeps its lifetime and position.
Different implementations of the same event contract are registered separately.
For explicit handler registrations, use `TryAddEnumerable` with a concrete
implementation descriptor. Register handlers before applying Scrutor decorators.

The publisher resolves the handlers from the current scope on every publish
and invokes them in registration order. Different handlers wrapped by the same
decorator or proxy type each receive the event. This works with Microsoft DI
and with Autofac populated from the same service collection.

## Constructor and handler migration

- Replace an injected `IPublisher` with `IDomainEventPublisher` and call
  `PublishAsync(domainEvent, cancellationToken)`. The internal
  `DomainEventPublisher` now takes the scope's `IServiceProvider`.
- Implement `IDomainEventHandler<TEvent>.HandleAsync` with the concrete event
  and cancellation token. `UserPasswordChangedEventHandler` still takes its
  typed logger. Test recorders can register against the same typed interface.
- `ApplicationDbContext` continues to take `IDomainEventPublisher`. The
  Domain layer continues to expose `IDomainEvent` independently of dispatch.

Publishing selects handlers for the concrete event type. Zero handlers is a
valid case. Handlers run sequentially in registration order, once per concrete
handler registration per publish. The publisher checks cancellation before
dispatch and between handlers and forwards the token. A handler failure stops
the current dispatch. Persistence publishes after a successful save or managed
transaction commit with `CancellationToken.None`, logs publication failures,
and continues attempting later events. Rollback discards queued events.

## Future transactional outbox

1. Stage outbox rows alongside aggregate changes in the same EF Core
   transaction. Keep event identifiers and type mappings stable.
2. Read and claim pending rows using EF Core LINQ and EF-managed updates.
   Dispatch from a worker scope, record completion, and retry transient failures.
3. Make handlers idempotent across retries and verify atomic writes, rollback,
   concurrent processing and recovery using isolated SQL Server.

The existing coupon outbox fixture covers atomic persistence and rollback.
