using System.Text.Json.Serialization;
using Grimoire.Server.Configuration;
using Grimoire.Server.Features.Accounts.Contracts;
using Grimoire.Server.Features.Catalog.Contracts;
using Grimoire.Server.Features.Contracts;
using Grimoire.Server.Http;
using Grimoire.Server.Infrastructure.Diagnostics;
using Grimoire.Server.Infrastructure.Persistence;
using Grimoire.Server.Infrastructure.Persistence.Database;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.IdentityModel.Logging;

var runtimeMode = RuntimeMode.Web;

try
{
    runtimeMode = RuntimeModeParser.Parse(args);
    MigrationArguments.RequireNoneOutsideMigrate(
        runtimeMode,
        RuntimeModeParser.HostArguments(args));

    if (FeatureHostCommands.Find(runtimeMode) is { } hostCommand)
    {
        // A feature's host-only command, such as catalog-seed-refresh: no web host and no
        // database, so it neither requires nor resolves ConnectionStrings:Platform.
        Environment.ExitCode = await hostCommand.RunAsync(
            RuntimeModeParser.HostArguments(args),
            CancellationToken.None);
        return;
    }

    var hostArguments = RuntimeModeParser.HostArguments(args);
    var migration = MigrationArguments.None;
    PromoteAdminArguments? promotion = null;
    PromoteAdminArguments? grant = null;
    CatalogBootstrapArguments? bootstrap = null;
    CatalogSyncArguments? sync = null;
    CatalogJobsArguments? jobs = null;
    string[]? playtestArguments = null;
    if (runtimeMode == RuntimeMode.Migrate)
    {
        migration = MigrationArguments.Parse(hostArguments, out hostArguments);
    }
    else if (runtimeMode == RuntimeMode.PromoteAdmin)
    {
        // Removed before the host sees its arguments, so the address never becomes a
        // configuration value.
        promotion = PromoteAdminArguments.Parse(hostArguments, out hostArguments);
    }
    else if (runtimeMode == RuntimeMode.GrantAnalytics)
    {
        // The same flag as promote-admin, removed the same way.
        grant = PromoteAdminArguments.Parse(PromoteAdminArguments.GrantAnalyticsCommand, hostArguments, out hostArguments);
    }
    else if (runtimeMode == RuntimeMode.CatalogBootstrap)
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
    else if (runtimeMode == RuntimeMode.CatalogSync)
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
    else if (runtimeMode == RuntimeMode.Jobs)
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
    else if (runtimeMode is RuntimeMode.RulesIngest or RuntimeMode.BanlistIngest or RuntimeMode.PlaytestCoverage)
    {
        // Every argument is the mode's own. The mode parses them itself, before it touches
        // the database, so none becomes a configuration value and a usage error exits 2.
        playtestArguments = hostArguments;
        hostArguments = [];
    }

    var builder = WebApplication.CreateBuilder(hostArguments);

    builder.Logging.AddGrimoireJsonConsole(
        logsToStandardError: runtimeMode is RuntimeMode.CatalogSync
            or RuntimeMode.Jobs
            or RuntimeMode.RulesIngest
            or RuntimeMode.BanlistIngest
            or RuntimeMode.PlaytestCoverage);

    if (migration.PrintIdentity)
    {
        // The read-only identity preflight: no migrations, no guard refusals, no writes.
        await DatabaseIdentityPreflight.RunAsync(
            PersistenceConfiguration.GetRequiredPlatformMigrationsConnectionString(builder.Configuration),
            Console.Out,
            CancellationToken.None);
        return;
    }

    // Microsoft.IdentityModel never writes PII or whole security artifacts to the log.
    IdentityModelEventSource.ShowPII = false;
    IdentityModelEventSource.LogCompleteSecurityArtifact = false;

    builder.Services.AddGrimoireProblemDetails();
    builder.Services.AddPersistence(
        builder.Configuration,
        runtimeMode,
        BuildTimeDocumentGeneration.IsActive);
    builder.Services.AddDiagnostics();

    // Strict number handling: JSON bodies never accept numeric strings, and the
    // generated OpenAPI integer schemas stop also admitting them (the web default is
    // AllowReadingFromString).
    builder.Services.ConfigureHttpJsonOptions(static options =>
        options.SerializerOptions.NumberHandling = JsonNumberHandling.Strict);
    builder.Services.AddGrimoireOpenApi();
    builder.Services.AddListedResponseCompression();
    builder.Services.AddFeatureModules();

    // After every authentication registration: while the readiness gate is closed, an
    // authorization-driven authenticate, challenge, or forbid reaches no handler.
    builder.Services.AddIdentityGateAuthentication();

    if (runtimeMode == RuntimeMode.Worker)
    {
        // The worker serves no HTTP: its host binds no address and runs only hosted work.
        builder.Services.AddSingleton<IServer, NoListenServer>();
    }

    await using var app = builder.Build();

    if (runtimeMode == RuntimeMode.Migrate)
    {
        await app.Services
            .GetRequiredService<IPlatformMigrationRunner>()
            .RunAsync(migration, CancellationToken.None);
        return;
    }

    if (promotion is not null)
    {
        // Promotion writes public.users as the web role, so the database guard
        // runs first and refuses a missing or mismatched marker; only then does the
        // write gate open. A user that is missing or unconfirmed changes nothing.
        await app.Services
            .GetRequiredService<OneShotGuard>()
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

    if (grant is not null)
    {
        // grant-analytics writes public.users as the web role, behind the same guard as
        // promote-admin. It exits 0 when granted or already premium and 2 for no such user.
        await app.Services
            .GetRequiredService<OneShotGuard>()
            .RunAsync(CancellationToken.None);

        Environment.ExitCode = await app.Services
            .GetRequiredService<GrantAnalyticsModeCommand>()
            .Invoke(grant.Email, CancellationToken.None);
        return;
    }

    if (bootstrap is not null)
    {
        // Bootstrap writes the catalog as the web role, so the database guard runs
        // first and refuses a missing or mismatched marker; only then does the write gate
        // open. The host never runs, so no hosted service or job scheduler starts.
        await app.Services
            .GetRequiredService<OneShotGuard>()
            .RunAsync(CancellationToken.None);

        Environment.ExitCode = await app.Services
            .GetRequiredService<ICatalogBootstrapCommand>()
            .RunAsync(bootstrap, CancellationToken.None);
        return;
    }

    if (sync is not null)
    {
        // catalog-sync writes a job row as the web role, so the database guard runs
        // first and refuses a missing or mismatched marker; only then does the write gate
        // open. The host never runs, so the job scheduler only enlists the new trigger and
        // never starts: the worker runs the import.
        await app.Services
            .GetRequiredService<OneShotGuard>()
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
            .GetRequiredService<OneShotGuard>()
            .RunAsync(CancellationToken.None);

        Environment.ExitCode = await app.Services
            .GetRequiredService<ICatalogJobsCommand>()
            .RunAsync(jobs, Console.Out, Console.Error, CancellationToken.None);
        return;
    }

    if (playtestArguments is not null)
    {
        // The playtest modes each parse their arguments, run the one-shot guard themselves (a
        // refused database exits 3), and only then read or write, as the web role; coverage's
        // sessions are read-only. The host never runs, so no hosted service starts. With
        // coverage's --json, stdout carries only the report and logs go to stderr. Coverage is
        // the one command mode that reaches the card capability support contract, and command
        // modes run no hosted services, so the support manifest is loaded here before the mode
        // runs; nothing loads it on first use.
        if (runtimeMode == RuntimeMode.PlaytestCoverage)
        {
            await app.Services
                .GetRequiredService<ICatalogSupportManifest>()
                .EnsureLoadedAsync(CancellationToken.None);
        }

        Environment.ExitCode = runtimeMode switch
        {
            RuntimeMode.RulesIngest => await app.Services
                .GetRequiredService<RulesIngestModeCommand>()
                .Invoke(playtestArguments, Console.Out, Console.Error, CancellationToken.None),
            RuntimeMode.BanlistIngest => await app.Services
                .GetRequiredService<BanlistIngestModeCommand>()
                .Invoke(playtestArguments, Console.Out, Console.Error, CancellationToken.None),
            _ => await app.Services
                .GetRequiredService<PlaytestCoverageModeCommand>()
                .Invoke(playtestArguments, Console.Out, Console.Error, CancellationToken.None)
        };
        return;
    }

    if (runtimeMode == RuntimeMode.Worker)
    {
        // No middleware or endpoints: the gated Operations hosted service starts the
        // scheduler once the readiness gate opens, and host shutdown stops it.
        var workerReadiness = app.Services.GetRequiredService<ReadinessMonitor>();
        try
        {
            await app.RunAsync();
        }
        catch (OperationCanceledException) when (workerReadiness.RefusalAfterStartup is not null)
        {
            // The refusal stopped the host while later hosted services were still
            // starting; it is reported below, not as a startup failure.
        }

        if (workerReadiness.RefusalAfterStartup is { } workerRefusal)
        {
            ProcessFailureReporter.Write(runtimeMode, workerRefusal);
            Environment.ExitCode = 1;
        }

        return;
    }

    app.UseRequestDiagnostics();
    app.UseResponseSecurity();
    app.UseExceptionHandler();

    // After the exception handler, so its problems stay plain, and before the static files,
    // so the hashed bundles are covered. Only the listed paths are ever compressed.
    app.UseListedResponseCompression();
    app.UseSpaStaticFiles();
    app.UseIdentityGate();

    // Before authentication: OpenIddict validates a token request inside authentication,
    // so the /oauth/token limit must refuse first. Every policy keys only on the client
    // address, so no other limit changes.
    app.UseRateLimiter();
    app.UseAuthenticationWhenGateOpen();
    app.UseAuthorization();

    // API, documentation, and health routes map before the SPA fallback. The
    // documentation routes have more literal segments than /api/{**path}, so they outrank it.
    app.MapHealthEndpoints();
    app.MapPublicOpenApiDocument();
    app.MapApiDocumentation();
    app.MapFeatureModules();
    app.MapBoundaryFallbacks();
    app.MapSpaFallback();

    // Resolved before RunAsync, which disposes the host and its service provider.
    var readinessMonitor = app.Services.GetRequiredService<ReadinessMonitor>();
    try
    {
        await app.RunAsync();
    }
    catch (OperationCanceledException) when (readinessMonitor.RefusalAfterStartup is not null)
    {
        // A poll can find the refusal while later hosted services (Kestrel among them) are
        // still starting; stopping the host then cancels its start, which RunAsync throws.
        // The refusal is the cause, so it is reported below, not as a startup failure.
    }

    // A refusal found after startup stops the host (normally, or by cancelling a start still
    // in progress), so the exit code is set here.
    if (readinessMonitor.RefusalAfterStartup is { } refusal)
    {
        ProcessFailureReporter.Write(runtimeMode, refusal);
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
    ProcessFailureReporter.Write(runtimeMode, exception);
    Environment.ExitCode = 1;
}

public partial class Program;
