using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace InventoryLite.Infrastructure.Persistence;

internal static class PostgresErrors
{
    // Npgsql's non-retrying execution strategy can wrap transient SQLSTATEs in
    // InvalidOperationException; EF also wraps write errors in DbUpdateException.
    internal static PostgresException? Find(Exception exception)
    {
        while (exception is DbUpdateException or InvalidOperationException && exception.InnerException is not null)
            exception = exception.InnerException;
        return exception as PostgresException;
    }

    internal static bool IsContention(Exception exception)
        => Find(exception)?.SqlState is "55P03" or "40P01";
}
