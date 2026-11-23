using Grimoire.GameRules.Canonical;
using Grimoire.GameRules.Engine;

namespace Grimoire.GameRules.Tests.Canonical;

/// <summary>Lists and maps compare by content: ordinal keys, element-wise, and recursively.</summary>
public sealed class RulesValueEqualityTests
{
    private static RulesMap Nested(string leaf) =>
        RulesValue.Map([("b", RulesValue.List(1L, RulesValue.Map([("leaf", leaf)]))), ("a", true)]);

    [Fact]
    public void SeparatelyBuiltValuesWithTheSameContentAreEqual()
    {
        Assert.Equal(Nested("x"), Nested("x"));
        Assert.Equal(Nested("x").GetHashCode(), Nested("x").GetHashCode());
        Assert.Equal(RulesValue.List("a", 2L), RulesValue.List("a", 2L));
        Assert.Equal(RulesValue.EmptyMap, RulesValue.Map(Array.Empty<(string, RulesValue)>()));
    }

    [Fact]
    public void ValuesDifferingAnywhereAreNotEqual()
    {
        Assert.NotEqual(Nested("x"), Nested("X"));
        Assert.NotEqual(RulesValue.List("a", 2L), RulesValue.List(2L, "a"));
        Assert.NotEqual(RulesValue.List("a"), RulesValue.List("a", "a"));
        Assert.NotEqual<RulesValue>(RulesValue.Map([("a", 1L)]), RulesValue.Map([("A", 1L)]));
        Assert.NotEqual<RulesValue>(RulesValue.Map([("a", 1L)]), RulesValue.List(1L));
    }

    [Fact]
    public void EventsAndErrorsCompareByContent()
    {
        var first = new RulesError("code", RulesValue.Map([("k", RulesValue.List("v"))]));
        var second = new RulesError("code", RulesValue.Map([("k", RulesValue.List("v"))]));

        Assert.Equal(first, second);
        Assert.NotEqual(first, second with { ActionIndex = 0 });
        Assert.Equal(
            new GameEvent { Type = "t", Details = RulesValue.Map([("k", 1L)]) },
            new GameEvent { Type = "t", Details = RulesValue.Map([("k", 1L)]) });
    }
}
