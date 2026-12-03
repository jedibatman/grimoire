using Grimoire.GameRules.Glossary;
using Grimoire.Server.Features.Playtesting.Internal.Glossary;

namespace Grimoire.Server.IntegrationTests.Playtesting.Glossary;

/// <summary>
/// The one-entry glossary model cache: a model of the same or a later ruleset replaces the held
/// one, and a model of an earlier ruleset never does.
/// </summary>
public sealed class GlossaryModelCacheTests
{
    private static readonly DateTime Noon = new(2026, 11, 20, 12, 0, 0, DateTimeKind.Utc);

    private static readonly GlossaryRulesetKey Older = new(Noon, Noon, Guid.Parse("c1000000-0000-4000-8000-000000000009"));
    private static readonly GlossaryRulesetKey Newer = new(Noon.AddMinutes(1), Noon, Guid.Parse("c1000000-0000-4000-8000-000000000001"));

    [Fact]
    public void AnOlderRulesetsModelNeverReplacesANewerOne()
    {
        var cache = new GlossaryModelCache();
        var newer = Model();
        cache.Store(Newer, newer);

        cache.Store(Older, Model());

        Assert.Same(newer, cache.Find(Newer.Id));
        Assert.Null(cache.Find(Older.Id));
    }

    [Fact]
    public void ANewerOrTheSameRulesetsModelReplacesTheHeldOne()
    {
        var cache = new GlossaryModelCache();
        cache.Store(Older, Model());
        var newer = Model();

        cache.Store(Newer, newer);
        Assert.Same(newer, cache.Find(Newer.Id));
        Assert.Null(cache.Find(Older.Id));

        var rebuilt = Model();
        cache.Store(Newer, rebuilt);
        Assert.Same(rebuilt, cache.Find(Newer.Id));
    }

    [Fact]
    public void KeysOrderByIngestedThenInsertedThenIdentifier()
    {
        var id = Guid.Parse("c1000000-0000-4000-8000-000000000005");
        Assert.True(new GlossaryRulesetKey(Noon, Noon.AddDays(1), id).CompareTo(new GlossaryRulesetKey(Noon.AddSeconds(1), Noon, id)) < 0);
        Assert.True(new GlossaryRulesetKey(Noon, Noon, id).CompareTo(new GlossaryRulesetKey(Noon, Noon.AddSeconds(1), id)) < 0);
        Assert.True(Older.CompareTo(Older with { Id = Guid.Parse("d1000000-0000-4000-8000-000000000000") }) < 0);
        Assert.Equal(0, Older.CompareTo(Older));
    }

    private static MechanicGlossaryModel Model() => MechanicGlossary.Empty(GlossaryRulesState.NoText, null);
}
