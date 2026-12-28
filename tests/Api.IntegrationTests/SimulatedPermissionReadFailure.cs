using System.Data.Common;
using Microsoft.EntityFrameworkCore.Diagnostics;

namespace Api.IntegrationTests;

internal sealed class SimulatedPermissionReadFailure : DbCommandInterceptor
{
    private bool _enabled;
    private int _attempts;

    public int Attempts => Volatile.Read(ref _attempts);

    public IDisposable Enable()
    {
        Volatile.Write(ref _enabled, true);
        return new Reset(this);
    }

    public override ValueTask<InterceptionResult<DbDataReader>> ReaderExecutingAsync(DbCommand command,
        CommandEventData eventData, InterceptionResult<DbDataReader> result, CancellationToken cancellationToken = default)
    {
        if (Volatile.Read(ref _enabled) &&
            command.CommandText.StartsWith("-- Effective permissions", StringComparison.Ordinal))
        {
            Interlocked.Increment(ref _attempts);
            throw new SimulatedDatabaseException();
        }

        return ValueTask.FromResult(result);
    }

    private sealed class Reset(SimulatedPermissionReadFailure failure) : IDisposable
    {
        public void Dispose() => Volatile.Write(ref failure._enabled, false);
    }

    private sealed class SimulatedDatabaseException() : DbException("Simulated permission database read failure.");
}
