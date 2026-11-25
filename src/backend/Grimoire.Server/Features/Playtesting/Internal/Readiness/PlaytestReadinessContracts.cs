using System.Collections.Immutable;
using Grimoire.GameRules.Canonical;
using Grimoire.Server.Features.Catalog.Contracts;
using Grimoire.Server.Features.Decks.Contracts;
using Grimoire.Server.Features.Playtesting.Internal.Adapter;
using Grimoire.Server.Features.Playtesting.Internal.Persistence;

namespace Grimoire.Server.Features.Playtesting.Internal.Readiness;

/// <summary>A table request: the route's deck and the opponents as the browser sent them.</summary>
/// <param name="HumanDeckId">The route's deck.</param>
/// <param name="OpponentDeckIds">The opponent identifiers as sent, unparsed, in request order.</param>
internal sealed record PlaytestTableRequest(Guid HumanDeckId, ImmutableArray<string> OpponentDeckIds);

/// <summary>The blocker scopes.</summary>
internal static class PlaytestBlockerScopes
{
    public const string Table = "table";
    public const string Deck = "deck";
}

/// <summary>One readiness blocker.</summary>
/// <param name="Scope"><c>table</c> or <c>deck</c>.</param>
/// <param name="DeckId">The deck of a deck blocker; null for a table blocker.</param>
/// <param name="DeckName">The deck name of a deck blocker; null for a table blocker.</param>
/// <param name="Code">The blocker code.</param>
/// <param name="Message">The sentence shown for it.</param>
/// <param name="Count">How many issues, entries, or cards it covers; 1 when it names none.</param>
/// <param name="Details">The blocker's details, as the old report carried them.</param>
internal sealed record PlaytestReadinessBlocker(
    string Scope,
    Guid? DeckId,
    string? DeckName,
    string Code,
    string Message,
    int Count,
    RulesMap Details);

/// <summary>One seat's readiness.</summary>
internal sealed record PlaytestDeckReadiness(
    Guid DeckId,
    string DeckName,
    string Format,
    string PlayerId,
    PlaytestSeatController Controller,
    bool Ready,
    DeckCommanderValidationStatus ValidationStatus,
    ImmutableArray<PlaytestReadinessBlocker> Blockers);

/// <summary>The inputs a readiness report was evaluated from.</summary>
internal sealed record PlaytestReadinessFacts(
    string SessionFingerprint,
    string SnapshotDigest,
    string? RulesetStatus,
    string? RulesetVersion,
    Guid? BanlistSnapshotId,
    string? BanlistStatus,
    int BanlistUnresolvedEntryCount,
    bool CatalogReady,
    string CapabilityBundleVersion,
    int UnsupportedCardCount);

/// <summary>
/// The grouped readiness report of one table: table blockers first, then each seat's, with
/// the facts it was evaluated from.
/// </summary>
internal sealed record PlaytestReadinessReport(
    bool Ready,
    ImmutableArray<PlaytestReadinessBlocker> Blockers,
    ImmutableArray<PlaytestDeckReadiness> DeckResults,
    PlaytestReadinessFacts Facts);

/// <summary>The setup of the playtester page for one deck.</summary>
/// <param name="Deck">The route's deck.</param>
/// <param name="Supported">Whether the deck is a Commander deck.</param>
/// <param name="OpponentCandidates">The owner's other Commander decks, in the Decks reader's order.</param>
internal sealed record PlaytestSetup(DeckSummary Deck, bool Supported, ImmutableArray<DeckSummary> OpponentCandidates);

/// <summary>The setup, or why it cannot be read.</summary>
internal abstract record PlaytestSetupRead
{
    private PlaytestSetupRead()
    {
    }

    public sealed record Available(PlaytestSetup Setup) : PlaytestSetupRead;

    /// <summary>The route's deck is missing, foreign, or malformed.</summary>
    public sealed record DeckNotFound : PlaytestSetupRead;

    public sealed record DecksUnavailable(DecksState State) : PlaytestSetupRead;

    public sealed record RulesUnavailable(PlaytestingState State) : PlaytestSetupRead;
}

/// <summary>The table request refusals, checked in this order after the route's deck.</summary>
internal static class PlaytestRequestRejections
{
    public const string MalformedOpponent = "malformed_opponent";
    public const string OpponentCount = "opponent_count";
    public const string DuplicateOpponent = "duplicate_opponent";
    public const string HumanAsOpponent = "human_as_opponent";
    public const string OpponentUnavailable = "opponent_unavailable";
    public const string OpponentNotCommander = "opponent_not_commander";
}

/// <summary>
/// One load of a table: the readiness report and the table built from the same inputs, or
/// why there is none.
/// </summary>
internal abstract record PlaytestPreparation
{
    private PlaytestPreparation()
    {
    }

    /// <summary>The report and the table; start may proceed only when the report is ready.</summary>
    public sealed record Prepared(PlaytestReadinessReport Report, PlaytestTable Table) : PlaytestPreparation;

    /// <summary>The route's deck is missing, foreign, or malformed.</summary>
    public sealed record DeckNotFound : PlaytestPreparation;

    /// <summary>
    /// An opponent check failed: <see cref="Reason"/> is one of
    /// <see cref="PlaytestRequestRejections"/> and <see cref="Message"/> the sentence for it.
    /// </summary>
    public sealed record RequestInvalid(string Reason, string Message) : PlaytestPreparation;

    public sealed record DecksUnavailable(DecksState State) : PlaytestPreparation;

    /// <summary>The catalog card facts or the catalog's Commander readiness could not be read.</summary>
    public sealed record CatalogUnavailable(CatalogState State) : PlaytestPreparation;

    public sealed record RulesUnavailable(PlaytestingState State) : PlaytestPreparation;
}

/// <summary>
/// Readiness and table preparation through the published Decks and Catalog contracts. One
/// preparation loads the four constructions, their card facts, the latest completed
/// ruleset, the latest Commander banlist, and the catalog's Commander readiness once each.
/// </summary>
internal interface IPlaytestReadiness
{
    Task<PlaytestSetupRead> ReadSetupAsync(Guid ownerId, Guid deckId, CancellationToken cancellationToken);

    Task<PlaytestPreparation> PrepareAsync(
        Guid ownerId,
        PlaytestTableRequest request,
        string seed,
        CancellationToken cancellationToken);
}

/// <summary>The pre-action freshness answer.</summary>
internal abstract record PlaytestFreshness
{
    private PlaytestFreshness()
    {
    }

    public sealed record Fresh : PlaytestFreshness;

    /// <summary>The decks whose fingerprint changed, or that were deleted or are no longer Commander decks, sorted.</summary>
    public sealed record Stale(ImmutableArray<Guid> StaleDeckIds) : PlaytestFreshness;

    /// <summary>The Decks gate failed; the session stays live.</summary>
    public sealed record DecksUnavailable(DecksState State) : PlaytestFreshness;
}

/// <summary>The pre-action freshness check (check 6): reloads the four decks and compares their fingerprints.</summary>
internal interface IPlaytestDeckFreshness
{
    Task<PlaytestFreshness> CheckAsync(Guid ownerId, PlaytestTable table, CancellationToken cancellationToken);
}
