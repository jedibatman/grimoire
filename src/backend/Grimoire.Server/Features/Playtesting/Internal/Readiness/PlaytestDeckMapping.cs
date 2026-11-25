using System.Collections.Immutable;
using System.Globalization;
using Grimoire.GameRules.Snapshots;
using Grimoire.Server.Features.Decks.Contracts;
using Grimoire.Server.Features.Playtesting.Internal.Adapter;

namespace Grimoire.Server.Features.Playtesting.Internal.Readiness;

/// <summary>
/// Maps the published Decks records onto the adapter's inputs: a construction onto
/// <see cref="PlaytestDeck"/>, and a banlist snapshot onto the rules library's
/// <see cref="BanlistManifest"/>.
/// </summary>
internal static class PlaytestDeckMapping
{
    /// <summary>The format token every playtest deck must carry.</summary>
    public const string CommanderFormat = "commander";

    /// <summary>The mainboard section token.</summary>
    public const string MainboardSection = "mainboard";

    /// <summary>Whether the construction is a Commander deck.</summary>
    public static bool IsCommander(DeckConstruction construction)
    {
        ArgumentNullException.ThrowIfNull(construction);
        return string.Equals(construction.Format, CommanderFormat, StringComparison.Ordinal);
    }

    /// <summary>
    /// The deck as the adapter reads it: every commander designation and the positive-quantity
    /// mainboard entries, each named by <paramref name="nameOf"/> (null when the card has no name).
    /// </summary>
    public static PlaytestDeck ToDeck(DeckConstruction construction, Func<Guid, string?> nameOf)
    {
        ArgumentNullException.ThrowIfNull(construction);
        ArgumentNullException.ThrowIfNull(nameOf);
        return new PlaytestDeck(
            construction.Id,
            construction.Name,
            construction.Format,
            construction.UpdatedAt,
            [
                .. construction.Commanders.Select(commander => new PlaytestDeckCommander(
                    commander.Id,
                    commander.Position,
                    commander.Role,
                    commander.DesignationId,
                    commander.OracleCardId,
                    commander.CatalogPrintId,
                    commander.InsertedAt,
                    nameOf(commander.OracleCardId))),
            ],
            [
                .. construction.Entries
                    .Where(static entry => entry.Quantity > 0 &&
                        string.Equals(entry.Section, MainboardSection, StringComparison.Ordinal))
                    .Select(entry => new PlaytestDeckEntry(
                        entry.Id,
                        entry.OracleCardId,
                        entry.CatalogPrintId,
                        entry.Quantity,
                        nameOf(entry.OracleCardId))),
            ]);
    }

    /// <summary>Every Oracle card a construction names, in any section or as a commander, once each.</summary>
    public static IEnumerable<Guid> OracleCardIds(DeckConstruction construction)
    {
        ArgumentNullException.ThrowIfNull(construction);
        return construction.Entries.Select(static entry => entry.OracleCardId)
            .Concat(construction.Commanders.Select(static commander => commander.OracleCardId))
            .Distinct();
    }

    /// <summary>
    /// The banlist manifest of a snapshot: its version is the source version, or the source
    /// digest when the source names none. Null stays null.
    /// </summary>
    public static BanlistManifest? ToManifest(DeckCommanderBanlistSnapshot? snapshot)
    {
        if (snapshot is null)
        {
            return null;
        }

        return new BanlistManifest
        {
            Id = Text(snapshot.Id),
            Version = string.IsNullOrEmpty(snapshot.SourceVersion) ? snapshot.SourceSha256 : snapshot.SourceVersion,
            Format = snapshot.Format,
            SourceKind = snapshot.SourceKind,
            SourceUri = snapshot.SourceUri,
            SourceVersion = snapshot.SourceVersion,
            SourceSha256 = snapshot.SourceSha256,
            EffectiveDate = snapshot.EffectiveDate,
            Status = snapshot.Status,
            EntryCount = snapshot.EntryCount,
            UnresolvedEntryCount = snapshot.UnresolvedEntryCount,
            Entries =
            [
                .. snapshot.Entries.Select(static entry => new BanlistEntryManifest
                {
                    OracleCardId = entry.OracleCardId is { } id ? Text(id) : null,
                    SourceName = entry.SourceName,
                    NormalizedName = entry.NormalizedName,
                    RestrictionKind = entry.RestrictionKind,
                    ConditionText = entry.ConditionText,
                    Category = entry.Category,
                    ResolutionStatus = entry.ResolutionStatus,
                    ResolutionNotes = entry.ResolutionNotes,
                }),
            ],
        };
    }

    /// <summary>The card names a built table carries, by Oracle card text, from its seats' commanders and libraries.</summary>
    public static ImmutableDictionary<string, string?> SeatCardNames(PlaytestTable table)
    {
        ArgumentNullException.ThrowIfNull(table);
        var names = ImmutableDictionary.CreateBuilder<string, string?>(StringComparer.Ordinal);
        foreach (var seat in table.Seats)
        {
            foreach (var card in seat.Commanders.Concat(seat.Library))
            {
                names.TryAdd(card.CardId, card.Name);
            }
        }

        return names.ToImmutable();
    }

    /// <summary>An identifier as lowercase hyphenated text.</summary>
    public static string Text(Guid id) => id.ToString("D", CultureInfo.InvariantCulture);
}
