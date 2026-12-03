using Grimoire.GameRules.Glossary;

namespace Grimoire.GameRules.Tests.Glossary;

/// <summary>The glossary enums' wire tokens, and the throw on an unmapped value.</summary>
public sealed class GlossaryNamesTests
{
    [Fact]
    public void EveryValueHasItsToken()
    {
        Assert.Equal(["keyword_ability", "keyword_action"], Enum.GetValues<MechanicKind>().Select(GlossaryNames.NameOf));
        Assert.Equal(
            ["implemented", "partial", "no_capability_needed", "not_implemented"],
            Enum.GetValues<MechanicEngineStatus>().Select(GlossaryNames.NameOf));
        Assert.Equal(["lowerable", "recognized", "catalog_only"], Enum.GetValues<MechanicParserRecognition>().Select(GlossaryNames.NameOf));
        Assert.Equal(["name", "keyword", "rule_number", "rule_text"], Enum.GetValues<MechanicMatchKind>().Select(GlossaryNames.NameOf));
        Assert.Equal(["available", "no_text", "no_ruleset", "unavailable"], Enum.GetValues<GlossaryRulesState>().Select(GlossaryNames.NameOf));
    }

    [Fact]
    public void AnUnmappedValueThrows()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => GlossaryNames.NameOf((MechanicKind)99));
        Assert.Throws<ArgumentOutOfRangeException>(() => GlossaryNames.NameOf((MechanicEngineStatus)99));
        Assert.Throws<ArgumentOutOfRangeException>(() => GlossaryNames.NameOf((MechanicParserRecognition)99));
        Assert.Throws<ArgumentOutOfRangeException>(() => GlossaryNames.NameOf((MechanicMatchKind)99));
        Assert.Throws<ArgumentOutOfRangeException>(() => GlossaryNames.NameOf((GlossaryRulesState)99));
    }
}
