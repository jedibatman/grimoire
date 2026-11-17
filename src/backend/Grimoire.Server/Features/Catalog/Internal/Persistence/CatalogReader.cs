using Grimoire.Server.Features.Catalog.Contracts;
using Microsoft.EntityFrameworkCore;

namespace Grimoire.Server.Features.Catalog.Internal.Persistence;

internal sealed class CatalogReader(
    IDbContextFactory<LegacyCatalogDbContext> contextFactory,
    CatalogReadiness readiness) : ICatalogReader
{
    public const int PageSize = 20;
    public const int MaximumSearchLength = 200;

    public async Task<CatalogPage> ListAsync(
        string? query,
        int page,
        CancellationToken cancellationToken)
    {
        if (page <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(page), "Page must be positive.");
        }

        var searchText = query?.Trim();
        if (searchText?.Length > MaximumSearchLength)
        {
            throw new ArgumentOutOfRangeException(
                nameof(query),
                $"Search text must be at most {MaximumSearchLength} characters.");
        }

        var state = await EnsureAvailableAsync(cancellationToken);
        try
        {
            return await ReadPageAsync(searchText, page, cancellationToken);
        }
        catch (Exception exception) when (CatalogReadFailures.IsPrivilegeDenied(exception))
        {
            throw PrivilegeDenied(state);
        }
    }

    private async Task<CatalogPage> ReadPageAsync(
        string? searchText,
        int page,
        CancellationToken cancellationToken)
    {
        await using var context = await contextFactory.CreateDbContextAsync(cancellationToken);

        var cards = context.OracleCards
            .AsNoTracking()
            .Where(card => card.Game == "mtg" && card.Provider == "scryfall");
        if (!string.IsNullOrWhiteSpace(searchText))
        {
            var pattern = $"%{EscapeLikePattern(searchText)}%";
            cards = cards.Where(card =>
                EF.Functions.ILike(card.SearchText, pattern, "\\"));
        }

        var offset = checked((page - 1) * PageSize);
        var boundedCards = cards
            .OrderBy(card => card.Name)
            .ThenBy(card => card.Id)
            .Skip(offset)
            .Take(PageSize + 1);

        var rows = await (
                from card in boundedCards
                join candidatePrint in context.Prints.AsNoTracking()
                    on new { PrintId = card.FeaturedPrintId, OracleCardId = card.Id }
                    equals new
                    {
                        PrintId = (Guid?)candidatePrint.Id,
                        candidatePrint.OracleCardId
                    }
                    into featuredPrints
                from featuredPrint in featuredPrints.DefaultIfEmpty()
                orderby card.Name, card.Id
                select new CatalogListRow(
                    card.Id,
                    card.Name,
                    card.FaceNames,
                    featuredPrint == null ? null : featuredPrint.Id,
                    featuredPrint == null ? null : featuredPrint.SetCode,
                    featuredPrint == null ? null : featuredPrint.SetName,
                    featuredPrint == null ? null : featuredPrint.CollectorNumber,
                    featuredPrint == null ? null : featuredPrint.ReleasedAt,
                    featuredPrint == null ? null : featuredPrint.ImageUri))
            .ToListAsync(cancellationToken);

        var items = rows
            .Take(PageSize)
            .Select(static row => new CatalogCardSummary(
                row.Id,
                row.Name,
                row.FaceNames,
                row.FeaturedPrintId,
                row.SetCode,
                row.SetName,
                row.CollectorNumber,
                row.ReleasedAt,
                row.ImageUri))
            .ToArray();

        return new CatalogPage(items, page, PageSize, rows.Count > PageSize);
    }

    public async Task<CatalogCardDetail?> GetDetailAsync(
        Guid id,
        CancellationToken cancellationToken)
    {
        var state = await EnsureAvailableAsync(cancellationToken);
        try
        {
            return await ReadDetailAsync(id, cancellationToken);
        }
        catch (Exception exception) when (CatalogReadFailures.IsPrivilegeDenied(exception))
        {
            throw PrivilegeDenied(state);
        }
    }

    private async Task<CatalogCardDetail?> ReadDetailAsync(
        Guid id,
        CancellationToken cancellationToken)
    {
        await using var context = await contextFactory.CreateDbContextAsync(cancellationToken);

        var row = await (
                from card in context.OracleCards.AsNoTracking()
                where card.Id == id &&
                      card.Game == "mtg" &&
                      card.Provider == "scryfall"
                join candidatePrint in context.Prints.AsNoTracking()
                    on new { PrintId = card.FeaturedPrintId, OracleCardId = card.Id }
                    equals new
                    {
                        PrintId = (Guid?)candidatePrint.Id,
                        candidatePrint.OracleCardId
                    }
                    into featuredPrints
                from featuredPrint in featuredPrints.DefaultIfEmpty()
                select new CatalogDetailRow(
                    card.Id,
                    card.Name,
                    card.FaceNames,
                    featuredPrint == null ? null : featuredPrint.Id,
                    featuredPrint == null ? null : featuredPrint.SetCode,
                    featuredPrint == null ? null : featuredPrint.SetName,
                    featuredPrint == null ? null : featuredPrint.CollectorNumber,
                    featuredPrint == null ? null : featuredPrint.ReleasedAt,
                    featuredPrint == null ? null : featuredPrint.ImageUri,
                    featuredPrint == null ? null : featuredPrint.ScryfallUri))
            .SingleOrDefaultAsync(cancellationToken);

        if (row is null)
        {
            return null;
        }

        var detailFeaturedPrint = row.FeaturedPrintId is null
            ? null
            : new CatalogFeaturedPrint(
                row.FeaturedPrintId.Value,
                row.SetCode!,
                row.SetName!,
                row.CollectorNumber!,
                row.ReleasedAt,
                row.ImageUri,
                row.ScryfallUri);

        return new CatalogCardDetail(row.Id, row.Name, row.FaceNames, detailFeaturedPrint);
    }

    public static string EscapeLikePattern(string value)
    {
        ArgumentNullException.ThrowIfNull(value);

        return value
            .Replace("\\", "\\\\", StringComparison.Ordinal)
            .Replace("%", "\\%", StringComparison.Ordinal)
            .Replace("_", "\\_", StringComparison.Ordinal);
    }

    private async Task<CatalogStateResult> EnsureAvailableAsync(CancellationToken cancellationToken)
    {
        var state = await readiness.ObserveStateAsync(cancellationToken);
        if (state.State != CatalogState.Available)
        {
            throw new CatalogUnavailableException(state);
        }

        return state;
    }

    // A privilege revoked after inspection fails the read with 42501. The catalog is
    // then unavailable (503), and the cached Available state must not outlive it.
    private CatalogUnavailableException PrivilegeDenied(CatalogStateResult state)
    {
        readiness.Invalidate();
        return new CatalogUnavailableException(CatalogReadFailures.PrivilegeDenied(state));
    }

    private sealed record CatalogListRow(
        Guid Id,
        string Name,
        string[] FaceNames,
        Guid? FeaturedPrintId,
        string? SetCode,
        string? SetName,
        string? CollectorNumber,
        DateOnly? ReleasedAt,
        string? ImageUri);

    private sealed record CatalogDetailRow(
        Guid Id,
        string Name,
        string[] FaceNames,
        Guid? FeaturedPrintId,
        string? SetCode,
        string? SetName,
        string? CollectorNumber,
        DateOnly? ReleasedAt,
        string? ImageUri,
        string? ScryfallUri);
}

internal sealed class CatalogUnavailableException(CatalogStateResult state) :
    InvalidOperationException($"Legacy catalog is {CatalogStateTokens.ToToken(state.State)}.")
{
    public CatalogStateResult State { get; } = state;
}
