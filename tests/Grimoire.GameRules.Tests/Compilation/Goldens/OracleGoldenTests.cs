using System.Collections.Immutable;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Nodes;
using Grimoire.GameRules.Canonical;
using Grimoire.GameRules.Compilation;
using Grimoire.GameRules.Snapshots;
using Grimoire.GameRules.Tests.Architecture;
using Grimoire.GameRules.Tests.Compilation.Seed;

namespace Grimoire.GameRules.Tests.Compilation.Goldens;

/// <summary>
/// One goldens file per production or characteristic rule. A production case is one ability line
/// compiled under that production alone, with the catalog keywords the case lists if any, giving
/// its node and line reasons or <c>rejected</c>. A
/// characteristic case is a card's facts compiled under the starter grammar, giving the rule's
/// records, the lines it claims, the outcome, reasons, and capability, or <c>rejected</c> when the
/// rule does not apply. A characteristic case's capability is built from the golden's facts alone, so
/// facts it does not hold, such as color identity, are empty. To accept an intended change, run this class with
/// <c>GRIMOIRE_ORACLE_GOLDENS_WRITE=1</c>, review the diff of the goldens files, and commit them:
/// GRIMOIRE_ORACLE_GOLDENS_WRITE=1 dotnet test --project tests/Grimoire.GameRules.Tests -c Release --filter-class Grimoire.GameRules.Tests.Compilation.Goldens.OracleGoldenTests
/// </summary>
public sealed class OracleGoldenTests
{
    public const string WriteVariable = "GRIMOIRE_ORACLE_GOLDENS_WRITE";

    private const string Rejected = "rejected";
    private const string SyntheticSource = "synthetic";
    private const string SyntheticOracleId = "00000000-0000-0000-0000-000000000000";

    private static readonly JsonSerializerOptions WriteOptions = new()
    {
        WriteIndented = true,
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
    };

    public static string GoldensDirectory => Path.Combine(RepositoryPaths.TestDirectory, "Compilation", "Goldens");

    public static TheoryData<string> Rules => [.. AllRules.Select(static rule => rule.Id)];

    private static IEnumerable<GrammarRule> AllRules => OracleGrammar.Starter.Productions.Concat(OracleGrammar.Starter.CharacteristicRules);

    [Theory]
    [MemberData(nameof(Rules))]
    public void EachCaseCompilesToItsGolden(string ruleId)
    {
        var rule = OracleGrammar.Starter.Rule(ruleId)!;
        var path = Path.Combine(GoldensDirectory, ruleId + ".json");
        var document = JsonNode.Parse(File.ReadAllText(path))!.AsObject();
        Assert.Equal(ruleId, (string?)document["rule"]);
        var cases = document["cases"]!.AsArray();
        if (Environment.GetEnvironmentVariable(WriteVariable) == "1")
        {
            foreach (var golden in cases)
            {
                golden!["expected"] = Evaluate(rule, golden);
            }

            File.WriteAllText(path, document.ToJsonString(WriteOptions) + "\n", new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
        }

        Assert.All(cases, golden =>
        {
            var actual = Evaluate(rule, golden!);
            Assert.True(
                JsonNode.DeepEquals(golden!["expected"], actual),
                $"{ruleId}: \"{(string?)golden["text"]}\" compiled to {actual.ToJsonString(WriteOptions)}");
        });
    }

    [Theory]
    [MemberData(nameof(Rules))]
    public void TheSharedGoldensCheckPassesForEachRule(string ruleId) => Assert.True(GoldensPass(ruleId), ruleId);

    [Fact]
    public void TheSharedGoldensCheckFailsForAnUnknownRule() => Assert.False(GoldensPass("keyword.unknown"));

    [Theory]
    [MemberData(nameof(Rules))]
    public void EachGoldensFileHasEnoughAcceptedSeedCasesAndANearMiss(string ruleId)
    {
        var cases = JsonNode.Parse(File.ReadAllText(Path.Combine(GoldensDirectory, ruleId + ".json")))!["cases"]!.AsArray();

        Assert.True(SeedCasesSuffice(OracleGrammar.Starter.Rule(ruleId)!, cases), ruleId);
        Assert.Contains(cases, static golden => golden!["expected"] is JsonValue value && (string?)value == Rejected);
    }

    [Fact]
    public void AProductionTheSeedPrintsFewerThanThreeTimesHasAGoldenForEachSeedCardItReads()
    {
        var fewer = OracleGrammar.Starter.Productions.Where(static rule => SeedReaders(rule).Count < 3).Select(static rule => rule.Id);

        Assert.Equal(
            [
                OracleGrammar.ActivatedManaLandCount,
                OracleGrammar.UntapArtifactsEachUntap,
                OracleGrammar.DestroyTargetLoseLife,
                OracleGrammar.ExileTargetLoseLife,
                OracleGrammar.ExileCreatureControllerGainsLife,
                OracleGrammar.YouAndTargetOpponentDraw,
                OracleGrammar.DestroyAllCreaturesGainLife,
                OracleGrammar.DestroyUnenchantedCreatures,
                OracleGrammar.DamageEachCreatureByCount,
                OracleGrammar.SearchLandSubtype,
            ],
            fewer);
    }

    [Fact]
    public void AcceptedGoldensRoundTripWithoutAReason()
    {
        foreach (var rule in AllRules)
        {
            var cases = JsonNode.Parse(File.ReadAllText(Path.Combine(GoldensDirectory, rule.Id + ".json")))!["cases"]!.AsArray();
            foreach (var golden in cases.Where(static golden => golden!["expected"] is JsonObject))
            {
                var card = Compile(rule, golden!);
                Assert.DoesNotContain(card.Reasons, static reason => reason.Code == CompilationReasons.RoundTripMismatch);
            }
        }
    }

    [Fact]
    public void SeedCasesMatchTheCommittedSeed()
    {
        var seed = CatalogSeedReader.CommittedCommanderLegalCards.ToDictionary(static card => card.OracleCardId, StringComparer.Ordinal);
        foreach (var rule in AllRules)
        {
            var cases = JsonNode.Parse(File.ReadAllText(Path.Combine(GoldensDirectory, rule.Id + ".json")))!["cases"]!.AsArray();
            foreach (var golden in cases.Where(static golden => (string?)golden!["source"] != SyntheticSource))
            {
                var card = seed[(string)golden!["source"]!];
                if (!rule.IsProduction)
                {
                    Assert.Equal(
                        (card.Name, card.PayloadTypeLine, card.PayloadManaCost, card.Power, card.Toughness, card.OracleText ?? "", string.Join(",", card.Keywords ?? [])),
                        ((string?)golden["name"], (string?)golden["typeLine"], (string?)golden["manaCost"], (string?)golden["power"], (string?)golden["toughness"], (string?)golden["text"], string.Join(",", Keywords(golden))));
                    continue;
                }

                if (golden["keywords"] is not null)
                {
                    Assert.Equal(string.Join(",", card.Keywords ?? []), string.Join(",", Keywords(golden)));
                }

                var selfNames = OracleNormalizer.SelfNames(card.Name, null, (card.PayloadTypeLine ?? "").Contains("Legendary", StringComparison.Ordinal));
                var text = (string)golden["text"]!;
                Assert.DoesNotContain('(', text);
                var line = Assert.Single(OracleNormalizer.Normalize(text, selfNames).Lines);
                Assert.Equal(card.Name, (string?)golden["name"]);
                Assert.Equal(card.PayloadTypeLine, (string?)golden["typeLine"]);
                Assert.Contains(
                    OracleNormalizer.Normalize(card.OracleText, selfNames).Lines,
                    stored => OracleTokens.SameText(stored.Tokens, line.Tokens));
            }
        }
    }

    /// <summary>
    /// Whether the rule's goldens file exists and passes: every case compiles to its expected value,
    /// with at least three accepted seed cases and a near miss. The support manifest calls this, so a
    /// tier follows the goldens the tests check.
    /// </summary>
    internal static bool GoldensPass(string ruleId)
    {
        var rule = OracleGrammar.Starter.Rule(ruleId);
        var path = Path.Combine(GoldensDirectory, ruleId + ".json");
        if (rule is null || !File.Exists(path))
        {
            return false;
        }

        var cases = JsonNode.Parse(File.ReadAllText(path))!["cases"]!.AsArray();
        return SeedCasesSuffice(rule, cases) &&
            cases.Any(static golden => golden!["expected"] is JsonValue value && (string?)value == Rejected) &&
            cases.All(golden => JsonNode.DeepEquals(golden!["expected"], Evaluate(rule, golden)));
    }

    /// <summary>
    /// Whether the goldens hold at least three accepted seed cases. A production the committed seed
    /// prints on fewer than three cards instead needs an accepted golden for every seed card it reads.
    /// </summary>
    private static bool SeedCasesSuffice(GrammarRule rule, JsonArray cases)
    {
        var accepted = cases
            .Where(static golden => (string?)golden!["source"] != SyntheticSource && golden["expected"] is JsonObject)
            .Select(static golden => (string)golden!["source"]!)
            .ToImmutableHashSet(StringComparer.Ordinal);
        if (accepted.Count >= 3)
        {
            return true;
        }

        var readers = rule.IsProduction ? SeedReaders(rule) : [];
        return readers.Count is > 0 and < 3 && readers.SetEquals(accepted);
    }

    /// <summary>The committed seed cards with a line the production reads when compiled under it alone.</summary>
    private static ImmutableHashSet<string> SeedReaders(GrammarRule rule) => SeedReadersByRule.GetOrAdd(rule.Id, _ =>
    [
        .. CatalogSeedReader.CommittedCommanderLegalCards
            .Where(card => OracleCompiler.Compile(card, OracleGrammar.Starter with { Productions = [rule] }).Faces.Any(face => face.Nodes.Any(node => node.Rule == rule.Id)))
            .Select(static card => card.OracleCardId),
    ]);

    private static readonly System.Collections.Concurrent.ConcurrentDictionary<string, ImmutableHashSet<string>> SeedReadersByRule = new(StringComparer.Ordinal);

    /// <summary>A production case's node and line reasons, a characteristic case's results, or <c>rejected</c>.</summary>
    private static JsonNode Evaluate(GrammarRule rule, JsonNode golden)
    {
        var card = Compile(rule, golden);
        if (!rule.IsProduction)
        {
            return card.Rules.FirstOrDefault(application => application.Rule == rule.Id) is { } application
                ? new JsonObject
                {
                    ["application"] = Canonical(application),
                    ["claimed"] = new JsonArray([.. card.Faces.SelectMany(static face => face.Nodes).Where(node => node.Rule == rule.Id).Select(static node => Canonical(node))]),
                    ["outcome"] = OracleCompiler.NameOf(card.Outcome),
                    ["reasons"] = new JsonArray([.. card.Reasons.Select(static reason => Canonical(reason))]),
                    ["capability"] = card.Capability is { } capability ? Canonical(capability) : null,
                }
                : JsonValue.Create(Rejected);
        }

        if (card.Faces is not [{ Nodes: [var node] }])
        {
            return JsonValue.Create(Rejected);
        }

        return new JsonObject
        {
            ["node"] = Canonical(node),
            // Card-level reasons (blockers, keyword facts) belong to the characteristic goldens.
            ["reasons"] = new JsonArray([.. card.Reasons.Where(static reason => reason.Span is not null).Select(static reason => Canonical(reason))]),
        };
    }

    private static CompiledCard Compile(GrammarRule rule, JsonNode golden)
    {
        var source = (string)golden["source"]!;
        var facts = new CatalogCardFacts
        {
            OracleCardId = source == SyntheticSource ? SyntheticOracleId : source,
            Name = (string)golden["name"]!,
            Layout = "normal",
            PayloadTypeLine = (string)golden["typeLine"]!,
            OracleText = (string)golden["text"]!,
        };
        return rule.IsProduction
            ? OracleCompiler.Compile(facts with { Keywords = golden["keywords"] is null ? [] : Keywords(golden) }, OracleGrammar.Starter with { Productions = [rule] })
            : OracleCompiler.Compile(facts with
            {
                PayloadManaCost = (string?)golden["manaCost"],
                Power = (string?)golden["power"],
                Toughness = (string?)golden["toughness"],
                Keywords = Keywords(golden),
            });
    }

    private static ImmutableArray<string> Keywords(JsonNode golden) => [.. golden["keywords"]!.AsArray().Select(static keyword => (string)keyword!)];

    private static JsonNode Canonical(ICanonicalRecord record) => JsonNode.Parse(CanonicalWriter.BytesOf(record))!;
}
