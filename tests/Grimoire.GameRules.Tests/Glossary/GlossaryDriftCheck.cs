using System.Collections.Immutable;
using Grimoire.GameRules.Compilation;
using Grimoire.GameRules.Glossary;
using Grimoire.GameRules.Tests.Architecture;
using static Grimoire.GameRules.Tests.RuleIndex.LocalRulesAnchorCheck;

namespace Grimoire.GameRules.Tests.Glossary;

/// <summary>
/// The explicit local glossary drift check. It reads an owner-downloaded Comprehensive Rules text
/// file under the same variables and file rules as the local rules anchor check, so the default run,
/// <c>pnpm validate</c>, and CI never run it. It prints rule numbers, mechanic identifiers, seed
/// keyword names, counts, digests, and the edition date, never rules text.
/// </summary>
public sealed class GlossaryDriftCheck(ITestOutputHelper output)
{
    [Fact(Explicit = true)]
    public void TheLocalEditionAgreesWithTheAliasAndKeywordTables()
    {
        if (string.IsNullOrEmpty(Environment.GetEnvironmentVariable(FileVariable)))
        {
            Assert.Skip($"{FileVariable} is not set; see scripts/rules-coverage/README.md, Local Rules Reference");
        }

        var result = Read(RepositoryPaths.Root, Environment.GetEnvironmentVariable(FileVariable)!, Environment.GetEnvironmentVariable(EditionVariable), EditionVariable);
        Assert.True(result.Failure is null, $"{FileVariable}: {result.Failure}");
        var local = result.Edition!;
        foreach (var line in Summary("current", local))
        {
            output.WriteLine(line);
        }

        var seed = SeedKeywords.Committed;
        var report = GlossaryDrift.Evaluate(
            GlossaryEditions.From(local.Entries, local.EditionDate, local.Sha256),
            KeywordAliases.All,
            OracleGrammar.Starter.Keywords,
            OracleGrammar.Starter.Productions,
            seed);
        foreach (var line in report.Lines(seed))
        {
            output.WriteLine(line);
        }

        Assert.True(report.Failures.IsEmpty, $"{report.Failures.Length} drift failures:{Environment.NewLine}{string.Join(Environment.NewLine, report.Failures)}");
    }
}

/// <summary>One seed keyword that resolves to no mechanic, and the mechanics it may be a form of.</summary>
internal sealed record DriftCandidate(string Keyword, ImmutableArray<Mechanic> Mechanics)
{
    public string Line(string group) =>
        $"{group} {Keyword} -> {string.Join(", ", Mechanics.Select(static mechanic => $"{mechanic.Id} {mechanic.RuleNumber}"))}";
}

/// <summary>What the drift check found: failures, and the two candidate groups that never fail.</summary>
internal sealed record DriftReport(
    ImmutableArray<KeywordRule> KeywordRules,
    MechanicGlossaryModel Model,
    ImmutableArray<string> Failures,
    int ResolvedSeedKeywords,
    ImmutableArray<DriftCandidate> Contains,
    ImmutableArray<DriftCandidate> SharesAnEnding)
{
    public const string ContainsGroup = "contains";
    public const string SharesAnEndingGroup = "shares-an-ending";

    /// <summary>The printed report: numbers, identifiers, and seed keyword names only.</summary>
    public IEnumerable<string> Lines(SeedKeywordSet seed)
    {
        yield return $"keyword rules {KeywordRules.Length} (701: {KeywordRules.Count(static rule => rule.Kind == MechanicKind.KeywordAction)}, 702: {KeywordRules.Count(static rule => rule.Kind == MechanicKind.KeywordAbility)})";
        yield return $"mechanics {Model.Mechanics.Length}";
        yield return $"alias entries {KeywordAliases.All.Count}";
        yield return $"seed oracle cards {seed.OracleCards}";
        yield return $"seed keywords {seed.Keywords.Count} ({seed.Lowered.Count} under keyword equality)";
        yield return $"seed keywords resolved {ResolvedSeedKeywords}";
        yield return $"seed keywords unresolved {seed.Lowered.Count - ResolvedSeedKeywords}";
        yield return $"failures {Failures.Length}";
        foreach (var failure in Failures)
        {
            yield return failure;
        }

        yield return $"{ContainsGroup} group {Contains.Length}";
        foreach (var candidate in Contains)
        {
            yield return candidate.Line(ContainsGroup);
        }

        yield return $"{SharesAnEndingGroup} group {SharesAnEnding.Length}";
        foreach (var candidate in SharesAnEnding)
        {
            yield return candidate.Line(SharesAnEndingGroup);
        }
    }
}

/// <summary>
/// The drift check's logic, over an edition, an alias table, a keyword table, productions, and the
/// seed's keywords. Every comparison uses keyword equality.
/// </summary>
internal static class GlossaryDrift
{
    /// <summary>The shortest shared ending that makes a shares-an-ending candidate.</summary>
    public const int MinimumEnding = 4;

    public static DriftReport Evaluate(
        GlossaryEdition edition,
        ImmutableSortedDictionary<string, KeywordAlias> aliases,
        ImmutableArray<KeywordEntry> keywords,
        ImmutableArray<GrammarRule> productions,
        SeedKeywordSet seed)
    {
        var keywordRules = MechanicGlossary.KeywordRules(MechanicGlossary.SourceOrder(edition.Rules));
        var model = MechanicGlossary.Build(edition, [], aliases, keywords, productions);
        var byName = model.Mechanics.ToImmutableSortedDictionary(static mechanic => mechanic.Name.ToLowerInvariant(), static mechanic => mechanic, StringComparer.Ordinal);

        Mechanic? Resolve(string lowered) =>
            byName.TryGetValue(lowered, out var direct) ? direct
            : aliases.TryGetValue(lowered, out var alias) && byName.TryGetValue(alias.Mechanic.ToLowerInvariant(), out var target) ? target
            : null;

        var failures = new List<string>();
        foreach (var group in keywordRules.GroupBy(static rule => rule.NormalizedName, StringComparer.Ordinal).Where(static group => group.Count() > 1))
        {
            failures.Add($"duplicate name {MechanicGlossary.Identifier(group.Key)}: rules {string.Join(", ", group.Select(static rule => rule.Number))}");
        }

        foreach (var (key, alias) in aliases)
        {
            var target = alias.Mechanic.ToLowerInvariant();
            if (!keywordRules.Any(rule => rule.NormalizedName == target))
            {
                failures.Add($"alias {key} targets no keyword rule");
            }
        }

        foreach (var entry in keywords)
        {
            if (Resolve(entry.Name.ToLowerInvariant()) is null)
            {
                failures.Add($"keyword table entry {entry.Name} resolves to no mechanic");
            }
        }

        var spelling = seed.Keywords
            .GroupBy(static keyword => keyword.ToLowerInvariant(), StringComparer.Ordinal)
            .ToImmutableSortedDictionary(static group => group.Key, static group => group.First(), StringComparer.Ordinal);
        var unresolved = seed.Lowered.Where(lowered => Resolve(lowered) is null).ToImmutableArray();
        var contains = ImmutableArray.CreateBuilder<DriftCandidate>();
        var endings = ImmutableArray.CreateBuilder<DriftCandidate>();
        foreach (var lowered in unresolved)
        {
            var containing = model.Mechanics.Where(mechanic => lowered.Contains(mechanic.Name.ToLowerInvariant(), StringComparison.Ordinal)).ToImmutableArray();
            if (!containing.IsEmpty)
            {
                contains.Add(new DriftCandidate(spelling[lowered], containing));
                continue;
            }

            var ending = model.Mechanics.Where(mechanic => SharesAnEnding(lowered, mechanic.Name.ToLowerInvariant())).ToImmutableArray();
            if (!ending.IsEmpty)
            {
                endings.Add(new DriftCandidate(spelling[lowered], ending));
            }
        }

        return new DriftReport(keywordRules, model, [.. failures], seed.Lowered.Count - unresolved.Length, contains.ToImmutable(), endings.ToImmutable());
    }

    /// <summary>Whether a keyword and a name end with the same run of at least four characters that is shorter than the name.</summary>
    public static bool SharesAnEnding(string keyword, string name)
    {
        var shared = 0;
        while (shared < keyword.Length && shared < name.Length && keyword[^(shared + 1)] == name[^(shared + 1)])
        {
            shared++;
        }

        return shared >= MinimumEnding && shared < name.Length;
    }
}
