using System.Text.Json.Serialization;
using Grimoire.Server.Configuration;
using Grimoire.Server.Features.Accounts.Contracts;
using Grimoire.Server.Features.Catalog.Contracts;
using Grimoire.Server.Features.Contracts;
using Grimoire.Server.Http;
using Grimoire.Server.Infrastructure.Diagnostics;
using Grimoire.Server.Infrastructure.Persistence;
using Grimoire.Server.Infrastructure.Persistence.LegacyIdentity;
using Grimoire.Server.Infrastructure.Persistence.TargetDatabase;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.IdentityModel.Logging;

var runtimeMode = TargetRuntimeMode.Web;

try
{
    runtimeMode = TargetRuntimeModeParser.Parse(args);
    TargetMigrationArguments.RequireNoneOutsideMigrate(
        runtimeMode,
        TargetRuntimeModeParser.HostArguments(args));

    if (runtimeMode == TargetRuntimeMode.InspectLegacyIdentity)
    {
        // A read-only one-shot on its own connection: no web host, and it neither
        // requires nor resolves ConnectionStrings:Platform.
        Environment.ExitCode = await LegacyIdentityInspectionHost.RunAsync(
            TargetRuntimeModeParser.HostArguments(args),
            CancellationToken.None);
        return;
    }

    if (FeatureHostCommands.Find(runtimeMode) is { } hostCommand)
    {
        // A feature's host-only command, such as catalog-seed-refresh: no web host and no
        // database, so it neither requires nor resolves ConnectionStrings:Platform.
        Environment.ExitCode = await hostCommand.RunAsync(
            TargetRuntimeModeParser.HostArguments(args),
            CancellationToken.None);
        return;
    }

    var hostArguments = TargetRuntimeModeParser.HostArguments(args);
    var migration = TargetMigrationArguments.None;
    TargetPromoteAdminArguments? promotion = null;
    CatalogBootstrapArguments? bootstrap = null;
    CatalogSyncArguments? sync = null;
    CatalogJobsArguments? jobs = null;
    if (runtimeMode == TargetRuntimeMode.Migrate)
    {
        migration = TargetMigrationArguments.Parse(hostArguments, out hostArguments);
    }
    else if (runtimeMode == TargetRuntimeMode.PromoteAdmin)
    {
        // Removed before the host sees its arguments, so the address never becomes a
        // configuration value.
        promotion = TargetPromoteAdminArguments.Parse(hostArguments, out hostArguments);
    }
    else if (runtimeMode == TargetRuntimeMode.CatalogBootstrap)
    {
        if (!CatalogBootstrapArguments.TryParse(hostArguments, out var parsedBootstrap, out var bootstrapError))
        {
            await Console.Error.WriteLineAsync(bootstrapError);
            Environment.ExitCode = 2;
            return;
        }

        // Removed before the host sees its arguments, so --force never becomes a
        // configuration key.
        bootstrap = parsedBootstrap;
        hostArguments = [.. hostArguments.Where(static argument => argument != CatalogBootstrapArguments.ForceOption)];
    }
    else if (runtimeMode == TargetRuntimeMode.CatalogSync)
    {
        if (!CatalogSyncArguments.TryParse(hostArguments, out var parsedSync, out var syncError))
        {
            await Console.Error.WriteLineAsync(syncError);
            Environment.ExitCode = 2;
            return;
        }

        // Every argument is the mode's own and is removed before the host sees it, so a
        // server-local path never becomes a configuration value.
        sync = parsedSync;
        hostArguments = [];
    }
    else if (runtimeMode == TargetRuntimeMode.Jobs)
    {
        if (!CatalogJobsArguments.TryParse(hostArguments, out var parsedJobs, out var jobsError))
        {
            await Console.Error.WriteLineAsync(jobsError);
            Environment.ExitCode = 2;
            return;
        }

        jobs = parsedJobs;
        hostArguments = [];
    }

    var builder = WebApplication.CreateBuilder(hostArguments);

    builder.Logging.AddTargetJsonConsole(
        logsToStandardError: runtimeMode is TargetRuntimeMode.CatalogSync or TargetRuntimeMode.Jobs);

    // Before the early read-only branch; checked again on the built host below, which
    // also sees configuration a test host adds at build time.
    RetiredTargetConfiguration.ThrowIfPresent(builder.Configuration);

    if (migration.PrintIdentity)
    {
        // The read-only identity preflight: no migrations, no guard refusals, no writes.
        await TargetIdentityPreflight.RunAsync(
            PersistenceConfiguration.GetRequiredPlatformMigrationsConnectionString(builder.Configuration),
            Console.Out,
            CancellationToken.None);
        return;
    }

    // Microsoft.IdentityModel never writes PII or whole security artifacts to the log.
    IdentityModelEventSource.ShowPII = false;
    IdentityModelEventSource.LogCompleteSecurityArtifact = false;

    builder.Services.AddTargetProblemDetails();
    builder.Services.AddTargetPersistence(
        builder.Configuration,
        runtimeMode,
        BuildTimeDocumentGeneration.IsActive);
    builder.Services.AddTargetDiagnostics();

    // Strict number handling: JSON bodies never accept numeric strings, and the
    // generated OpenAPI integer schemas stop also admitting them (the web default is
    // AllowReadingFromString).
    builder.Services.ConfigureHttpJsonOptions(static options =>
        options.SerializerOptions.NumberHandling = JsonNumberHandling.Strict);
    builder.Services.AddTargetOpenApi();
    builder.Services.AddFeatureModules();

    // After every authentication registration: while the readiness gate is closed, an
    // authorization-driven authenticate, challenge, or forbid reaches no handler.
    builder.Services.AddTargetIdentityGateAuthentication();

    if (runtimeMode == TargetRuntimeMode.Worker)
    {
        // The worker serves no HTTP: its host binds no address and runs only hosted work.
        builder.Services.AddSingleton<IServer, TargetNoListenServer>();
    }

    await using var app = builder.Build();

    // Checked against the built host's configuration too, so every source (including a
    // test host's) is included. inspect-legacy-identity checks its own configuration in
    // LegacyIdentityInspectionHost, so every runtime mode refuses the retired setting.
    RetiredTargetConfiguration.ThrowIfPresent(app.Configuration);

    if (runtimeMode == TargetRuntimeMode.Migrate)
    {
        await app.Services
            .GetRequiredService<IPlatformMigrationRunner>()
            .RunAsync(migration, CancellationToken.None);
        return;
    }

    if (promotion is not null)
    {
        // Promotion writes public.users as the web role, so the target-database guard
        // runs first and refuses a missing or mismatched marker; only then does the
        // write gate open. A user that is missing or unconfirmed changes nothing.
        await app.Services
            .GetRequiredService<TargetOneShotGuard>()
            .RunAsync(CancellationToken.None);

        var promoted = await app.Services
            .GetRequiredService<IAdministratorPromotionCommand>()
            .RunAsync(promotion.Email, CancellationToken.None);

        if (!promoted.Succeeded)
        {
            Environment.ExitCode = 2;
        }

        return;
    }

    if (bootstrap is not null)
    {
        // Bootstrap writes the catalog as the web role, so the target-database guard runs
        // first and refuses a missing or mismatched marker; only then does the write gate
        // open. The host never runs, so no hosted service or job scheduler starts.
        await app.Services
            .GetRequiredService<TargetOneShotGuard>()
            .RunAsync(CancellationToken.None);

        Environment.ExitCode = await app.Services
            .GetRequiredService<ICatalogBootstrapCommand>()
            .RunAsync(bootstrap, CancellationToken.None);
        return;
    }

    if (sync is not null)
    {
        // catalog-sync writes a job row as the web role, so the target-database guard runs
        // first and refuses a missing or mismatched marker; only then does the write gate
        // open. The host never runs, so the job scheduler only enlists the new trigger and
        // never starts: the worker runs the import.
        await app.Services
            .GetRequiredService<TargetOneShotGuard>()
            .RunAsync(CancellationToken.None);

        Environment.ExitCode = await app.Services
            .GetRequiredService<ICatalogSyncCommand>()
            .RunAsync(sync, Console.Out, Console.Error, CancellationToken.None);
        return;
    }

    if (jobs is not null)
    {
        // jobs retry and cancel write job rows as the web role, behind the same guard; list
        // only reads. The host never runs, so the job scheduler never starts.
        await app.Services
            .GetRequiredService<TargetOneShotGuard>()
            .RunAsync(CancellationToken.None);

        Environment.ExitCode = await app.Services
            .GetRequiredService<ICatalogJobsCommand>()
            .RunAsync(jobs, Console.Out, Console.Error, CancellationToken.None);
        return;
    }

    if (runtimeMode == TargetRuntimeMode.Worker)
    {
        // No middleware or endpoints: the gated Operations hosted service starts the
        // scheduler once the readiness gate opens, and host shutdown stops it.
        var workerReadiness = app.Services.GetRequiredService<TargetReadinessMonitor>();
        await app.RunAsync();
        if (workerReadiness.RefusalAfterStartup is { } workerRefusal)
        {
            TargetProcessFailureReporter.Write(runtimeMode, workerRefusal);
            Environment.ExitCode = 1;
        }

        return;
    }

    app.UseTargetRequestDiagnostics();
    app.UseTargetResponseSecurity();
    app.UseExceptionHandler();
    app.UseTargetSpaStaticFiles();
    app.UseTargetIdentityGate();

    // Before authentication: OpenIddict validates a token request inside authentication,
    // so the /oauth/token limit must refuse first. Every policy keys only on the client
    // address, so no other limit changes (design Decision 12).
    app.UseRateLimiter();
    app.UseTargetAuthenticationWhenGateOpen();
    app.UseAuthorization();

    // Target API, documentation, and health routes map before the SPA fallback. The
    // documentation routes have more literal segments than /api/{**path}, so they outrank it.
    app.MapTargetHealthEndpoints();
    app.MapPublicOpenApiDocument();
    app.MapTargetApiDocumentation();
    app.MapFeatureModules();
    app.MapTargetBoundaryFallbacks();
    app.MapTargetSpaFallback();

    // Resolved before RunAsync, which disposes the host and its service provider.
    var readinessMonitor = app.Services.GetRequiredService<TargetReadinessMonitor>();
    await app.RunAsync();

    // A refusal found after startup stops the host normally, so the exit code is set here.
    if (readinessMonitor.RefusalAfterStartup is { } refusal)
    {
        TargetProcessFailureReporter.Write(runtimeMode, refusal);
        Environment.ExitCode = 1;
    }
}
catch (Exception exception) when (exception is not HostAbortedException)
{
    // Design-time tools that resolve the host through HostFactoryResolver with
    // stopApplication (the EF Core tools) abort it after Build by throwing
    // HostAbortedException; that exception must reach the tool untouched. Build-time
    // OpenAPI generation does not: it starts the host normally, writes the document,
    // and stops it, which is why persistence registers no database-touching hosted
    // work while BuildTimeDocumentGeneration.IsActive.
    TargetProcessFailureReporter.Write(runtimeMode, exception);
    Environment.ExitCode = 1;
}

public partial class Program;
