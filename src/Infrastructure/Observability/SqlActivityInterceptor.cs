using System.Data.Common;
using System.Diagnostics;
using Microsoft.EntityFrameworkCore.Diagnostics;

namespace Infrastructure.Observability;

internal sealed class SqlActivityInterceptor : DbCommandInterceptor
{
    public override DbDataReader ReaderExecuted(DbCommand command, CommandExecutedEventData data, DbDataReader result)
    {
        Record(data, ActivityStatusCode.Unset);
        return result;
    }

    public override ValueTask<DbDataReader> ReaderExecutedAsync(DbCommand command, CommandExecutedEventData data,
        DbDataReader result, CancellationToken cancellationToken = default) =>
        ValueTask.FromResult(ReaderExecuted(command, data, result));

    public override object? ScalarExecuted(DbCommand command, CommandExecutedEventData data, object? result)
    {
        Record(data, ActivityStatusCode.Unset);
        return result;
    }

    public override ValueTask<object?> ScalarExecutedAsync(DbCommand command, CommandExecutedEventData data,
        object? result, CancellationToken cancellationToken = default) =>
        ValueTask.FromResult(ScalarExecuted(command, data, result));

    public override int NonQueryExecuted(DbCommand command, CommandExecutedEventData data, int result)
    {
        Record(data, ActivityStatusCode.Unset);
        return result;
    }

    public override ValueTask<int> NonQueryExecutedAsync(DbCommand command, CommandExecutedEventData data,
        int result, CancellationToken cancellationToken = default) =>
        ValueTask.FromResult(NonQueryExecuted(command, data, result));

    public override void CommandFailed(DbCommand command, CommandErrorEventData data) =>
        Record(data, ActivityStatusCode.Error);

    public override Task CommandFailedAsync(DbCommand command, CommandErrorEventData data,
        CancellationToken cancellationToken = default)
    {
        CommandFailed(command, data);
        return Task.CompletedTask;
    }

    public override void CommandCanceled(DbCommand command, CommandEndEventData data) =>
        Record(data, ActivityStatusCode.Error);

    public override Task CommandCanceledAsync(DbCommand command, CommandEndEventData data,
        CancellationToken cancellationToken = default)
    {
        CommandCanceled(command, data);
        return Task.CompletedTask;
    }

    private static void Record(CommandEndEventData data, ActivityStatusCode status)
    {
        // EF supplies the execution interval. A completed leaf span needs no per-command state.
        using var activity = DataActivities.Source.StartActivity("sql.execute", ActivityKind.Client,
            Activity.Current?.Context ?? default, startTime: data.StartTime);
        if (activity is null)
            return;

        activity.SetEndTime(data.StartTime.UtcDateTime + data.Duration);
        activity.SetStatus(status);
    }
}
