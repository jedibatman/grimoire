using System.Collections.Immutable;
using System.Globalization;
using System.Text;
using Grimoire.GameRules.Canonical;
using Grimoire.GameRules.Capabilities;
using Grimoire.GameRules.Engine;
using Grimoire.GameRules.Snapshots;
using Grimoire.Server.Features.Catalog.Contracts;
using Grimoire.Server.Features.Decks.Contracts;
using Grimoire.Server.Features.Playtesting.Internal.Adapter;

namespace Grimoire.Server.Features.Playtesting.Internal.Readiness;

/// <summary>Everything one readiness evaluation reads, loaded once by the caller.</summary>
/// <param name="HumanDeck">The route's deck.</param>
/// <param name="OpponentDecks">The three opponents, in request order.</param>
/// <param name="CardFacts">The catalog facts of the four decks' Oracle cards, by Oracle card.</param>
/// <param name="Ruleset">The latest completed ruleset, or null.</param>
/// <param name="Banlist">The latest completed Commander banlist snapshot with its entries, or null.</param>
/// <param name="CatalogReady">Whether the catalog is Commander-ready.</param>
/// <param name="Seed">The game seed.</param>
internal sealed record PlaytestReadinessInputs(
    DeckConstruction HumanDeck,
    ImmutableArray<DeckConstruction> OpponentDecks,
    IReadOnlyDictionary<Guid, DeckCatalogCardFacts> CardFacts,
    RulesetManifest? Ruleset,
    DeckCommanderBanlistSnapshot? Banlist,
    bool CatalogReady,
    string Seed)
{
    /// <summary>Prints only the readiness flag: never the seed, the decks, or the cards.</summary>
    private bool PrintMembers(StringBuilder builder)
    {
        builder.Append("CatalogReady = ").Append(CatalogReady ? "true" : "false");
        return true;
    }
}

/// <summary>The table and deck blocker codes readiness adds to the Commander validation codes.</summary>
internal static class PlaytestReadinessCodes
{
    public const string RulesetMissing = "ruleset_missing";
    public const string RulesetIncomplete = "ruleset_incomplete";
    public const string BanlistSnapshotMissing = "banlist_snapshot_missing";
    public const string BanlistSnapshotIncomplete = "banlist_snapshot_incomplete";
    public const string BanlistUnresolvedEntries = "banlist_unresolved_entries";
    public const string CatalogInsufficient = "catalog_insufficient";
    public const string BanlistViolation = "banlist_violation";
    public const string UnsupportedCardCapabilities = "unsupported_card_capabilities";
}

/// <summary>
/// Evaluates readiness on explicit inputs and reads nothing. It builds the table through the
/// adapter and validates each deck through the explicit-input form of the Commander
/// validation with its construction, its card facts, no banlist snapshot, and the loaded
/// readiness flag; the banlist violations come from the loaded entries alone, so a ban is
/// reported once. Table blockers come first (ruleset, banlist snapshot, unresolved banlist
/// entries, catalog), then each seat's: its construction errors grouped by code, its banned
/// cards, and its unsupported cards.
/// </summary>
internal sealed class PlaytestReadinessEvaluator(IPlaytestAdapter adapter, IDeckCommanderValidation validation)
{
    private const string CompletedStatus = "completed";
    private const string BannedRestriction = "banned";
    private const string ResolvedStatus = "resolved";

    private static readonly string[] UnresolvedStatuses = ["unresolved", "ambiguous"];

    /// <summary>The report and the table built from the same inputs.</summary>
    public PlaytestPreparation.Prepared Evaluate(PlaytestReadinessInputs inputs)
    {
        ArgumentNullException.ThrowIfNull(inputs);
        ArgumentNullException.ThrowIfNull(inputs.CardFacts);
        var cardFacts = inputs.CardFacts;
        ImmutableArray<DeckConstruction> constructions = [inputs.HumanDeck, .. inputs.OpponentDecks];
        string? NameOf(Guid id) => cardFacts.TryGetValue(id, out var facts) ? facts.Name : null;

        var table = adapter.Build(new PlaytestTableInput(
            PlaytestDeckMapping.ToDeck(inputs.HumanDeck, NameOf),
            [.. inputs.OpponentDecks.Select(deck => PlaytestDeckMapping.ToDeck(deck, NameOf))],
            cardFacts,
            inputs.Ruleset,
            PlaytestDeckMapping.ToManifest(inputs.Banlist),
            inputs.Seed));

        var tableBlockers = TableBlockers(inputs);
        var mapped = new Dictionary<Guid, CatalogCardFacts>();
        var bannedCardIds = BannedCardIds(inputs.Banlist);
        var capabilities = table.Bundle.Capabilities ??
            throw new InvalidOperationException("The adapter built a table without a capability bundle.");
        var unsupportedCardIds = capabilities.UnsupportedCardIds.ToHashSet(StringComparer.Ordinal);
        var deckResults = constructions
            .Select((construction, index) => DeckResult(
                construction,
                table.Seats[index],
                table.Assignments[index],
                ValidationFacts(construction, cardFacts, mapped),
                inputs,
                capabilities,
                bannedCardIds,
                unsupportedCardIds))
            .ToImmutableArray();

        ImmutableArray<PlaytestReadinessBlocker> blockers =
            [.. tableBlockers, .. deckResults.SelectMany(static result => result.Blockers)];
        var report = new PlaytestReadinessReport(
            blockers.IsEmpty,
            blockers,
            deckResults,
            new PlaytestReadinessFacts(
                table.SessionFingerprint,
                table.Bundle.Digest(),
                inputs.Ruleset?.Status,
                inputs.Ruleset?.RulesVersion,
                inputs.Banlist?.Id,
                inputs.Banlist?.Status,
                UnresolvedCount(inputs.Banlist),
                inputs.CatalogReady,
                capabilities.Version,
                capabilities.UnsupportedCardIds.Length));
        return new PlaytestPreparation.Prepared(report, table);
    }

    private static ImmutableArray<PlaytestReadinessBlocker> TableBlockers(PlaytestReadinessInputs inputs)
    {
        var blockers = ImmutableArray.CreateBuilder<PlaytestReadinessBlocker>();
        if (inputs.Ruleset is null)
        {
            blockers.Add(TableBlocker(PlaytestReadinessCodes.RulesetMissing, "No completed Magic ruleset snapshot is available."));
        }
        else if (!string.Equals(inputs.Ruleset.Status, CompletedStatus, StringComparison.Ordinal))
        {
            blockers.Add(TableBlocker(
                PlaytestReadinessCodes.RulesetIncomplete,
                "The selected Magic ruleset snapshot is not completed.",
                details: RulesValue.Map(("status", inputs.Ruleset.Status))));
        }

        if (inputs.Banlist is null)
        {
            blockers.Add(TableBlocker(PlaytestReadinessCodes.BanlistSnapshotMissing, "No Commander banlist snapshot is available."));
        }
        else if (!string.Equals(inputs.Banlist.Status, CompletedStatus, StringComparison.Ordinal))
        {
            blockers.Add(TableBlocker(
                PlaytestReadinessCodes.BanlistSnapshotIncomplete,
                "The selected Commander banlist snapshot is not completed.",
                details: RulesValue.Map(("status", inputs.Banlist.Status))));
        }

        if (UnresolvedCount(inputs.Banlist) is > 0 and var unresolved)
        {
            blockers.Add(TableBlocker(
                PlaytestReadinessCodes.BanlistUnresolvedEntries,
                "The Commander banlist has unresolved entries.",
                unresolved));
        }

        if (!inputs.CatalogReady)
        {
            blockers.Add(TableBlocker(
                PlaytestReadinessCodes.CatalogInsufficient,
                "The local MTG catalog is not ready for Commander playtesting."));
        }

        return blockers.ToImmutable();
    }

    private PlaytestDeckReadiness DeckResult(
        DeckConstruction construction,
        Seat seat,
        PlaytestSeatAssignment assignment,
        List<CatalogCardFacts> facts,
        PlaytestReadinessInputs inputs,
        CapabilityBundle capabilities,
        HashSet<string> bannedCardIds,
        HashSet<string> unsupportedCardIds)
    {
        var report = validation.Validate(construction, facts, banlistSnapshot: null, inputs.CatalogReady);
        ImmutableArray<PlaytestReadinessBlocker> blockers =
        [
            .. ValidationBlockers(construction, report),
            .. BanlistBlockers(construction, seat, bannedCardIds, inputs.Banlist),
            .. UnsupportedBlockers(construction, seat, unsupportedCardIds, capabilities),
        ];
        return new PlaytestDeckReadiness(
            construction.Id,
            construction.Name,
            construction.Format,
            assignment.PlayerId,
            assignment.Controller,
            blockers.IsEmpty,
            report.Status,
            blockers);
    }

    /// <summary>The library facts of the construction's cards that have catalog facts, each mapped once per evaluation.</summary>
    private List<CatalogCardFacts> ValidationFacts(
        DeckConstruction construction,
        IReadOnlyDictionary<Guid, DeckCatalogCardFacts> cardFacts,
        Dictionary<Guid, CatalogCardFacts> mapped)
    {
        var facts = new List<CatalogCardFacts>();
        foreach (var id in PlaytestDeckMapping.OracleCardIds(construction))
        {
            if (!cardFacts.TryGetValue(id, out var raw))
            {
                continue;
            }

            if (!mapped.TryGetValue(id, out var library))
            {
                library = adapter.MapFacts(raw);
                mapped[id] = library;
            }

            facts.Add(library);
        }

        return facts;
    }

    /// <summary>One blocker per error code, ordered by code, each listing its issues in check order.</summary>
    private static IEnumerable<PlaytestReadinessBlocker> ValidationBlockers(
        DeckConstruction construction,
        DeckCommanderValidationReport report) =>
        report.Errors
            .GroupBy(static issue => issue.Code, StringComparer.Ordinal)
            .OrderBy(static group => group.Key, StringComparer.Ordinal)
            .Select(group =>
            {
                var issues = group.ToList();
                var message = issues.Count == 1
                    ? string.Create(CultureInfo.InvariantCulture, $"{construction.Name} has a Commander construction issue: {group.Key}.")
                    : string.Create(CultureInfo.InvariantCulture, $"{construction.Name} has {issues.Count} Commander construction issues: {group.Key}.");
                return DeckBlocker(
                    construction,
                    group.Key,
                    message,
                    issues.Count,
                    RulesValue.Map(("issues", RulesValue.List(issues.Select(IssueDetails)))));
            });

    /// <summary>The seat's cards a resolved card-specific ban names, once each, as one blocker.</summary>
    private static IEnumerable<PlaytestReadinessBlocker> BanlistBlockers(
        DeckConstruction construction,
        Seat seat,
        HashSet<string> bannedCardIds,
        DeckCommanderBanlistSnapshot? banlist)
    {
        var banned = DistinctSeatCards(seat).Where(card => bannedCardIds.Contains(card.CardId)).ToList();
        if (banned.Count == 0)
        {
            yield break;
        }

        yield return DeckBlocker(
            construction,
            PlaytestReadinessCodes.BanlistViolation,
            string.Create(CultureInfo.InvariantCulture, $"{construction.Name} includes cards banned in Commander."),
            banned.Count,
            RulesValue.Map(
                ("banlist_snapshot_id", banlist is null ? RulesValue.Null : (RulesValue)PlaytestDeckMapping.Text(banlist.Id)),
                ("cards", RulesValue.List(banned.Select(static card => (RulesValue)RulesValue.Map(
                    ("oracle_card_id", card.CardId),
                    ("name", card.Name)))))));
    }

    /// <summary>The seat's cards the capability bundle does not support, once each, by case-folded name and then identifier.</summary>
    private static IEnumerable<PlaytestReadinessBlocker> UnsupportedBlockers(
        DeckConstruction construction,
        Seat seat,
        HashSet<string> unsupportedCardIds,
        CapabilityBundle capabilities)
    {
        var unsupported = DistinctSeatCards(seat)
            .Where(card => unsupportedCardIds.Contains(card.CardId))
            .OrderBy(static card => TextCaseMapping.Downcase(card.Name ?? ""), TextCaseMapping.BinaryComparer)
            .ThenBy(static card => card.CardId, StringComparer.Ordinal)
            .ToList();
        if (unsupported.Count == 0)
        {
            yield break;
        }

        yield return DeckBlocker(
            construction,
            PlaytestReadinessCodes.UnsupportedCardCapabilities,
            string.Create(
                CultureInfo.InvariantCulture,
                $"{construction.Name} includes cards that are not supported by the playtester capability bundle."),
            unsupported.Count,
            RulesValue.Map(("cards", RulesValue.List(unsupported.Select(card => (RulesValue)UnsupportedCard(card, capabilities.CardsByOracleId))))));
    }

    private static RulesMap UnsupportedCard(SeatCard card, ImmutableSortedDictionary<string, CardCapability> capabilities)
    {
        ImmutableArray<string> reasons = capabilities.TryGetValue(card.CardId, out var capability) ? capability.UnsupportedReasons : [];
        return RulesValue.Map(
            ("oracle_card_id", card.CardId),
            ("name", card.Name),
            ("reasons", Texts(reasons)));
    }

    /// <summary>The seat's commanders and then its library, each card once, in seat order.</summary>
    private static IEnumerable<SeatCard> DistinctSeatCards(Seat seat)
    {
        var seen = new HashSet<string>(StringComparer.Ordinal);
        return seat.Commanders.Concat(seat.Library).Where(card => seen.Add(card.CardId));
    }

    private static HashSet<string> BannedCardIds(DeckCommanderBanlistSnapshot? banlist) =>
        banlist is null
            ? []
            : banlist.Entries
                .Where(static entry =>
                    string.Equals(entry.RestrictionKind, BannedRestriction, StringComparison.Ordinal) &&
                    string.Equals(entry.ResolutionStatus, ResolvedStatus, StringComparison.Ordinal) &&
                    entry.OracleCardId is not null)
                .Select(static entry => PlaytestDeckMapping.Text(entry.OracleCardId!.Value))
                .ToHashSet(StringComparer.Ordinal);

    private static int UnresolvedCount(DeckCommanderBanlistSnapshot? banlist) =>
        banlist is null ? 0 : banlist.Entries.Count(static entry => UnresolvedStatuses.Contains(entry.ResolutionStatus, StringComparer.Ordinal));

    /// <summary>An issue's detail members that are set, by their snake_case names; the code and message are left out.</summary>
    private static RulesValue IssueDetails(DeckCommanderValidationIssue issue)
    {
        var entries = new List<(string Key, RulesValue Value)>();
        if (issue.OracleCardId is { } oracleCardId)
        {
            entries.Add(("oracle_card_id", PlaytestDeckMapping.Text(oracleCardId)));
        }

        if (issue.Name is { } name)
        {
            entries.Add(("name", name));
        }

        if (issue.Section is { } section)
        {
            entries.Add(("section", section));
        }

        if (issue.Quantity is { } quantity)
        {
            entries.Add(("quantity", quantity));
        }

        if (issue.Format is { } format)
        {
            entries.Add(("format", format));
        }

        if (issue.CommanderCount is { } commanderCount)
        {
            entries.Add(("commander_count", (long)commanderCount));
        }

        if (issue.Roles is { } roles)
        {
            entries.Add(("roles", Texts(roles)));
        }

        if (issue.TotalPlayableQuantity is { } totalPlayableQuantity)
        {
            entries.Add(("total_playable_quantity", totalPlayableQuantity));
        }

        if (issue.SideboardQuantity is { } sideboardQuantity)
        {
            entries.Add(("sideboard_quantity", sideboardQuantity));
        }

        if (issue.Colors is { } colors)
        {
            entries.Add(("colors", Texts(colors)));
        }

        if (issue.Legality is { } legality)
        {
            entries.Add(("legality", legality));
        }

        if (issue.BanlistSnapshotId is { } banlistSnapshotId)
        {
            entries.Add(("banlist_snapshot_id", PlaytestDeckMapping.Text(banlistSnapshotId)));
        }

        if (issue.Count is { } count)
        {
            entries.Add(("count", (long)count));
        }

        if (issue.Reasons is { } reasons)
        {
            entries.Add(("reasons", Texts(reasons)));
        }

        return RulesValue.Map(entries);
    }

    private static RulesList Texts(IEnumerable<string> values) => RulesValue.List(values.Select(static value => (RulesValue)value));

    private static PlaytestReadinessBlocker TableBlocker(string code, string message, int count = 1, RulesMap? details = null) =>
        new(PlaytestBlockerScopes.Table, null, null, code, message, count, details ?? RulesValue.EmptyMap);

    private static PlaytestReadinessBlocker DeckBlocker(
        DeckConstruction construction,
        string code,
        string message,
        int count,
        RulesMap details) =>
        new(PlaytestBlockerScopes.Deck, construction.Id, construction.Name, code, message, count, details);
}
