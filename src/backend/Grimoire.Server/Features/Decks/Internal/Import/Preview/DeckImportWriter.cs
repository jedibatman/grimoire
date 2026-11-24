using Grimoire.Server.Features.Decks.Internal.Construction;
using Grimoire.Server.Features.Decks.Internal.Persistence;

namespace Grimoire.Server.Features.Decks.Internal.Import.Preview;

/// <summary>
/// Writes a complete import plan in its mode, on the caller's transaction, after the caller
/// has locked the deck and the catalog references: deletes first, then inserts and updates.
/// Every quantity fits the column because a complete preview carries no
/// <c>quantity_too_large</c> issue.
/// </summary>
internal static class DeckImportWriter
{
    public static async Task WriteAsync(
        DecksDbContext context,
        Guid deckId,
        DeckImportMode mode,
        DeckImportPlan plan,
        DeckContent current,
        DateTime now,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(plan);
        ArgumentNullException.ThrowIfNull(current);

        switch (mode)
        {
            case DeckImportMode.MergeAdd:
                await MergeAddAsync(context, deckId, plan, current, now, cancellationToken);
                break;
            case DeckImportMode.ReplaceTouchedSections:
                {
                    var sections = plan.Entries
                        .Select(static entry => DeckConstructionTokens.ToToken(entry.Section))
                        .ToHashSet(StringComparer.Ordinal);
                    await DeckConstructionStore.DeleteEntriesAsync(
                        context,
                        deckId,
                        [.. current.Entries.Where(entry => sections.Contains(entry.Section)).Select(static entry => entry.Id)],
                        cancellationToken);
                    if (plan.Commanders.Count > 0)
                    {
                        await DeckConstructionStore.DeleteCommandersAsync(
                            context,
                            deckId,
                            [.. current.Commanders.Select(static commander => commander.Id)],
                            cancellationToken);
                    }

                    await InsertAsync(context, deckId, plan, plan.Commanders, startPosition: 0, now, cancellationToken);
                    break;
                }

            case DeckImportMode.ReplaceAll:
                await DeckConstructionStore.DeleteEntriesAsync(
                    context,
                    deckId,
                    [.. current.Entries.Select(static entry => entry.Id)],
                    cancellationToken);
                await DeckConstructionStore.DeleteCommandersAsync(
                    context,
                    deckId,
                    [.. current.Commanders.Select(static commander => commander.Id)],
                    cancellationToken);
                await InsertAsync(context, deckId, plan, plan.Commanders, startPosition: 0, now, cancellationToken);
                break;
            default:
                throw new ArgumentOutOfRangeException(nameof(mode), mode, null);
        }
    }

    /// <summary>
    /// Adds each grouped quantity to the matching entry key or inserts the key, and appends
    /// the commanders not already designated after the highest current position.
    /// </summary>
    private static async Task MergeAddAsync(
        DecksDbContext context,
        Guid deckId,
        DeckImportPlan plan,
        DeckContent current,
        DateTime now,
        CancellationToken cancellationToken)
    {
        var existing = current.Entries.ToDictionary(static entry => (entry.Section, entry.OracleCardId, entry.CatalogPrintId));
        var inserts = new List<DeckEntryInsert>();
        foreach (var entry in plan.Entries)
        {
            if (existing.TryGetValue(DeckImportPreviewBuilder.Key(entry), out var match))
            {
                await DeckConstructionStore.UpdateEntryQuantityAsync(
                    context,
                    deckId,
                    match.Id,
                    checked(match.Quantity + (int)entry.Quantity),
                    now,
                    cancellationToken);
            }
            else
            {
                inserts.Add(Insert(entry));
            }
        }

        await DeckConstructionStore.InsertEntriesAsync(context, deckId, inserts, now, cancellationToken);

        var designated = current.Commanders.Select(static commander => commander.OracleCardId).ToHashSet();
        var start = current.Commanders.Count == 0 ? 0 : current.Commanders.Max(static commander => commander.Position) + 1;
        await DeckConstructionStore.InsertCommandersAsync(
            context,
            deckId,
            Positioned([.. plan.Commanders.Where(commander => !designated.Contains(commander.OracleCardId))], start),
            now,
            cancellationToken);
    }

    private static async Task InsertAsync(
        DecksDbContext context,
        Guid deckId,
        DeckImportPlan plan,
        IReadOnlyList<DeckImportCommanderWrite> commanders,
        int startPosition,
        DateTime now,
        CancellationToken cancellationToken)
    {
        await DeckConstructionStore.InsertEntriesAsync(
            context,
            deckId,
            [.. plan.Entries.Select(Insert)],
            now,
            cancellationToken);
        await DeckConstructionStore.InsertCommandersAsync(
            context,
            deckId,
            Positioned(commanders, startPosition),
            now,
            cancellationToken);
    }

    private static DeckEntryInsert Insert(DeckImportEntryWrite entry) => new(
        DeckConstructionTokens.ToToken(entry.Section),
        entry.OracleCardId,
        entry.CatalogPrintId,
        (int)entry.Quantity);

    private static List<DeckCommanderInsert> Positioned(IReadOnlyList<DeckImportCommanderWrite> commanders, int start) =>
        [.. commanders.Select((commander, index) => new DeckCommanderInsert(
            commander.OracleCardId,
            commander.CatalogPrintId,
            commander.Role,
            start + index))];
}
