using System.Data.Common;
using System.Diagnostics;
using System.Diagnostics.Metrics;
using System.Text.Json;
using Application.Abstractions;
using Application.Accounts.ChangePassword;
using Infrastructure;
using Infrastructure.Persistence;
using Infrastructure.Persistence.Outbox;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Moq;
using Xunit;

namespace Infrastructure.IntegrationTests;

// The expired-owner scenario listens to the process-wide outbox meter.
[Collection(nameof(DisposableRedisCollection))]
public sealed class OutboxDispatcherTests(ITestOutputHelper output)
{
    private static readonly OutboxPolicy Policy = new()
    {
        BatchSize = 2,
        PollInterval = TimeSpan.FromMilliseconds(30),
        MaxAttempts = 3
    };

    [PersistenceSqlServerFact]
    public Task Two_workers_claim_disjoint_batches_and_deliver_without_an_open_transaction() =>
        WithDatabase(async (connection, database, clock) =>
        {
            var messages = Enumerable.Range(0, 12).Select(_ => Message(clock)).ToArray();
            await Seed(database, messages);
            var entered = Signal();
            var release = Signal();
            var firstProbe = new TransactionProbe();
            var secondProbe = new TransactionProbe();
            var endpointBuilder = WebApplication.CreateSlimBuilder();
            endpointBuilder.Logging.ClearProviders();
            endpointBuilder.WebHost.UseUrls("http://127.0.0.1:0");
            await using var endpoint = endpointBuilder.Build();
            endpoint.MapPost("/", async (CancellationToken token) =>
            {
                entered.TrySetResult();
                await release.Task.WaitAsync(token);
                return Results.NoContent();
            });
            await endpoint.StartAsync();
            using var client = new HttpClient { BaseAddress = new Uri(Assert.Single(endpoint.Urls)) };
            var first = new RecordingTransport(firstProbe, async (_, token) =>
            {
                using var response = await client.PostAsync("/", null, token);
                response.EnsureSuccessStatusCode();
                return null;
            });
            var second = new RecordingTransport(secondProbe);
            using var worker1 = BuildWorker(connection, clock, first, firstProbe);
            using var worker2 = BuildWorker(connection, clock, second, secondProbe);

            await worker1.StartAsync();
            try
            {
                await entered.Task.WaitAsync(TimeSpan.FromSeconds(10));
                Assert.Equal(0, firstProbe.Open);
                await worker2.StartAsync();
                await Eventually(async () => (await Read(database)).Count(row => row.ProcessedAtUtc != null) == 10);
                Assert.Equal(0, firstProbe.Open);
                release.TrySetResult();
                await Eventually(async () => (await Read(database)).All(row => row.ProcessedAtUtc != null));

                Assert.Equal(2, first.Deliveries.Length);
                Assert.Equal(10, second.Deliveries.Length);
                Assert.Equal(messages.Select(row => row.Id).Order(), first.Deliveries.Concat(second.Deliveries).Order());
                Assert.False(first.SawOpenTransaction || second.SawOpenTransaction);
                Assert.True(firstProbe.Started > 0 && secondProbe.Started > 0);
            }
            finally
            {
                release.TrySetResult();
                await worker2.StopAsync();
                await worker1.StopAsync();
            }
        });

    [PersistenceSqlServerFact]
    public Task Concurrent_claims_of_the_same_due_row_have_one_winner() =>
        WithDatabase(async (connection, database, clock) =>
        {
            var message = Message(clock);
            await Seed(database, message);
            var competingUpdates = new ClaimUpdateBarrier();
            using var first = BuildWorker(connection, clock, new LocalOutboxTransport(), competingUpdates);
            using var second = BuildWorker(connection, clock, new LocalOutboxTransport(), competingUpdates);
            await using var firstScope = first.Services.CreateAsyncScope();
            await using var secondScope = second.Services.CreateAsyncScope();
            using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(10));

            var claims = await Task.WhenAll(
                firstScope.ServiceProvider.GetRequiredService<IOutboxStore>().ClaimAsync(deadline.Token),
                secondScope.ServiceProvider.GetRequiredService<IOutboxStore>().ClaimAsync(deadline.Token));
            var winner = Assert.Single(claims, claim => claim.Messages.Length == 1);
            Assert.Equal(2, competingUpdates.Arrivals);
            Assert.Equal(message.Id, Assert.Single(winner.Messages).Id);
            Assert.Equal(winner.Owner, Assert.Single(await Read(database)).LeaseOwner);
        });

    [PersistenceSqlServerFact]
    public Task Concurrent_consumer_duplicates_commit_one_receipt_and_one_effect() =>
        WithDatabase(async (connection, database, clock) =>
        {
            var message = Message(clock);
            var saves = new ConsumerSaveBarrier();
            var transport = new LocalOutboxTransport();
            using var worker = BuildWorker(connection, clock, transport, saves);
            await using var first = worker.Services.CreateAsyncScope();
            await using var second = worker.Services.CreateAsyncScope();
            using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(10));

            var key = (message.Type, message.SchemaVersion);
            var outcomes = await Task.WhenAll(
                first.ServiceProvider.GetRequiredKeyedService<IOutboxHandler>(key).HandleAsync(message, deadline.Token),
                second.ServiceProvider.GetRequiredKeyedService<IOutboxHandler>(key).HandleAsync(message, deadline.Token));

            Assert.All(outcomes, outcome => Assert.Null(outcome));
            Assert.Equal(2, saves.Arrivals);
            Assert.Equal(new[] { message.Id, message.Id }, transport.Snapshot());
            await AssertOneEffect(database, message.Id);
        });

    [PersistenceSqlServerFact]
    public Task Crash_before_delivery_recovers_only_after_expiry_and_fences_the_old_owner() =>
        WithDatabase(async (connection, database, clock) =>
        {
            var message = Message(clock);
            await Seed(database, message);
            using var abandoned = BuildWorker(connection, clock, new LocalOutboxTransport());
            OutboxClaim claim;
            await using (var scope = abandoned.Services.CreateAsyncScope())
                claim = await scope.ServiceProvider.GetRequiredService<IOutboxStore>().ClaimAsync(default);
            Assert.Equal(message.Id, Assert.Single(claim.Messages).Id);

            var recorder = new LocalOutboxTransport();
            using var replacement = BuildWorker(connection, clock, recorder);
            await using (var scope = replacement.Services.CreateAsyncScope())
            {
                var store = scope.ServiceProvider.GetRequiredService<IOutboxStore>();
                Assert.Empty((await store.ClaimAsync(default)).Messages);
                clock.Advance(Policy.LeaseDuration + TimeSpan.FromSeconds(1));
                Assert.False(await store.CompleteAsync(message, claim.Owner, null, default));
            }

            await replacement.StartAsync();
            try
            {
                await Eventually(async () => Assert.Single(await Read(database)).ProcessedAtUtc != null);
                Assert.Equal(message.Id, Assert.Single(recorder.Snapshot()));
                await using var scope = abandoned.Services.CreateAsyncScope();
                Assert.False(await scope.ServiceProvider.GetRequiredService<IOutboxStore>()
                    .CompleteAsync(message, claim.Owner, OutboxFailureCode.Rejected, default));
                Assert.Null(Assert.Single(await Read(database)).LastFailureCode);
            }
            finally
            {
                await replacement.StopAsync();
            }
        });

    [PersistenceSqlServerFact]
    public Task Crash_after_delivery_before_acknowledgement_redelivers_with_one_durable_effect() =>
        WithDatabase(async (connection, database, clock) =>
        {
            var message = Message(clock);
            await Seed(database, message);
            var acknowledgement = Signal();
            var firstTransport = new LocalOutboxTransport();
            using var worker = BuildWorker(connection, clock, firstTransport, beforeAcknowledgement: acknowledgement);
            await worker.StartAsync();
            try
            {
                await acknowledgement.Task.WaitAsync(TimeSpan.FromSeconds(10));
                var pending = Assert.Single(await Read(database));
                Assert.NotNull(pending.LeaseOwner);
                Assert.Null(pending.ProcessedAtUtc);
                Assert.Equal(0, pending.AttemptCount);
                await AssertOneEffect(database, message.Id);
            }
            finally
            {
                await worker.StopAsync();
            }

            var secondTransport = new LocalOutboxTransport();
            using var replacement = BuildWorker(connection, clock, secondTransport);
            clock.Advance(Policy.LeaseDuration + TimeSpan.FromSeconds(1));
            await replacement.StartAsync();
            try
            {
                await Eventually(async () => Assert.Single(await Read(database)).ProcessedAtUtc != null);
                Assert.Equal(message.Id, Assert.Single(firstTransport.Snapshot()));
                Assert.Equal(message.Id, Assert.Single(secondTransport.Snapshot()));
                await AssertOneEffect(database, message.Id);
            }
            finally
            {
                await replacement.StopAsync();
            }
        });

    [PersistenceSqlServerFact]
    public Task Retry_jitter_is_bounded_poison_is_terminal_and_replay_preserves_the_message_id() =>
        WithDatabase(async (connection, database, clock) =>
        {
            var transient = Message(clock);
            var exhausted = Message(clock);
            var rejected = Message(clock);
            var unknown = Message(clock, type: "example.unknown");
            var newer = Message(clock, version: 2);
            var invalid = Message(clock, payload: "{}");
            await Seed(database, transient, exhausted, rejected, unknown, newer, invalid);

            var successfulTransport = new LocalOutboxTransport();
            var transport = new RecordingTransport(new(), (message, token) =>
            {
                if (message.EventId == exhausted.Id)
                    throw new TimeoutException();
                if (message.EventId == rejected.Id)
                    return Task.FromResult<OutboxFailureCode?>(OutboxFailureCode.Rejected);
                return successfulTransport.DeliverAsync(message, token);
            }, failOnce: transient.Id);
            using var worker = BuildWorker(connection, clock, transport);
            await worker.StartAsync();
            try
            {
                await Eventually(async () => (await Read(database)).All(row => row.AttemptCount == 1));
                var rows = (await Read(database)).ToDictionary(row => row.Id);
                var now = clock.GetUtcNow();
                foreach (var message in new[] { transient, exhausted })
                {
                    var retry = rows[message.Id];
                    Assert.Equal(OutboxFailureCode.DeliveryFailed, retry.LastFailureCode);
                    Assert.Null(retry.DeadLetteredAtUtc);
                    Assert.InRange(retry.NextAttemptAtUtc - now, TimeSpan.FromSeconds(1), TimeSpan.FromSeconds(2));
                }

                Assert.Equal(OutboxFailureCode.Rejected, rows[rejected.Id].LastFailureCode);
                Assert.Equal(OutboxFailureCode.UnknownContract, rows[unknown.Id].LastFailureCode);
                Assert.Equal(OutboxFailureCode.UnknownContract, rows[newer.Id].LastFailureCode);
                Assert.Equal(OutboxFailureCode.InvalidPayload, rows[invalid.Id].LastFailureCode);
                Assert.All(new[] { rejected, unknown, newer, invalid }, row => Assert.NotNull(rows[row.Id].DeadLetteredAtUtc));
                Assert.DoesNotContain(transport.Deliveries, id => id == unknown.Id || id == newer.Id || id == invalid.Id);

                clock.Advance(TimeSpan.FromSeconds(2));
                await Eventually(async () => (await Read(database)).Single(row => row.Id == exhausted.Id).AttemptCount == 2);
                await Eventually(async () => (await Read(database)).Single(row => row.Id == transient.Id).ProcessedAtUtc != null);
                clock.Advance(TimeSpan.FromSeconds(4));
                await Eventually(async () => (await Read(database)).Single(row => row.Id == exhausted.Id).DeadLetteredAtUtc != null);
                rows = (await Read(database)).ToDictionary(row => row.Id);
                Assert.Equal(Policy.MaxAttempts, rows[exhausted.Id].AttemptCount);
                Assert.Equal(2, rows[transient.Id].AttemptCount);
                Assert.Null(rows[transient.Id].LastFailureCode);
            }
            finally
            {
                await worker.StopAsync();
            }

            await using (var scope = worker.Services.CreateAsyncScope())
            {
                var replay = scope.ServiceProvider.GetRequiredService<IOutboxReplay>();
                Assert.False(await replay.ReplayAsync(transient.Id, default));
                Assert.True(await replay.ReplayAsync(rejected.Id, default));
                Assert.False(await replay.ReplayAsync(rejected.Id, default));
            }

            var replayed = (await Read(database)).Single(row => row.Id == rejected.Id);
            Assert.Null(replayed.DeadLetteredAtUtc);
            Assert.Null(replayed.LastFailureCode);
            Assert.Equal(0, replayed.AttemptCount);
            Assert.Equal(rejected.Payload, replayed.Payload);
            using var replacement = BuildWorker(connection, clock, successfulTransport);
            await replacement.StartAsync();
            try
            {
                await Eventually(async () => (await Read(database)).Single(row => row.Id == rejected.Id).ProcessedAtUtc != null);
                Assert.Equal(new[] { transient.Id, rejected.Id }, successfulTransport.Snapshot());
                await AssertOneEffect(database, rejected.Id);
            }
            finally
            {
                await replacement.StopAsync();
            }
        });

    [PersistenceSqlServerFact]
    public Task Shutdown_cancels_delivery_and_leaves_unacknowledged_rows_recoverable() =>
        WithDatabase(async (connection, database, clock) =>
        {
            var messages = new[] { Message(clock), Message(clock) };
            await Seed(database, messages);
            var entered = Signal();
            var canceled = Signal();
            var transport = new RecordingTransport(new(), async (_, token) =>
            {
                entered.TrySetResult();
                try
                {
                    await Task.Delay(Timeout.InfiniteTimeSpan, token);
                    return null;
                }
                finally
                {
                    if (token.IsCancellationRequested)
                        canceled.TrySetResult();
                }
            });
            using var worker = BuildWorker(connection, clock, transport);
            await worker.StartAsync();
            try
            {
                await entered.Task.WaitAsync(TimeSpan.FromSeconds(10));
            }
            finally
            {
                using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(5));
                await worker.StopAsync(deadline.Token);
            }
            await canceled.Task.WaitAsync(TimeSpan.FromSeconds(1));
            Assert.Single(transport.Deliveries);
            Assert.All(await Read(database), row =>
            {
                Assert.Null(row.ProcessedAtUtc);
                Assert.Null(row.LastFailureCode);
                Assert.NotNull(row.LeaseOwner);
                Assert.Equal(0, row.AttemptCount);
            });

            var recorder = new LocalOutboxTransport();
            using var replacement = BuildWorker(connection, clock, recorder);
            clock.Advance(Policy.LeaseDuration + TimeSpan.FromSeconds(1));
            await replacement.StartAsync();
            try
            {
                await Eventually(async () => (await Read(database)).All(row => row.ProcessedAtUtc != null));
                Assert.Equal(messages.Select(row => row.Id).Order(), recorder.Snapshot().Order());
            }
            finally
            {
                await replacement.StopAsync();
            }
        });

    [PersistenceSqlServerFact]
    public Task Slow_delivery_past_lease_expiry_cannot_acknowledge_after_replacement() =>
        WithDatabase(async (connection, database, clock) =>
        {
            var message = Message(clock);
            await Seed(database, message);
            var entered = Signal();
            var release = Signal();
            var oldTransport = new RecordingTransport(new(), async (_, _) =>
            {
                entered.TrySetResult();
                await release.Task.WaitAsync(TimeSpan.FromSeconds(30));
                return null;
            });
            var leaseLost = Signal();
            using var meter = new MeterListener
            {
                InstrumentPublished = (instrument, listener) =>
                {
                    if (instrument.Meter.Name == OutboxDispatcher.MeterName && instrument.Name == "outbox.lost_leases")
                        listener.EnableMeasurementEvents(instrument);
                }
            };
            meter.SetMeasurementEventCallback<long>((_, value, _, _) =>
            {
                if (value > 0)
                    leaseLost.TrySetResult();
            });
            meter.Start();

            var replacementTransport = new LocalOutboxTransport();
            using var first = BuildWorker(connection, clock, oldTransport);
            using var replacement = BuildWorker(connection, clock, replacementTransport);
            await first.StartAsync();
            try
            {
                await entered.Task.WaitAsync(TimeSpan.FromSeconds(10));
                var leased = Assert.Single(await Read(database));
                Assert.NotNull(leased.LeaseOwner);
                Assert.NotNull(leased.LeaseExpiresAtUtc);
                clock.Advance(leased.LeaseExpiresAtUtc.Value - clock.GetUtcNow() + TimeSpan.FromSeconds(1));
                await replacement.StartAsync();
                await Eventually(async () => (await Read(database)).Single().ProcessedAtUtc is not null);
                var acknowledged = Assert.Single(await Read(database));
                Assert.Equal(1, acknowledged.AttemptCount);
                Assert.Null(acknowledged.LeaseOwner);
                Assert.Equal(message.Id, Assert.Single(replacementTransport.Snapshot()));

                release.TrySetResult();
                await leaseLost.Task.WaitAsync(TimeSpan.FromSeconds(10));
                var final = Assert.Single(await Read(database));
                Assert.Equal(acknowledged.ProcessedAtUtc, final.ProcessedAtUtc);
                Assert.Equal(acknowledged.AttemptCount, final.AttemptCount);
                Assert.Equal(message.Id, Assert.Single(oldTransport.Deliveries));
                await AssertOneEffect(database, message.Id);
            }
            finally
            {
                release.TrySetResult();
                await first.StopAsync();
                await replacement.StopAsync();
            }
        });

    [PersistenceSqlServerFact]
    public Task Delivery_deadline_schedules_retry_that_survives_worker_restart() =>
        WithDatabase(async (connection, database, clock) =>
        {
            var message = Message(clock);
            await Seed(database, message);
            var transport = new RecordingTransport(new(), async (_, token) =>
            {
                await Task.Delay(Timeout.InfiniteTimeSpan, token);
                return null;
            });
            var timeoutPolicy = Policy with { DeliveryTimeout = TimeSpan.FromMilliseconds(500) };
            using var first = BuildWorker(connection, clock, transport, policy: timeoutPolicy);
            await first.StartAsync();
            try
            {
                await Eventually(async () => (await Read(database)).Single().AttemptCount == 1);
            }
            finally
            {
                await first.StopAsync();
            }

            var failed = Assert.Single(await Read(database));
            Assert.Equal(message.Id, Assert.Single(transport.Deliveries));
            Assert.Equal(OutboxFailureCode.DeliveryFailed, failed.LastFailureCode);
            Assert.Null(failed.LeaseOwner);
            Assert.Null(failed.ProcessedAtUtc);
            Assert.Null(failed.DeadLetteredAtUtc);
            Assert.True(failed.NextAttemptAtUtc > clock.GetUtcNow());
            await using (var db = Context(database))
            {
                Assert.False(await db.Set<OutboxConsumerReceipt>().AnyAsync());
                Assert.False(await db.Set<PasswordChangedDemoEffect>().AnyAsync());
                Assert.Empty((await new OutboxStore(db, clock, Policy).ClaimAsync(default)).Messages);
            }

            clock.Advance(failed.NextAttemptAtUtc - clock.GetUtcNow());
            var replacementTransport = new LocalOutboxTransport();
            using var replacement = BuildWorker(connection, clock, replacementTransport);
            await replacement.StartAsync();
            try
            {
                await Eventually(async () => (await Read(database)).Single().ProcessedAtUtc is not null);
                var recovered = Assert.Single(await Read(database));
                Assert.Equal(2, recovered.AttemptCount);
                Assert.Null(recovered.LastFailureCode);
                Assert.Equal(message.Id, Assert.Single(replacementTransport.Snapshot()));
                await AssertOneEffect(database, message.Id);
            }
            finally
            {
                await replacement.StopAsync();
            }
        });

    [PersistenceSqlServerFact]
    public Task Upgrade_preserves_pending_rows_and_retention_keeps_poison_and_receipts() =>
        WithDatabase(async (connection, database, clock) =>
        {
            var pending = Message(clock);
            pending.AttemptCount = 1;
            pending.LastFailureCode = OutboxFailureCode.DeliveryFailed;
            await using (var previous = new PreviousOutboxContext(
                new DbContextOptionsBuilder<PreviousOutboxContext>().UseSqlServer(connection).Options))
            {
                previous.Add(pending);
                await previous.SaveChangesAsync();
            }
            await using (var db = Context(database))
            {
                Assert.Equal("20261230194034_AddTransactionalOutbox", (await db.Database.GetAppliedMigrationsAsync()).Last());
                await db.Database.MigrateAsync();
                var upgraded = Assert.Single(await Read(database));
                Assert.Equal(pending.Id, upgraded.Id);
                Assert.Equal(pending.Payload, upgraded.Payload);
                Assert.Equal(pending.AttemptCount, upgraded.AttemptCount);
                Assert.Equal(pending.LastFailureCode, upgraded.LastFailureCode);
                Assert.Equal(pending.NextAttemptAtUtc, upgraded.NextAttemptAtUtc);
                Assert.Null(upgraded.DeadLetteredAtUtc);
            }

            var aged = Message(clock);
            aged.ProcessedAtUtc = clock.GetUtcNow() - Policy.ProcessedRetention - TimeSpan.FromDays(1);
            var recent = Message(clock);
            recent.ProcessedAtUtc = clock.GetUtcNow();
            var poison = Message(clock);
            poison.DeadLetteredAtUtc = aged.ProcessedAtUtc;
            var queued = Message(clock, due: clock.GetUtcNow() + TimeSpan.FromDays(1));
            await Seed(database, aged, recent, poison, queued);
            await using (var db = Context(database))
            {
                var handler = new PasswordChangedOutboxHandler(db, new LocalOutboxTransport());
                Assert.Null(await handler.HandleAsync(aged, TestContext.Current.CancellationToken));
            }

            using var worker = BuildWorker(connection, clock, new LocalOutboxTransport());
            await worker.StartAsync();
            try
            {
                await Eventually(async () => (await Read(database)).All(row => row.Id != aged.Id));
                await Eventually(async () => (await Read(database)).Any(row => row.Id == pending.Id && row.ProcessedAtUtc != null));
                await AssertOneEffect(database, pending.Id);
                var remaining = (await Read(database)).Select(row => row.Id).ToArray();
                Assert.Contains(recent.Id, remaining);
                Assert.Contains(poison.Id, remaining);
                Assert.Contains(queued.Id, remaining);
                await using var db = Context(database);
                Assert.True(await db.Set<OutboxConsumerReceipt>().AnyAsync(row => row.MessageId == aged.Id));
                var handler = new PasswordChangedOutboxHandler(db, new LocalOutboxTransport());
                // Simulate the original ID arriving from a retained source after the producer pruned it.
                Assert.Null(await handler.HandleAsync(aged, TestContext.Current.CancellationToken));
                await AssertOneEffect(database, aged.Id);
            }
            finally
            {
                await worker.StopAsync();
            }
        }, targetMigration: "20261230194034_AddTransactionalOutbox");

    [PersistenceSqlServerTheory]
    [InlineData(256)]
    [InlineData(4096)]
    public Task Measure_backlog_sampling_and_batched_retention(int size) =>
        WithDatabase(async (_, database, clock) =>
        {
            var token = TestContext.Current.CancellationToken;
            var retentionPolicy = new OutboxPolicy();
            var now = clock.GetUtcNow();
            var oldest = now - TimeSpan.FromMinutes(10);
            var processedAt = now - retentionPolicy.ProcessedRetention - TimeSpan.FromDays(1);
            await using var db = Context(database);
            var messages = db.Set<OutboxMessage>();
            var receipts = db.Set<OutboxConsumerReceipt>();
            var effects = db.Set<PasswordChangedDemoEffect>();
            for (var offset = 0; offset < size; offset += retentionPolicy.RetentionBatchSize)
            {
                for (var index = offset; index < offset + retentionPolicy.RetentionBatchSize; index++)
                {
                    var queued = PermissionInvalidationV1.Create(
                        new string('A', 64), Guid.NewGuid(), oldest + TimeSpan.FromMilliseconds(index));
                    if (index % 2 == 0)
                        queued.NextAttemptAtUtc = now + TimeSpan.FromMinutes(1);
                    else
                    {
                        queued.LeaseOwner = Guid.NewGuid();
                        queued.LeaseExpiresAtUtc = now + retentionPolicy.LeaseDuration;
                    }
                    messages.Add(queued);

                    var processed = Message(clock);
                    processed.ProcessedAtUtc = processedAt;
                    processed.AttemptCount = 1;
                    messages.Add(processed);
                    receipts.Add(new OutboxConsumerReceipt(processed.Id, PasswordChangedOutboxHandler.ConsumerName));
                    effects.Add(new PasswordChangedDemoEffect { MessageId = processed.Id, OccurredAtUtc = now });
                }
                await db.SaveChangesAsync(token);
                db.ChangeTracker.Clear();
            }

            var store = new OutboxStore(db, clock, retentionPolicy);
            var expected = new OutboxBacklog(size, oldest);
            Assert.Equal(expected, await store.ReadBacklogAsync(token));
            var samples = new double[21];
            for (var index = 0; index < samples.Length; index++)
            {
                var started = Stopwatch.GetTimestamp();
                var backlog = await store.ReadBacklogAsync(token);
                samples[index] = Stopwatch.GetElapsedTime(started).TotalMilliseconds;
                Assert.Equal(expected, backlog);
            }
            Array.Sort(samples);

            var queuedPayloadBytes = await messages.Where(row => row.ProcessedAtUtc == null)
                .SumAsync(row => (long)(EF.Functions.DataLength(row.Payload) ?? 0), token);
            var processedPayloadBytes = await messages.Where(row => row.ProcessedAtUtc != null)
                .SumAsync(row => (long)(EF.Functions.DataLength(row.Payload) ?? 0), token);
            var receiptValueBytes = await receipts.SumAsync(
                row => 16L + EF.Functions.DataLength(row.ConsumerName), token);
            var pruneStarted = Stopwatch.GetTimestamp();
            var batches = size / retentionPolicy.RetentionBatchSize;
            for (var index = 0; index < batches; index++)
                Assert.Equal(retentionPolicy.RetentionBatchSize, await store.PruneAsync(token));
            var pruneMs = Stopwatch.GetElapsedTime(pruneStarted).TotalMilliseconds;
            Assert.Equal(0, await store.PruneAsync(token));
            Assert.Equal(expected, await store.ReadBacklogAsync(token));
            Assert.Equal(size, await messages.CountAsync(token));
            Assert.Equal(size, await receipts.CountAsync(token));
            Assert.Equal(size, await effects.CountAsync(token));

            // bigint identity (8), uniqueidentifier (16) and datetimeoffset(7) (10).
            var effectValueBytes = size * 34L;
            output.WriteLine(FormattableString.Invariant(
                $"17G5 rows per cohort={size}; sample p50={samples[10]:F3} ms, p95={samples[19]:F3} ms; prune {batches} batches={pruneMs:F3} ms."));
            output.WriteLine(FormattableString.Invariant(
                $"17G5 SQL payload bytes: queued={queuedPayloadBytes}, processed={processedPayloadBytes}; retained value bytes: receipts={receiptValueBytes}, demo effects={effectValueBytes}."));
        });

    private sealed class PreviousOutboxContext(DbContextOptions<PreviousOutboxContext> options) : DbContext(options)
    {
        protected override void OnModelCreating(ModelBuilder modelBuilder)
        {
            var message = modelBuilder.Entity<OutboxMessage>();
            message.ToTable("OutboxMessages");
            message.Property(row => row.Id).ValueGeneratedNever();
            message.Property(row => row.Type).HasMaxLength(128).IsUnicode(false);
            message.Ignore(row => row.DeadLetteredAtUtc);
        }
    }

    private static async Task WithDatabase(Func<string, DbContextOptions<ApplicationDbContext>, ManualClock, Task> test,
        string? targetMigration = null)
    {
        var connection = new SqlConnectionStringBuilder(
            Environment.GetEnvironmentVariable(PersistenceSqlServerFactAttribute.ConnectionStringVariable))
        {
            InitialCatalog = $"OutboxDispatch_{Guid.NewGuid():N}",
            AttachDBFilename = string.Empty
        }.ConnectionString;
        var options = new DbContextOptionsBuilder<ApplicationDbContext>().UseSqlServer(connection).Options;
        await using var db = Context(options);
        try
        {
            await db.GetService<IMigrator>().MigrateAsync(targetMigration);
            await test(connection, options, new ManualClock());
        }
        finally
        {
            await db.Database.EnsureDeletedAsync();
        }
    }

    private static IHost BuildWorker(string connection, ManualClock clock, ILocalOutboxTransport transport,
        IInterceptor? interceptor = null, TaskCompletionSource? beforeAcknowledgement = null, OutboxPolicy? policy = null)
    {
        var builder = Host.CreateApplicationBuilder();
        builder.Logging.ClearProviders();
        builder.Services.AddSingleton<TimeProvider>(clock);
        builder.Services.AddSingleton(policy ?? Policy);
        builder.Services.AddSingleton(Mock.Of<ICurrentUser>());
        builder.Services.AddSingleton(Mock.Of<IDomainEventPublisher>());
        builder.Services.AddSingleton(transport);
        builder.Services.AddInfrastructurePersistence(connection);
        if (interceptor is not null)
            builder.Services.ConfigureDbContext<ApplicationDbContext>(options => options.AddInterceptors(interceptor));
        if (beforeAcknowledgement is not null)
        {
            builder.Services.Replace(ServiceDescriptor.Scoped<IOutboxStore>(provider => new InterruptedAcknowledgementStore(
                ActivatorUtilities.CreateInstance<OutboxStore>(provider), beforeAcknowledgement)));
        }
        builder.Services.AddInfrastructureOutboxDispatcher();
        return builder.Build();
    }

    private static OutboxMessage Message(ManualClock clock, string type = PasswordChangedV1.MessageType,
        int version = PasswordChangedV1.SchemaVersion, string? payload = null, DateTimeOffset? due = null)
    {
        var now = clock.GetUtcNow();
        return new()
        {
            Id = Guid.NewGuid(),
            Type = type,
            SchemaVersion = version,
            Payload = payload ?? JsonSerializer.Serialize(new PasswordChangedV1.Body(Guid.NewGuid(), now)),
            CreatedAtUtc = now,
            NextAttemptAtUtc = due ?? now
        };
    }

    private static async Task Seed(DbContextOptions options, params OutboxMessage[] messages)
    {
        await using var db = Context(options);
        db.AddRange(messages);
        await db.SaveChangesAsync();
    }

    private static async Task<OutboxMessage[]> Read(DbContextOptions options)
    {
        await using var db = Context(options);
        return await db.Set<OutboxMessage>().AsNoTracking().ToArrayAsync();
    }

    private static async Task AssertOneEffect(DbContextOptions options, Guid id)
    {
        await using var db = Context(options);
        var receipt = Assert.Single(await db.Set<OutboxConsumerReceipt>().Where(row => row.MessageId == id).ToListAsync());
        Assert.Equal(PasswordChangedOutboxHandler.ConsumerName, receipt.ConsumerName);
        Assert.Single(await db.Set<PasswordChangedDemoEffect>().Where(row => row.MessageId == id).ToListAsync());
    }

    private static ApplicationDbContext Context(DbContextOptions options) =>
        new(options, Mock.Of<ICurrentUser>(), Mock.Of<IDomainEventPublisher>());

    private static TaskCompletionSource Signal() => new(TaskCreationOptions.RunContinuationsAsynchronously);

    private static async Task Eventually(Func<Task<bool>> probe)
    {
        using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(12));
        while (!await probe())
            await Task.Delay(30, deadline.Token);
    }

    private sealed class ManualClock : TimeProvider
    {
        private long _ticks = DateTimeOffset.UtcNow.Ticks;
        public override DateTimeOffset GetUtcNow() => new(Interlocked.Read(ref _ticks), TimeSpan.Zero);
        public void Advance(TimeSpan by) => Interlocked.Add(ref _ticks, by.Ticks);
    }

    private sealed class TransactionProbe : DbTransactionInterceptor
    {
        private int _open;
        private int _started;
        public int Open => Volatile.Read(ref _open);
        public int Started => Volatile.Read(ref _started);

        public override ValueTask<DbTransaction> TransactionStartedAsync(DbConnection connection,
            TransactionEndEventData eventData, DbTransaction result, CancellationToken cancellationToken = default)
        {
            Interlocked.Increment(ref _open);
            Interlocked.Increment(ref _started);
            return ValueTask.FromResult(result);
        }

        public override Task TransactionCommittedAsync(DbTransaction transaction, TransactionEndEventData eventData,
            CancellationToken cancellationToken = default)
        {
            Interlocked.Decrement(ref _open);
            return Task.CompletedTask;
        }
    }

    private sealed class ClaimUpdateBarrier : DbCommandInterceptor
    {
        private readonly PairBarrier _barrier = new();
        public int Arrivals => _barrier.Arrivals;

        public override async ValueTask<InterceptionResult<int>> NonQueryExecutingAsync(DbCommand command,
            CommandEventData eventData, InterceptionResult<int> result, CancellationToken cancellationToken = default)
        {
            await _barrier.ArriveAsync(cancellationToken);
            return result;
        }
    }

    private sealed class ConsumerSaveBarrier : SaveChangesInterceptor
    {
        private readonly PairBarrier _barrier = new();
        public int Arrivals => _barrier.Arrivals;

        public override async ValueTask<InterceptionResult<int>> SavingChangesAsync(DbContextEventData eventData,
            InterceptionResult<int> result, CancellationToken cancellationToken = default)
        {
            await _barrier.ArriveAsync(cancellationToken);
            return result;
        }
    }

    private sealed class PairBarrier
    {
        private readonly TaskCompletionSource _ready = Signal();
        private int _arrivals;
        public int Arrivals => Volatile.Read(ref _arrivals);

        public Task ArriveAsync(CancellationToken cancellationToken)
        {
            if (Interlocked.Increment(ref _arrivals) == 2)
                _ready.TrySetResult();
            return _ready.Task.WaitAsync(cancellationToken);
        }
    }

    private sealed class RecordingTransport(TransactionProbe transactions,
        Func<PasswordChangedV1, CancellationToken, Task<OutboxFailureCode?>>? deliver = null, Guid? failOnce = null)
        : ILocalOutboxTransport
    {
        private readonly LocalOutboxTransport _recorder = new();
        private int _transactionObserved;
        private int _failures;
        public Guid[] Deliveries => _recorder.Snapshot();
        public bool SawOpenTransaction => Volatile.Read(ref _transactionObserved) != 0;

        public async Task<OutboxFailureCode?> DeliverAsync(PasswordChangedV1 message, CancellationToken cancellationToken)
        {
            if (transactions.Open != 0 || System.Transactions.Transaction.Current is not null)
                Interlocked.Exchange(ref _transactionObserved, 1);
            await _recorder.DeliverAsync(message, cancellationToken);
            if (failOnce == message.EventId && Interlocked.Increment(ref _failures) == 1)
                throw new TimeoutException();
            return deliver is null ? null : await deliver(message, cancellationToken);
        }
    }

    private sealed class InterruptedAcknowledgementStore(IOutboxStore inner, TaskCompletionSource reached) : IOutboxStore
    {
        public Task<OutboxClaim> ClaimAsync(CancellationToken cancellationToken) => inner.ClaimAsync(cancellationToken);
        public Task<bool> RenewAsync(Guid id, Guid owner, CancellationToken cancellationToken) =>
            inner.RenewAsync(id, owner, cancellationToken);
        public Task<int> PruneAsync(CancellationToken cancellationToken) => inner.PruneAsync(cancellationToken);
        public Task<OutboxBacklog> ReadBacklogAsync(CancellationToken cancellationToken) =>
            inner.ReadBacklogAsync(cancellationToken);

        public Task<bool> CompleteAsync(OutboxMessage message, Guid owner, OutboxFailureCode? failure,
            CancellationToken cancellationToken)
        {
            reached.TrySetResult();
            throw new InvalidOperationException();
        }
    }
}
