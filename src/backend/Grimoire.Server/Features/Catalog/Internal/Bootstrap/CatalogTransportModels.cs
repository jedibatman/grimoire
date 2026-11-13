using System.Text.Json.Serialization;
using Grimoire.Server.Features.Catalog.Contracts;
using Persistence = Grimoire.Server.Features.Catalog.Internal.Persistence;

namespace Grimoire.Server.Features.Catalog.Internal.Bootstrap;

// Feature-owned transport DTOs for the bootstrap catalog endpoints. Their type
// names are the OpenAPI schema names the browser contract is generated from.

internal sealed record CatalogCardPage(
    IReadOnlyList<CatalogCardSummary> Data,
    CatalogCardPageMeta Meta);

internal sealed record CatalogCardPageMeta(
    int Page,
    int PageSize,
    bool HasMore,
    string? Query);

internal sealed record CatalogCardSummary(
    Guid Id,
    string Name,
    IReadOnlyList<string> FaceNames,
    CatalogPrintSummary? FeaturedPrint);

internal sealed record CatalogPrintSummary(
    Guid Id,
    string SetCode,
    string SetName,
    string CollectorNumber,
    DateOnly? ReleasedAt,
    string? ImageUri);

internal sealed record CatalogCardDetail(
    Guid Id,
    string Name,
    IReadOnlyList<string> FaceNames,
    CatalogPrintDetail? FeaturedPrint);

internal sealed record CatalogPrintDetail(
    Guid Id,
    string SetCode,
    string SetName,
    string CollectorNumber,
    DateOnly? ReleasedAt,
    string? ImageUri,
    string? ScryfallUri);

/// <summary>
/// Documents the 503 Problem Details body in the OpenAPI document. The runtime body
/// is written by the shared Problem Details service with the same members.
/// </summary>
internal sealed record CatalogUnavailableProblemDetails(
    string Type,
    string Title,
    int Status,
    string Instance,
    string TraceId,
    CatalogUnavailableState CatalogState);

[JsonConverter(typeof(JsonStringEnumConverter<CatalogUnavailableState>))]
internal enum CatalogUnavailableState
{
    [JsonStringEnumMemberName(CatalogStateTokens.Absent)]
    Absent,

    [JsonStringEnumMemberName(CatalogStateTokens.Incompatible)]
    Incompatible,

    [JsonStringEnumMemberName(CatalogStateTokens.NotReady)]
    NotReady
}

internal static class CatalogTransportMapping
{
    public static CatalogCardPage ToTransport(Persistence.CatalogPage page, string? query)
    {
        ArgumentNullException.ThrowIfNull(page);

        return new CatalogCardPage(
            [.. page.Items.Select(ToTransport)],
            new CatalogCardPageMeta(page.Page, page.PageSize, page.HasMore, query));
    }

    public static CatalogCardDetail ToTransport(Persistence.CatalogCardDetail card)
    {
        ArgumentNullException.ThrowIfNull(card);

        var print = card.FeaturedPrint;

        return new CatalogCardDetail(
            card.Id,
            card.Name,
            [.. card.FaceNames],
            print is null
                ? null
                : new CatalogPrintDetail(
                    print.Id,
                    print.SetCode,
                    print.SetName,
                    print.CollectorNumber,
                    print.ReleasedAt,
                    print.ImageUri,
                    print.ScryfallUri));
    }

    private static CatalogCardSummary ToTransport(Persistence.CatalogCardSummary card)
    {
        return new CatalogCardSummary(
            card.Id,
            card.Name,
            [.. card.FaceNames],
            card.FeaturedPrintId is { } printId
                ? new CatalogPrintSummary(
                    printId,
                    card.SetCode!,
                    card.SetName!,
                    card.CollectorNumber!,
                    card.ReleasedAt,
                    card.ImageUri)
                : null);
    }
}
