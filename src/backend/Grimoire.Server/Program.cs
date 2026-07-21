using Grimoire.Server.Configuration;
using Grimoire.Server.Http;
using Grimoire.Server.Infrastructure.Diagnostics;
using Grimoire.Server.Infrastructure.Persistence;
using Grimoire.Server.Infrastructure.Persistence.LegacyCatalog;

var runtimeMode = TargetRuntimeMode.Web;

try
{
    runtimeMode = TargetRuntimeModeParser.Parse(args);
    var builder = WebApplication.CreateBuilder(TargetRuntimeModeParser.HostArguments(args));

    builder.Logging.AddTargetJsonConsole();
    builder.Services.AddTargetConfiguration(builder.Configuration);
    builder.Services.AddTargetProblemDetails();
    builder.Services.AddTargetPersistence(builder.Configuration);
    builder.Services.AddTargetDiagnostics();

    await using var app = builder.Build();

    if (runtimeMode == TargetRuntimeMode.Migrate)
    {
        await app.Services
            .GetRequiredService<IPlatformMigrationRunner>()
            .RunAsync(CancellationToken.None);
        return;
    }

    if (runtimeMode == TargetRuntimeMode.InspectLegacy)
    {
        var inspection = await app.Services
            .GetRequiredService<ILegacyCatalogInspectionRunner>()
            .RunAsync(CancellationToken.None);

        if (!inspection.VerificationRecorded)
        {
            Environment.ExitCode = 2;
        }

        return;
    }

    app.UseTargetRequestDiagnostics();
    app.UseExceptionHandler();
    app.UseDefaultFiles();
    app.UseStaticFiles();

    app.MapTargetHealthEndpoints();
    app.MapTargetBoundaryFallbacks();
    app.MapFallbackToFile("index.html");

    await app.RunAsync();
}
catch (Exception exception)
{
    TargetProcessFailureReporter.Write(runtimeMode, exception);
    Environment.ExitCode = 1;
}

public partial class Program;
