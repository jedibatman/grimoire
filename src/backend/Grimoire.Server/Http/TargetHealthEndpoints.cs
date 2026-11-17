using System.Diagnostics;
using System.Text.Json.Serialization;
using Grimoire.Server.Features.Catalog.Contracts;
using Grimoire.Server.Infrastructure.Diagnostics;
using Grimoire.Server.Infrastructure.Persistence;
using Microsoft.AspNetCore.Http.HttpResults;

namespace Grimoire.Server.Http;

public static class TargetHealthEndpoints
{
    /// <summary>
    /// Readiness depends only on the platform database, so the catalog observation is
    /// capped well inside Compose's 5 s healthcheck timeout. An observation that does
    /// not finish in time reports the catalog as <c>incompatible</c>.
    /// </summary>
    public static readonly TimeSpan CatalogObservationTimeout = TimeSpan.FromSeconds(2);

    public static IEndpointRouteBuilder MapTargetHealthEndpoints(
        this IEndpointRouteBuilder endpoints)
    {
        ArgumentNullException.ThrowIfNull(endpoints);

        endpoints
            .MapGet("/health/live", HandleLiveness)
            .WithName("TargetLiveness")
            .AllowAnonymous()
            .WithTags(TargetOpenApi.HealthTag)
            .Produces<LivenessResponse>(StatusCodes.Status200OK);

        endpoints
            .MapGet("/health/ready", HandleReadinessAsync)
            .WithName("TargetReadiness")
            .AllowAnonymous()
            .WithTags(TargetOpenApi.HealthTag)
            .Produces<ReadinessResponse>(StatusCodes.Status200OK)
            .Produces<ReadinessResponse>(StatusCodes.Status503ServiceUnavailable);

        // The public API's lightweight health check (public-api spec). It reads nothing
        // and answers the same fixed body Phoenix did, with no authentication.
        endpoints
            .MapGet("/api/health", static () => TypedResults.Ok(PublicHealthResponse.Ok))
            .WithName("GetApiHealth")
            .WithSummary("Report that the API is serving requests.")
            .AllowAnonymous()
            .WithTags(TargetOpenApi.HealthTag)
            .WithGroupName(TargetOpenApi.PublicDocumentName)
            .Produces<PublicHealthResponse>(StatusCodes.Status200OK);

        return endpoints;
    }

    private static Ok<LivenessResponse> HandleLiveness()
    {
        return TypedResults.Ok(new LivenessResponse("live"));
    }

    private static async Task<IResult> HandleReadinessAsync(
        HttpContext context,
        IPlatformReadinessProbe platformProbe,
        ICatalogStateProbe catalogProbe,
        CancellationToken cancellationToken)
    {
        var platformTask = platformProbe.CheckAsync(cancellationToken);
        var catalogTask = ObserveCatalogWithinCapAsync(catalogProbe, cancellationToken);

        await Task.WhenAll(platformTask, catalogTask);

        var platform = await platformTask;
        var catalog = await catalogTask;
        var catalogState = CatalogStateTokens.ToToken(catalog);
        var reasonCode = StableReasonCode(platform);

        TargetDiagnosticContext.SetCatalogState(context, catalogState);

        var response = new ReadinessResponse(
            platform.IsReady ? "ready" : "not_ready",
            MapPlatformHealth(platform, reasonCode),
            new CatalogHealth(catalogState),
            reasonCode,
            Activity.Current?.Id ?? context.TraceIdentifier);

        return TypedResults.Json(
            response,
            statusCode: platform.IsReady
                ? StatusCodes.Status200OK
                : StatusCodes.Status503ServiceUnavailable);
    }

    private static async Task<CatalogState> ObserveCatalogWithinCapAsync(
        ICatalogStateProbe catalogProbe,
        CancellationToken cancellationToken)
    {
        using var cap = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        cap.CancelAfter(CatalogObservationTimeout);

        try
        {
            // WaitAsync bounds a probe that does not honor its token, such as a
            // connection attempt to an unroutable legacy host.
            var observation = await catalogProbe
                .ObserveAsync(cap.Token)
                .WaitAsync(cap.Token);
            return observation.State;
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            // Same state as any other failed observation (legacy_catalog_probe_failed).
            return CatalogState.Incompatible;
        }
    }

    private static PlatformHealth MapPlatformHealth(
        PlatformReadinessResult platform,
        string? reasonCode)
    {
        if (platform.IsReady)
        {
            return new PlatformHealth("reachable", "applied");
        }

        return reasonCode switch
        {
            PlatformReadinessResult.MigrationsOutOfDateReason =>
                new PlatformHealth("reachable", "out_of_date"),
            PlatformReadinessResult.DatabaseRefusedReason =>
                new PlatformHealth("reachable", "unknown"),
            _ => new PlatformHealth("unreachable", "unknown")
        };
    }

    private static string? StableReasonCode(PlatformReadinessResult platform)
    {
        if (platform.IsReady)
        {
            return null;
        }

        return platform.Reason switch
        {
            PlatformReadinessResult.DatabaseUnreachableReason =>
                PlatformReadinessResult.DatabaseUnreachableReason,
            PlatformReadinessResult.MigrationsOutOfDateReason =>
                PlatformReadinessResult.MigrationsOutOfDateReason,
            PlatformReadinessResult.ProbeFailedReason =>
                PlatformReadinessResult.ProbeFailedReason,
            PlatformReadinessResult.DatabaseRefusedReason =>
                PlatformReadinessResult.DatabaseRefusedReason,
            _ => PlatformReadinessResult.ProbeFailedReason
        };
    }
}

public sealed record LivenessResponse(string Status);

/// <summary>The <c>GET /api/health</c> body: exactly <c>{"status":"ok","service":"grimoire"}</c>.</summary>
public sealed record PublicHealthResponse(
    [property: JsonPropertyName("status")] string Status,
    [property: JsonPropertyName("service")] string Service)
{
    public static PublicHealthResponse Ok { get; } = new("ok", "grimoire");
}

public sealed record ReadinessResponse(
    string Status,
    PlatformHealth Platform,
    CatalogHealth Catalog,
    string? ReasonCode,
    string TraceId);

public sealed record PlatformHealth(string Database, string Migrations);

public sealed record CatalogHealth(string State);
