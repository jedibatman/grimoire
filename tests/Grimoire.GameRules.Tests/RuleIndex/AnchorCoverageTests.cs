using System.Text.Json;
using Grimoire.GameRules.Tests.Architecture;

namespace Grimoire.GameRules.Tests.RuleIndex;

/// <summary>One taxonomy capability: its id, its rule anchors, and whether the library has it.</summary>
internal sealed record TaxonomyCapability(string Id, IReadOnlyList<string> Rules, bool Present);

/// <summary>
/// Every rule anchor of a capability the committed taxonomy marks present is covered by a test
/// that declares the anchor or a rule beneath it. Uncovered anchors of absent capabilities are
/// reported, not failed.
/// </summary>
public sealed class AnchorCoverageTests(ITestOutputHelper output)
{
    /// <summary>The taxonomy the coverage tracking tool maintains, relative to the repository root.</summary>
    public const string TaxonomyPath = "scripts/rules-coverage/data/capability-taxonomy.json";

    [Fact]
    public void EveryPresentCapabilityAnchorHasATest()
    {
        var capabilities = ReadTaxonomy(File.ReadAllText(Path.Combine(RepositoryPaths.Root, TaxonomyPath)));
        var declared = RuleIndexTests.DeclaredNumbers(RuleIndexTests.TestMethods(typeof(AnchorCoverageTests).Assembly));
        var (gated, absent) = Uncovered(capabilities, declared);

        foreach (var line in absent)
        {
            output.WriteLine(line);
        }

        output.WriteLine($"uncovered absent anchors {absent.Count}");
        Assert.True(gated.Count == 0, "present capability anchors with no test: " + string.Join(", ", gated));
    }

    [Fact]
    public void APresentAnchorWithNoTestFailsAndAnAbsentOneIsReported()
    {
        TaxonomyCapability[] capabilities =
        [
            new("cap.present", ["704", "702.9"], Present: true),
            new("cap.absent", ["903.9a", "702.20"], Present: false),
            new("cap.shared", ["702.9"], Present: false),
        ];

        var (gated, absent) = Uncovered(capabilities, new HashSet<string>(["704.5g", "702.20", "malformed"], StringComparer.Ordinal));

        Assert.Equal(["702.9 (cap.present)"], gated);
        Assert.Equal(["uncovered 702.9 cap.shared absent", "uncovered 903.9a cap.absent absent"], absent);
    }

    [Theory]
    [InlineData("""{"capabilities":[{"rules":["704"],"present":true}]}""")]
    [InlineData("""{"capabilities":[{"id":"cap.x","present":true}]}""")]
    [InlineData("""{"capabilities":[{"id":"cap.x","rules":["704"]}]}""")]
    [InlineData("""{"capabilities":[{"id":"cap.x","rules":["70"],"present":true}]}""")]
    [InlineData("""{"capabilities":[{"id":"cap.x","rules":[704],"present":true}]}""")]
    [InlineData("""{"capabilities":[{"id":"cap.x","rules":["704"],"present":"yes"}]}""")]
    [InlineData("""{"capabilities":{}}""")]
    [InlineData("""{}""")]
    public void ATaxonomyEntryMissingAFieldOrWithAMalformedAnchorIsRefused(string json) =>
        Assert.Throws<InvalidDataException>(() => ReadTaxonomy(json));

    [Fact]
    public void ATaxonomyEntryIsReadWithItsIdAnchorsAndPresentFlag()
    {
        var capability = Assert.Single(ReadTaxonomy("""{"capabilities":[{"id":"cap.x","rules":["704","903.9a"],"present":true,"effort":2}]}"""));

        Assert.Equal("cap.x", capability.Id);
        Assert.Equal(["704", "903.9a"], capability.Rules);
        Assert.True(capability.Present);
    }

    /// <summary>Reads the capabilities, refusing any entry that lacks a field or has a malformed anchor.</summary>
    internal static IReadOnlyList<TaxonomyCapability> ReadTaxonomy(string json)
    {
        using var document = JsonDocument.Parse(json);
        if (!document.RootElement.TryGetProperty("capabilities", out var list) || list.ValueKind != JsonValueKind.Array)
        {
            throw new InvalidDataException("The taxonomy has no capabilities array.");
        }

        return [.. list.EnumerateArray().Select(static (entry, index) =>
        {
            if (entry.ValueKind != JsonValueKind.Object ||
                !entry.TryGetProperty("id", out var id) || id.ValueKind != JsonValueKind.String ||
                !entry.TryGetProperty("rules", out var rules) || rules.ValueKind != JsonValueKind.Array ||
                !entry.TryGetProperty("present", out var present) || present.ValueKind is not (JsonValueKind.True or JsonValueKind.False))
            {
                throw new InvalidDataException($"Taxonomy capability {index} lacks a string id, a rules array, or a boolean present flag.");
            }

            var anchors = rules.EnumerateArray()
                .Select(rule => rule.ValueKind == JsonValueKind.String && RuleNumbers.IsValid(rule.GetString())
                    ? rule.GetString()!
                    : throw new InvalidDataException($"Taxonomy capability {id.GetString()} has an anchor that is not a rule number."))
                .ToList();
            return new TaxonomyCapability(id.GetString()!, anchors, present.GetBoolean());
        })];
    }

    /// <summary>
    /// The uncovered anchors: as <c>anchor (capability id)</c> for present capabilities, and as
    /// <c>uncovered anchor capability-id absent</c> lines for absent ones, each ordinal by anchor then id.
    /// Malformed declared numbers cover nothing; the index test fails them.
    /// </summary>
    internal static (IReadOnlyList<string> Gated, IReadOnlyList<string> Absent) Uncovered(
        IEnumerable<TaxonomyCapability> capabilities,
        IReadOnlySet<string> declared)
    {
        var covered = declared.Where(RuleNumbers.IsValid)
            .SelectMany(RuleNumbers.SelfAndAncestors)
            .ToHashSet(StringComparer.Ordinal);
        var uncovered = capabilities
            .SelectMany(static capability => capability.Rules.Distinct(StringComparer.Ordinal).Select(anchor => (Anchor: anchor, capability.Id, capability.Present)))
            .Where(pair => !covered.Contains(pair.Anchor))
            .OrderBy(static pair => pair.Anchor, StringComparer.Ordinal)
            .ThenBy(static pair => pair.Id, StringComparer.Ordinal)
            .ToList();
        return (
            [.. uncovered.Where(static pair => pair.Present).Select(static pair => $"{pair.Anchor} ({pair.Id})")],
            [.. uncovered.Where(static pair => !pair.Present).Select(static pair => $"uncovered {pair.Anchor} {pair.Id} absent")]);
    }
}
