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
/// One goldens file per production: each case's line compiled under that production alone, and
/// either its node and reasons or <c>rejected</c>. To accept an intended change, run this class with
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

    public static TheoryData<string> Productions => [.. OracleGrammar.Starter.Productions.Select(static rule => rule.Id)];

    [Theory]
    [MemberData(nameof(Productions))]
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
    [MemberData(nameof(Productions))]
    public void EachGoldensFileHasThreeAcceptedSeedCasesAndANearMiss(string ruleId)
    {
        var cases = JsonNode.Parse(File.ReadAllText(Path.Combine(GoldensDirectory, ruleId + ".json")))!["cases"]!.AsArray();

        Assert.True(cases.Count(static golden => (string?)golden!["source"] != SyntheticSource && golden["expected"] is JsonObject) >= 3, ruleId);
        Assert.Contains(cases, static golden => golden!["expected"] is JsonValue value && (string?)value == Rejected);
    }

    [Fact]
    public void AcceptedGoldensRoundTripWithoutAReason()
    {
        foreach (var rule in OracleGrammar.Starter.Productions)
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
        foreach (var rule in OracleGrammar.Starter.Productions)
        {
            var cases = JsonNode.Parse(File.ReadAllText(Path.Combine(GoldensDirectory, rule.Id + ".json")))!["cases"]!.AsArray();
            foreach (var golden in cases.Where(static golden => (string?)golden!["source"] != SyntheticSource))
            {
                var card = seed[(string)golden!["source"]!];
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

    /// <summary>The case's line compiled under its production alone: its node and reasons, or <c>rejected</c>.</summary>
    private static JsonNode Evaluate(GrammarRule rule, JsonNode golden)
    {
        var card = Compile(rule, golden);
        if (card.Faces is not [{ Nodes: [var node] }])
        {
            return JsonValue.Create(Rejected);
        }

        return new JsonObject
        {
            ["node"] = Canonical(node),
            ["reasons"] = new JsonArray([.. card.Reasons.Select(static reason => Canonical(reason))]),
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
        return OracleCompiler.Compile(facts, OracleGrammar.Starter with { Productions = [rule] });
    }

    private static JsonNode Canonical(ICanonicalRecord record) => JsonNode.Parse(CanonicalWriter.BytesOf(record))!;
}
