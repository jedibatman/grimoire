using System.Text.Json;
using Grimoire.Server.Configuration;
using Grimoire.Server.Infrastructure.Persistence;
using Microsoft.Extensions.Options;

namespace Grimoire.Server.Infrastructure.Diagnostics;

internal static class TargetProcessFailureReporter
{
    public static void Write(TargetRuntimeMode runtimeMode, Exception exception)
    {
        ArgumentNullException.ThrowIfNull(exception);

        var reason = runtimeMode switch
        {
            TargetRuntimeMode.Migrate when exception is MissingConnectionStringException
            {
                ConnectionName: PersistenceConfiguration.PlatformMigrationsConnectionName
            } => "target_migration_connection_missing",
            TargetRuntimeMode.Migrate => "target_migration_failed",
            TargetRuntimeMode.InspectLegacy => "target_inspection_failed",
            _ when exception is OptionsValidationException or InvalidOperationException =>
                "target_configuration_invalid",
            _ => "target_startup_failed"
        };

        var payload = new
        {
            Timestamp = DateTimeOffset.UtcNow.ToString("O"),
            EventId = 1900,
            LogLevel = "Critical",
            Category = "Grimoire.Server.ProcessBoundary",
            Message = "Target process failed.",
            State = new
            {
                traceId = "lifecycle",
                route = RuntimeRoute(runtimeMode),
                outcome = "failed",
                elapsedMs = 0,
                catalogState = (string?)null,
                reason
            }
        };

        Console.Error.WriteLine(JsonSerializer.Serialize(payload));
    }

    private static string RuntimeRoute(TargetRuntimeMode runtimeMode)
    {
        return runtimeMode switch
        {
            TargetRuntimeMode.Migrate => "migrate",
            TargetRuntimeMode.InspectLegacy => "inspect_legacy",
            _ => "web"
        };
    }
}
