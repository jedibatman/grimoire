using System.Text.Json;
using Grimoire.Server.Configuration;
using Grimoire.Server.Infrastructure.Persistence;
using Grimoire.Server.Infrastructure.Persistence.Database;
using Microsoft.Extensions.Options;

namespace Grimoire.Server.Infrastructure.Diagnostics;

internal static class ProcessFailureReporter
{
    public static void Write(RuntimeMode runtimeMode, Exception exception)
    {
        ArgumentNullException.ThrowIfNull(exception);

        var reason = runtimeMode switch
        {
            _ when exception is UsageException => "configuration_invalid",
            _ when exception is ConfigurationRefusedException refusal => refusal.Reason,
            RuntimeMode.Migrate when exception is MissingConnectionStringException
            {
                ConnectionName: PersistenceConfiguration.PlatformMigrationsConnectionName
            } => "migration_connection_missing",
            RuntimeMode.Migrate when exception is MissingWebRoleException =>
                "migration_web_role_missing",
            _ when exception is DatabaseRefusedException => "database_refused",
            RuntimeMode.Migrate => "migration_failed",
            RuntimeMode.PromoteAdmin => "promotion_failed",
            RuntimeMode.GrantAnalytics => "grant_failed",
            _ when exception is OptionsValidationException or InvalidOperationException =>
                "configuration_invalid",
            _ => "startup_failed"
        };

        var payload = new
        {
            Timestamp = DateTimeOffset.UtcNow.ToString("O"),
            EventId = 1900,
            LogLevel = "Critical",
            Category = "Grimoire.Server.ProcessBoundary",
            Message = "Process failed.",
            State = new
            {
                traceId = "lifecycle",
                route = DiagnosticEvents.RouteFor(runtimeMode),
                outcome = "failed",
                elapsedMs = 0,
                catalogState = (string?)null,
                reason
            }
        };

        Console.Error.WriteLine(JsonSerializer.Serialize(payload));
    }
}
