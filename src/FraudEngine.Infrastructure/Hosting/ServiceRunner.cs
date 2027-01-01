using Microsoft.Extensions.Hosting;

namespace FraudEngine.Infrastructure.Hosting;

public static class ServiceRunner
{
    /// <summary>
    /// Runs a host and turns any startup failure (bad settings, database down during a migration) into
    /// exit code 1. Left unhandled, .NET aborts instead, and as a container's main process (PID 1) that
    /// abort never completes: the container stays "running" at full CPU and nothing restarts it.
    /// </summary>
    public static async Task<int> RunAsync(Func<Task> run)
    {
        try
        {
            await run();
            return 0;
        }
        catch (Exception ex) when (ex is not HostAbortedException) // thrown on purpose by EF Core tooling
        {
            await Console.Error.WriteLineAsync($"Fatal: the service stopped because of an unhandled error. {ex}");
            return 1;
        }
    }
}
