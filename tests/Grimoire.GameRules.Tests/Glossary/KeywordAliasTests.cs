using System.Collections.Immutable;
using Grimoire.GameRules.Glossary;

namespace Grimoire.GameRules.Tests.Glossary;

/// <summary>
/// The default-run checks of the committed keyword alias table, under keyword equality: unique
/// keys, no key equal to its own target, no target that is also a key, and every key a keyword
/// of the committed seed. The checks are a function, so synthetic tables prove each one fires.
/// </summary>
public sealed class KeywordAliasTests
{
    [Fact]
    public void TheCommittedTableBreaksNoRule()
    {
        var problems = Problems(KeywordAliases.Entries, SeedKeywords.Committed.Lowered);

        Assert.NotEmpty(KeywordAliases.Entries);
        Assert.True(problems.IsEmpty, string.Join(Environment.NewLine, problems));
    }

    [Fact]
    public void TheTableIsKeyedByEachLoweredForm()
    {
        Assert.Equal(KeywordAliases.Entries.Length, KeywordAliases.All.Count);
        Assert.All(KeywordAliases.All, static pair => Assert.Equal(pair.Value.Form.ToLowerInvariant(), pair.Key));
        Assert.Equal("Landwalk", KeywordAliases.All["swampwalk"].Mechanic);
    }

    [Fact]
    public void AnAliasThatPointsAtAnotherAliasNamesBothKeys()
    {
        var problems = Problems([new("Stridecycling", "Stridewalk"), new("Stridewalk", "Stride")], Seed("stridecycling", "stridewalk"));

        Assert.Equal(["alias key stridecycling targets stridewalk, which is itself an alias key"], problems);
    }

    [Fact]
    public void AKeyThatNoSeedCardListsIsNamed()
    {
        var problems = Problems([new("Stridewalk", "Stride")], Seed("stridecycling"));

        Assert.Equal(["alias key stridewalk is no keyword of the committed seed"], problems);
    }

    [Fact]
    public void KeysThatDifferOnlyByCaseAreDuplicates()
    {
        var problems = Problems([new("Stridewalk", "Stride"), new("STRIDEWALK", "Stride")], Seed("stridewalk"));

        Assert.Equal(["alias key stridewalk appears more than once"], problems);
    }

    [Fact]
    public void AKeyEqualToItsTargetUnderKeywordEqualityIsNamed()
    {
        var problems = Problems([new("Stride", "STRIDE")], Seed("stride"));

        Assert.Equal(["alias key stride equals its target"], problems);
    }

    [Fact]
    public void ASeedKeywordMatchesInAnyCase()
    {
        Assert.Empty(Problems([new("STRIDEWALK", "Stride")], Seed("stridewalk")));
    }

    /// <summary>Every broken rule of a table, by lowered key, in entry order.</summary>
    internal static ImmutableArray<string> Problems(IEnumerable<KeywordAlias> entries, ImmutableSortedSet<string> loweredSeed)
    {
        var list = entries.ToImmutableArray();
        var keys = list.Select(static entry => entry.Form.ToLowerInvariant()).ToImmutableSortedSet(StringComparer.Ordinal);
        var problems = ImmutableArray.CreateBuilder<string>();
        var seen = new SortedSet<string>(StringComparer.Ordinal);
        foreach (var entry in list)
        {
            var key = entry.Form.ToLowerInvariant();
            var target = entry.Mechanic.ToLowerInvariant();
            if (!seen.Add(key))
            {
                problems.Add($"alias key {key} appears more than once");
                continue;
            }

            if (key == target)
            {
                problems.Add($"alias key {key} equals its target");
            }
            else if (keys.Contains(target))
            {
                problems.Add($"alias key {key} targets {target}, which is itself an alias key");
            }

            if (!loweredSeed.Contains(key))
            {
                problems.Add($"alias key {key} is no keyword of the committed seed");
            }
        }

        return problems.ToImmutable();
    }

    private static ImmutableSortedSet<string> Seed(params string[] lowered) => lowered.ToImmutableSortedSet(StringComparer.Ordinal);
}
