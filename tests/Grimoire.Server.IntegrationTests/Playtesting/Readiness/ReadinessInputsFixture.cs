using System.Collections.Immutable;
using Grimoire.GameRules.Snapshots;
using Grimoire.Server.Features.Catalog.Contracts;
using Grimoire.Server.Features.Decks.Contracts;
using Grimoire.Server.Features.Decks.Internal.Validation;
using Grimoire.Server.Features.Playtesting.Internal.Adapter;
using Grimoire.Server.Features.Playtesting.Internal.Readiness;
using Grimoire.Server.IntegrationTests.Catalog.Support;
using Grimoire.Server.IntegrationTests.Playtesting.Adapter;

namespace Grimoire.Server.IntegrationTests.Playtesting.Readiness;

/// <summary>
/// Explicit readiness inputs built in memory: card facts, constructions, a ruleset, and banlist
/// snapshots, with identifiers derived from labels. The evaluator runs on the real adapter and
/// the real Commander validator behind a recording explicit-input form.
/// </summary>
internal static class ReadinessInputsFixture
{
    public const string Seed = "explicit-readiness-seed";

    public static readonly DateTimeOffset At = new(2026, 11, 24, 8, 15, 30, TimeSpan.Zero);

    public static readonly ImmutableSortedDictionary<string, string> CommanderLegal =
        ImmutableSortedDictionary.CreateRange(StringComparer.Ordinal, [KeyValuePair.Create("commander", "legal")]);

    /// <summary>
    /// A legendary vanilla commander, which the real support contract grants, so a table can be ready.
    /// </summary>
    public static DeckCatalogCardFacts Bears { get; } = Facts(
        "Grizzly Bears", "Legendary Creature — Bear", "{1}{U}", ["U"], power: "2", toughness: "2");

    public static DeckCatalogCardFacts Island { get; } = Facts("Island", "Basic Land — Island", null, ["U"], "({T}: Add {U}.)");

    public static DeckCatalogCardFacts SolRing { get; } = Facts("Sol Ring", "Artifact", "{1}", [], "{T}: Add {C}{C}.");

    /// <summary>A legendary commander with text the compiler cannot lower, so its manifest row is <c>not_supported</c>.</summary>
    public static DeckCatalogCardFacts Unsupported { get; } = Facts(
        "Unsupported Commander",
        "Legendary Creature — Human Advisor",
        "{2}{U}",
        ["U"],
        "At the beginning of your upkeep, goad target creature an opponent controls.",
        power: "2",
        toughness: "3");

    public static DeckCatalogCardFacts RedCardA { get; } = Facts("Red Card A", "Artifact", "{1}", ["R"]);

    public static DeckCatalogCardFacts RedCardB { get; } = Facts("Red Card B", "Artifact", "{1}", ["R"]);

    public static DeckCatalogCardFacts Withheld { get; } = Facts(
        "Withheld Card", "Artifact", "{1}", [], legalities: ImmutableSortedDictionary<string, string>.Empty);

    public static DeckCatalogCardFacts NotLegal { get; } = Facts(
        "Not Legal Card",
        "Artifact",
        "{1}",
        [],
        legalities: ImmutableSortedDictionary.CreateRange(StringComparer.Ordinal, [KeyValuePair.Create("commander", "not_legal")]));

    public static RulesetManifest Ruleset { get; } = new()
    {
        RulesVersion = "explicit-rules-v1",
        EffectiveDate = new DateOnly(2026, 11, 14),
        SourceKind = "file",
        SourceUri = "rules.txt",
        SourceSha256 = new string('a', 64),
        ParserVersion = "structural-v1",
        Status = "completed",
        RuleCount = 5,
        HeadingCount = 2,
    };

    public static Guid SnapshotId { get; } = IdOf("snapshot");

    public static IReadOnlyDictionary<Guid, DeckCatalogCardFacts> AllFacts { get; } =
        PlaytestTableFixture.FactsById(Bears, Island, SolRing, Unsupported, RedCardA, RedCardB, Withheld, NotLegal);

    /// <summary>The real card capability support contract over a manifest with a row for every card in <see cref="AllFacts"/>.</summary>
    public static ICardCapabilitySupport CapabilitySupport { get; } =
        TestSupportManifests.Support(AllFacts.Values.Select(DeckCatalogCardFactsMapping.ToCatalogCardFacts));

    public static Guid IdOf(string label) => PlaytestTableFixture.IdOf(label);

    public static Guid CardId(DeckCatalogCardFacts facts)
    {
        ArgumentNullException.ThrowIfNull(facts);
        return Guid.Parse(facts.OracleCardId);
    }

    public static DeckCatalogCardFacts Facts(
        string name,
        string typeLine,
        string? manaCost,
        string[] colorIdentity,
        string oracleText = "",
        string? power = null,
        string? toughness = null,
        ImmutableSortedDictionary<string, string>? legalities = null) => new()
        {
            OracleCardId = IdOf(name).ToString("D"),
            Name = name,
            Layout = "normal",
            OracleText = oracleText,
            Power = power,
            Toughness = toughness,
            Keywords = [],
            ColorIdentity = [.. colorIdentity],
            Legalities = legalities ?? CommanderLegal,
            Cmc = 1m,
            PayloadName = name,
            PayloadManaCost = manaCost,
            PayloadTypeLine = typeLine,
        };

    /// <summary>A Commander construction with an optional commander and the given mainboard entries.</summary>
    public static DeckConstruction Deck(
        string name,
        DeckCatalogCardFacts? commander,
        params (DeckCatalogCardFacts Card, int Quantity)[] mainboard) =>
        new(
            IdOf("deck:" + name),
            name,
            "commander",
            At,
            At,
            "content",
            [.. mainboard.Select(entry => new DeckConstructionEntry(
                IdOf($"entry:{name}:{entry.Card.Name}"),
                "mainboard",
                CardId(entry.Card),
                null,
                entry.Quantity))],
            commander is null
                ? []
                : [new DeckConstructionCommander(IdOf($"commander:{name}"), 0, "commander", IdOf($"designation:{name}"), CardId(commander), null, At)]);

    /// <summary>A valid supported deck: the commander and 99 Islands.</summary>
    public static DeckConstruction ReadyDeck(string name) => Deck(name, Bears, (Island, 99));

    public static ImmutableArray<DeckConstruction> ReadyOpponents { get; } =
        [ReadyDeck("Opponent A"), ReadyDeck("Opponent B"), ReadyDeck("Opponent C")];

    public static DeckCommanderBanlistSnapshot Snapshot(string status = "completed", params DeckCommanderBanlistEntry[] entries) =>
        new(
            SnapshotId,
            "commander",
            "manual",
            "manual",
            "explicit-banlist-v1",
            new string('c', 64),
            new DateOnly(2026, 11, 1),
            status,
            new DateTimeOffset(2026, 11, 2, 10, 0, 0, TimeSpan.Zero),
            entries.Length,
            entries.Count(static entry => entry.ResolutionStatus is "unresolved" or "ambiguous"),
            entries);

    public static DeckCommanderBanlistEntry Entry(
        string sourceName,
        DeckCatalogCardFacts? card,
        string restrictionKind = "banned",
        string resolutionStatus = "resolved") =>
        new(
            card is null ? null : CardId(card),
            sourceName,
            sourceName.ToLowerInvariant(),
            restrictionKind,
            null,
            null,
            resolutionStatus,
            null);

    public static PlaytestReadinessInputs Inputs(
        DeckConstruction? human = null,
        ImmutableArray<DeckConstruction>? opponents = null,
        RulesetManifest? ruleset = null,
        DeckCommanderBanlistSnapshot? banlist = null,
        bool catalogReady = true,
        bool withRuleset = true,
        bool withBanlist = true,
        IReadOnlyDictionary<Guid, DeckCatalogCardFacts>? facts = null) =>
        new(
            human ?? ReadyDeck("Human"),
            opponents ?? ReadyOpponents,
            facts ?? AllFacts,
            withRuleset ? ruleset ?? Ruleset : null,
            withBanlist ? banlist ?? Snapshot() : null,
            catalogReady,
            Seed);

    /// <summary>
    /// The evaluator over <paramref name="support"/>, by default <see cref="CapabilitySupport"/>,
    /// which grants <see cref="Bears"/>.
    /// </summary>
    public static (PlaytestReadinessEvaluator Evaluator, RecordingValidation Validation) Evaluator(ICardCapabilitySupport? support = null)
    {
        support ??= CapabilitySupport;
        var validation = new RecordingValidation(new ExplicitOnlyValidation(new DeckCommanderValidator(TimeProvider.System, support)));
        return (new PlaytestReadinessEvaluator(new PlaytestAdapter(support), validation), validation);
    }

    public static PlaytestPreparation.Prepared Evaluate(PlaytestReadinessInputs inputs) => Evaluator().Evaluator.Evaluate(inputs);

    /// <summary>The explicit form over the real validator; the default form is never used here.</summary>
    private sealed class ExplicitOnlyValidation(DeckCommanderValidator validator) : IDeckCommanderValidation
    {
        public Task<DecksResult<DeckCommanderValidationReport?>> ValidateAsync(Guid ownerId, Guid deckId, CancellationToken cancellationToken) =>
            throw new InvalidOperationException("Only the explicit-input form is available.");

        public DeckCommanderValidationReport Validate(
            DeckConstruction construction,
            IReadOnlyCollection<CatalogCardFacts> cardFacts,
            DeckCommanderBanlistSnapshot? banlistSnapshot,
            bool commanderReady) =>
            validator.Validate(construction, cardFacts, banlistSnapshot, commanderReady);
    }
}
