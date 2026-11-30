using System.Collections.Immutable;
using Grimoire.GameRules.Compilation;
using static Grimoire.GameRules.Compilation.OracleTokenClass;

namespace Grimoire.GameRules.Tests.Compilation;

public sealed class OracleNormalizerTests
{
    [Fact]
    public void EachTokenClassIsRecognized()
    {
        Assert.Equal(
            [[(Word, "Flying"), (Punctuation, ","), (Word, "vigilance")]],
            Lines("Flying, vigilance"));
        Assert.Equal(
            [[(Symbol, "{T}"), (Punctuation, ":"), (Word, "Add"), (Symbol, "{C}"), (Punctuation, ".")]],
            Lines("{T}: Add {C}."));
        Assert.Equal(
            [[(Word, "Enchanted"), (Word, "creature"), (Word, "gets"), (PtChange, "+1/+1"), (Punctuation, ".")]],
            Lines("Enchanted creature gets +1/+1."));
        Assert.Equal(
            [[(Word, "Draw"), (Number, "2"), (Word, "cards"), (Punctuation, ".")], [(Word, "Reach")]],
            Lines("Draw 2 cards.\nReach"));
        Assert.Equal(
            [[(Symbol, "{2}"), (Symbol, "{G}"), (Punctuation, ","), (Symbol, "{W/P}"), (Punctuation, "!"), (Punctuation, "?"), (Punctuation, "|"), (Punctuation, "—"), (Punctuation, "•")]],
            Lines("{2}{G}, {W/P}!?| — •"));
    }

    [Fact]
    public void PowerAndToughnessChangesKeepTheirSignsAndAcceptUnsignedPairsAndX()
    {
        Assert.Equal(
            [[(Word, "gets"), (PtChange, "-6/-0"), (Word, "and"), (PtChange, "+2/+0"), (Word, "or"), (PtChange, "2/2"), (Word, "or"), (PtChange, "X/X"), (Punctuation, "."), (Number, "1"), (Punctuation, "/"), (Word, "and")]],
            Lines("gets -6/-0 and +2/+0 or 2/2 or X/X. 1/and"));
    }

    [Fact]
    public void LoyaltyCostsAndAndOrTokenize()
    {
        Assert.Equal(
            [
                [(Punctuation, "["), (Punctuation, "−"), (Number, "2"), (Punctuation, "]"), (Punctuation, ":"), (Word, "Draw")],
                [(Punctuation, "+"), (Number, "1"), (Punctuation, ":"), (Word, "and"), (Punctuation, "/"), (Word, "or")],
            ],
            Lines("[−2]: Draw\n+1: and/or"));
    }

    [Fact]
    public void WordsAdmitAnyLetterAndInternalApostrophesAndHyphens()
    {
        Assert.Equal(
            [[(Word, "Dáin"), (Word, "Óin"), (Word, "opponent's"), (Word, "non-Human"), (Word, "creatures"), (Punctuation, "'")]],
            Lines("Dáin Óin opponent's non-Human creatures'"));
    }

    [Fact]
    public void ACharacterOutsideTheOtherClassesIsAnOtherToken()
    {
        Assert.Equal([[(Word, "Gets"), (Other, "²"), (Other, "½"), (Other, " "), (Word, "x")]], Lines("Gets ²½ x"));
    }

    [Fact]
    public void ASurrogatePairIsOneOtherToken()
    {
        Assert.Equal([[(Word, "Gets"), (Other, "\U0001F600"), (Word, "x")]], Lines("Gets \U0001F600 x"));
    }

    [Fact]
    public void APowerAndToughnessChangeNextToAnotherSlashIsNotOne()
    {
        Assert.Equal([[(Number, "1"), (Punctuation, "/"), (Number, "2"), (Punctuation, "/"), (Number, "3")]], Lines("1/2/3"));
    }

    [Fact]
    public void ASelfNameJoinedToAWordByAHyphenOrApostropheIsNotASelfReference()
    {
        Assert.Equal(
            [[(Word, "Foo-bar"), (Word, "Foo'll"), (Self, "Foo"), (Possessive, "'s"), (Self, "Foo"), (Punctuation, "-")]],
            Lines("Foo-bar Foo'll Foo's Foo-", ["Foo"]));
    }

    [Fact]
    public void SelfReferencesKeepTheirPrintedFormAndTakeTheLongestWholeWordName()
    {
        var angel = OracleNormalizer.SelfNames("Serra Angel", null, legendary: false);
        Assert.Equal([[(Self, "Serra Angel"), (Word, "attacks"), (Punctuation, ","), (Word, "serra"), (Word, "angel"), (Word, "Angels")]], Lines("Serra Angel attacks, serra angel Angels", angel));

        var niv = OracleNormalizer.SelfNames("Niv-Mizzet, Parun", null, legendary: true);
        Assert.Equal(["Niv-Mizzet, Parun", "Niv-Mizzet"], niv);
        Assert.Equal(
            [[(Self, "Niv-Mizzet, Parun"), (Word, "enters"), (Punctuation, "."), (Self, "Niv-Mizzet"), (Word, "deals")]],
            Lines("Niv-Mizzet, Parun enters. Niv-Mizzet deals", niv));
        Assert.Equal([[(Word, "Niv-Mizzet"), (Word, "deals")]], Lines("Niv-Mizzet deals", OracleNormalizer.SelfNames("Niv-Mizzet, Parun", null, legendary: false)));

        var fire = OracleNormalizer.SelfNames("Fire // Ice", "Fire", legendary: false);
        Assert.Equal(["Fire", "Fire // Ice"], fire);
        Assert.Equal([[(Self, "Fire"), (Word, "deals"), (Word, "Firebrand")]], Lines("Fire deals Firebrand", fire));

        Assert.Equal([[(Word, "When"), (Word, "this"), (Word, "creature"), (Word, "enters")]], Lines("When this creature enters", angel));
    }

    [Fact]
    public void APossessiveAfterASelfReferenceIsItsOwnToken()
    {
        Assert.Equal(
            [[(Self, "Jace"), (Possessive, "'s"), (Word, "power"), (Self, "Atraxas"), (Possessive, "'"), (Word, "toughness"), (Self, "Jace"), (Possessive, "’s")]],
            Lines("Jace's power Atraxas' toughness Jace’s", ["Jace", "Atraxas"]));
    }

    [Theory]
    [InlineData("Flying (and (nested) reminder)")]
    [InlineData("Flying (unbalanced")]
    [InlineData("Flying) unbalanced")]
    [InlineData("{T}: Add {{G}}.")]
    [InlineData("{T: Add")]
    [InlineData("Add G}.")]
    [InlineData("Flying\u0007")]
    [InlineData("Flying\u0000")]
    [InlineData("{T\n}: Add {G}.")]
    [InlineData("Flying ({)}")]
    public void ControlCharactersAndUnbalancedOrNestedBracketsAreMalformed(string text)
    {
        var face = OracleNormalizer.Normalize(text, []);

        Assert.Equal(CompilationReasons.MalformedText, face.Failure);
        Assert.Empty(face.Lines);
    }

    [Fact]
    public void ALoneSurrogateIsMalformed()
    {
        // Lone surrogates cannot pass through InlineData, which serializes its arguments as UTF-8.
        Assert.Equal(CompilationReasons.MalformedText, OracleNormalizer.Normalize("Flying \uD800", []).Failure);
        Assert.Equal(CompilationReasons.MalformedText, OracleNormalizer.Normalize("Flying \uDC00 x", []).Failure);
        Assert.Null(OracleNormalizer.Normalize("Flying \uD83D\uDE00", []).Failure);
    }

    [Fact]
    public void ReminderTextIsRemovedWithTheSpaceBeforeIt()
    {
        Assert.Empty(OracleNormalizer.Normalize("({T}: Add {G}.)", []).Lines);
        Assert.Null(OracleNormalizer.Normalize(null, []).Failure);
        Assert.Empty(OracleNormalizer.Normalize(null, []).Lines);
        Assert.Equal(
            [[(Word, "Flying")], [(Word, "Enchant"), (Word, "creature")]],
            Lines("Flying (This creature can't be blocked except by creatures with flying or reach.)\r\n\r\nEnchant creature (Target a creature as you cast this.)"));
    }

    [Fact]
    public void SpacesAndTabsCollapseAndLinesAreTrimmed()
    {
        Assert.Equal([[(Word, "Flying"), (Word, "vigilance")], [(Word, "Reach")]], Lines("  Flying \t vigilance  \n\t\n   Reach \t"));
    }

    [Fact]
    public void OffsetsPointIntoTheStoredText()
    {
        const string Text = "  Flying (This creature can't be blocked.)  \nVigilance Æther";
        var face = OracleNormalizer.Normalize(Text, []);

        var flying = face.Lines[0].Tokens[0];
        var vigilance = face.Lines[1].Tokens[0];
        var aether = face.Lines[1].Tokens[1];
        Assert.Equal((2, 8), (flying.Start, flying.End));
        Assert.Equal("Vigilance", Text[vigilance.Start..vigilance.End]);
        Assert.Equal("Æther", Text[aether.Start..aether.End]);
        Assert.Equal((2, 8), (face.Lines[0].Start, face.Lines[0].End));
        Assert.Equal(Text.Length, face.Lines[1].End);
        Assert.Equal(
            [OracleTokenClass.Word, OracleTokenClass.LineBreak, OracleTokenClass.Word, OracleTokenClass.Word],
            face.Tokens.Select(static token => token.Class));
    }

    [Fact]
    public void OffsetsAfterReminderTextAndOfSelfReferencesPointIntoTheStoredText()
    {
        var after = OracleNormalizer.Normalize("Flying (x) and haste", []).Lines[0].Tokens[1];
        var jace = OracleNormalizer.Normalize("Jace's power", ["Jace"]).Lines[0].Tokens;

        Assert.Equal(("and", 11, 14), (after.Text, after.Start, after.End));
        Assert.Equal([(Self, 0, 4), (Possessive, 4, 6), (Word, 7, 12)], jace.Select(static token => (token.Class, token.Start, token.End)));
    }

    private static ImmutableArray<ImmutableArray<(OracleTokenClass, string)>> Lines(string text, ImmutableArray<string> names = default)
    {
        var face = OracleNormalizer.Normalize(text, names.IsDefault ? [] : names);
        Assert.Null(face.Failure);
        return [.. face.Lines.Select(static line => line.Tokens.Select(static token => (token.Class, token.Text)).ToImmutableArray())];
    }
}
