using System.Text.Json;
using Grimoire.Server.Configuration;
using Grimoire.Server.Infrastructure.Persistence;
using Grimoire.Server.Infrastructure.Persistence.TargetDatabase;
using Microsoft.Extensions.Options;

namespace Grimoire.Server.Infrastructure.Diagnostics;

internal static class TargetProcessFailureReporter
{
    public static void Write(TargetRuntimeMode runtimeMode, Exception exception)
    {
        ArgumentNullException.ThrowIfNull(exception);

        var reason = runtimeMode switch
        {
            _ when exception is TargetUsageException => "target_configuration_invalid",
            _ when exception is TargetConfigurationRefusedException refusal => refusal.Reason,
            TargetRuntimeMode.Migrate when exception is MissingConnectionStringException
            {
                ConnectionName: PersistenceConfiguration.PlatformMigrationsConnectionName
            } => "target_migration_connection_missing",
            TargetRuntimeMode.Migrate when exception is MissingWebRoleException =>
                "target_migration_web_role_missing",
            _ when exception is TargetDatabaseRefusedException => "target_database_refused",
            TargetRuntimeMode.Migrate => "target_migration_failed",
            TargetRuntimeMode.InspectLegacy => "target_inspection_failed",
            TargetRuntimeMode.InspectLegacyIdentity => "target_inspection_failed",
            TargetRuntimeMode.PromoteAdmin => "target_promotion_failed",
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
                route = TargetDiagnosticEvents.RouteFor(runtimeMode),
                outcome = "failed",
                elapsedMs = 0,
                catalogState = (string?)null,
                reason
            }
        };

        Console.Error.WriteLine(JsonSerializer.Serialize(payload));
    }
}
