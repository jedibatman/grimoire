using System.Collections.Immutable;
using Grimoire.GameRules.Glossary;
using Grimoire.GameRules.Provenance;
using Grimoire.GameRules.Snapshots;
using Grimoire.GameRules.Tests.Architecture;

namespace Grimoire.GameRules.Tests.Glossary;

/// <summary>Glossary editions from parsed rules text: synthetic strings, the fixtures under <c>tests/Fixtures/glossary/</c>, or a local edition.</summary>
internal static class GlossaryEditions
{
    public static GlossaryEdition From(ImmutableArray<RulesetRuleEntry> entries, string rulesVersion = "synthetic", string sha256 = "0000") =>
        new(
            new RulesetManifest { RulesVersion = rulesVersion, SourceSha256 = sha256, ParserVersion = RulesetStructureParser.Version },
            [.. entries.Select(static entry => new GlossaryEditionRule(entry.Number, entry.OrderIndex, entry.Body, entry.Examples))]);

    public static GlossaryEdition Parse(string text)
    {
        Assert.True(RulesetStructureParser.TryParse(text, out var entries));
        return From(entries);
    }

    public static GlossaryEdition Fixture(string name) =>
        Parse(File.ReadAllText(Path.Combine(RepositoryPaths.Root, "tests", "Fixtures", "glossary", name)));
}
