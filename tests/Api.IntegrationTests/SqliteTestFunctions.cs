using System.Data.Common;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore.Diagnostics;

namespace Api.IntegrationTests;

internal sealed class SqliteTestFunctions : DbConnectionInterceptor
{
    public override Task ConnectionOpenedAsync(DbConnection connection, ConnectionEndEventData eventData,
        CancellationToken cancellationToken = default)
    {
        var sqlite = (SqliteConnection)connection;
        sqlite.CreateFunction("NEWSEQUENTIALID", () => Guid.NewGuid().ToString().ToUpperInvariant());
        sqlite.CreateFunction("GETDATE", () => DateTime.UtcNow);
        return Task.CompletedTask;
    }
}
