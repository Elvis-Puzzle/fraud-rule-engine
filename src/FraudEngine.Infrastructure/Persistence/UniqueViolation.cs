using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace FraudEngine.Infrastructure.Persistence;

internal static class UniqueViolation
{
    /// <summary>Saves, and returns false if the database refused because the same key already exists.</summary>
    public static async Task<bool> TrySaveUniqueAsync(this DbContext context, CancellationToken cancellationToken)
    {
        try
        {
            await context.SaveChangesAsync(cancellationToken);
            return true;
        }
        catch (DbUpdateException ex) when (ex.InnerException is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation })
        {
            context.ChangeTracker.Clear();
            return false;
        }
    }
}
