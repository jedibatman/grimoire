using System.Diagnostics;
using Grimoire.Server.Infrastructure.Diagnostics;
using Grimoire.Server.Infrastructure.Persistence;
using Grimoire.Server.Infrastructure.Persistence.LegacyCatalog;
using Microsoft.AspNetCore.Http.HttpResults;

namespace Grimoire.Server.Http;

public static class TargetHealthEndpoints
{
    public static IEndpointRouteBuilder MapTargetHealthEndpoints(
        this IEndpointRouteBuilder endpoints)
    {
        ArgumentNullException.ThrowIfNull(endpoints);

        endpoints
            .MapGet("/health/live", HandleLiveness)
            .WithName("TargetLiveness")
            .Produces<LivenessResponse>(StatusCodes.Status200OK);

        endpoints
            .MapGet("/health/ready", HandleReadinessAsync)
            .WithName("TargetReadiness")
            .Produces<ReadinessResponse>(StatusCodes.Status200OK)
            .Produces<ReadinessResponse>(StatusCodes.Status503ServiceUnavailable);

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
        var catalogTask = catalogProbe.ObserveAsync(cancellationToken);

        await Task.WhenAll(platformTask, catalogTask);

        var platform = await platformTask;
        var catalog = await catalogTask;
        var catalogState = CatalogStateValue(catalog.State);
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

    private static PlatformHealth MapPlatformHealth(
        PlatformReadinessResult platform,
        string? reasonCode)
    {
        if (platform.IsReady)
        {
            return new PlatformHealth("reachable", "applied");
        }

        return reasonCode == PlatformReadinessResult.MigrationsOutOfDateReason
            ? new PlatformHealth("reachable", "out_of_date")
            : new PlatformHealth("unreachable", "unknown");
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
            _ => PlatformReadinessResult.ProbeFailedReason
        };
    }

    private static string CatalogStateValue(CatalogState state)
    {
        return state switch
        {
            CatalogState.Available => "available",
            CatalogState.Absent => "absent",
            CatalogState.Incompatible => "incompatible",
            CatalogState.NotReady => "not_ready",
            _ => throw new ArgumentOutOfRangeException(nameof(state), state, null)
        };
    }
}

public sealed record LivenessResponse(string Status);

public sealed record ReadinessResponse(
    string Status,
    PlatformHealth Platform,
    CatalogHealth Catalog,
    string? ReasonCode,
    string TraceId);

public sealed record PlatformHealth(string Database, string Migrations);

public sealed record CatalogHealth(string State);
