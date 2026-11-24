namespace Grimoire.Server.Features.Decks.Contracts;

/// <summary>A completed banlist snapshot with its entries.</summary>
/// <param name="Id">The snapshot identifier.</param>
/// <param name="Format">The format token, for example <c>commander</c>.</param>
/// <param name="SourceKind">The source kind token: <c>url</c>, <c>file</c>, or <c>manual</c>.</param>
/// <param name="SourceUri">Where the source came from.</param>
/// <param name="SourceVersion">The source's version label.</param>
/// <param name="SourceSha256">The SHA-256 of the source, as stored.</param>
/// <param name="EffectiveDate">The date the banlist takes effect, or null when the source gives none.</param>
/// <param name="Status">The status token; always <c>completed</c> from the reader.</param>
/// <param name="IngestedAt">When the snapshot was ingested, in UTC at whole seconds.</param>
/// <param name="EntryCount">The stored entry count.</param>
/// <param name="UnresolvedEntryCount">The stored count of entries not resolved to one Oracle card.</param>
/// <param name="Entries">The entries, ordered by normalized name and then source name.</param>
public sealed record DeckCommanderBanlistSnapshot(
    Guid Id,
    string Format,
    string SourceKind,
    string SourceUri,
    string SourceVersion,
    string SourceSha256,
    DateOnly? EffectiveDate,
    string Status,
    DateTimeOffset IngestedAt,
    int EntryCount,
    int UnresolvedEntryCount,
    IReadOnlyList<DeckCommanderBanlistEntry> Entries);

/// <summary>One banlist entry.</summary>
/// <param name="OracleCardId">The resolved Oracle card, or null when unresolved or no longer in the catalog.</param>
/// <param name="SourceName">The name as the source lists it.</param>
/// <param name="NormalizedName">The normalized name the entry was resolved by.</param>
/// <param name="RestrictionKind">
/// The restriction token: <c>banned</c>, <c>restricted</c>, <c>companion_only</c>,
/// <c>category</c>, or <c>unsupported_mechanic</c>.
/// </param>
/// <param name="ConditionText">The condition text of a conditional restriction, if any.</param>
/// <param name="Category">The category of a category restriction, if any.</param>
/// <param name="ResolutionStatus">
/// The resolution token: <c>resolved</c>, <c>category</c>, <c>unresolved</c>, or <c>ambiguous</c>.
/// </param>
/// <param name="ResolutionNotes">Notes on the resolution, if any.</param>
public sealed record DeckCommanderBanlistEntry(
    Guid? OracleCardId,
    string SourceName,
    string NormalizedName,
    string RestrictionKind,
    string? ConditionText,
    string? Category,
    string ResolutionStatus,
    string? ResolutionNotes);

/// <summary>
/// Reads the latest completed banlist snapshot for a format. It only reads; nothing in
/// Decks writes the banlist tables.
/// </summary>
public interface IDeckCommanderBanlistReader
{
    /// <summary>
    /// The latest completed snapshot for <paramref name="format"/>, by effective date
    /// descending with undated snapshots last, then ingestion time descending, with its
    /// entries. The available value is null when no completed snapshot exists.
    /// </summary>
    Task<DecksResult<DeckCommanderBanlistSnapshot?>> ReadLatestAsync(string format, CancellationToken cancellationToken);
}
