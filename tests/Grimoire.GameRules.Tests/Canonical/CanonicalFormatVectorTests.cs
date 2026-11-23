using System.Text;
using Grimoire.GameRules.Canonical;

namespace Grimoire.GameRules.Tests.Canonical;

/// <summary>
/// Pinned bytes and hashes of the <c>canonical-json-sha256-v1</c> form. The hashes were computed
/// independently of this library from the expected bytes.
/// </summary>
public sealed class CanonicalFormatVectorTests
{
    private const string VectorTag = "vector";

    [Fact]
    public void EscapesOnlyQuoteBackslashAndControlCharacters()
    {
        RulesValue value = "a\"b\\c\n\t\u0001\u001f\u007f/";

        AssertText("\"a\\\"b\\\\c\\u000a\\u0009\\u0001\\u001f\u007f/\"", value);
        Assert.Equal("923daf11a0ac306dc872f54e8892e95ec65b4f48b51143ec562d4f3d4946fb29", CanonicalHash.Compute(VectorTag, value));
    }

    [Fact]
    public void WritesNonAsciiTextAsRawUtf8()
    {
        RulesValue value = "Æther ☃ 🂡";

        Assert.Equal(Encoding.UTF8.GetBytes("\"Æther ☃ 🂡\""), CanonicalWriter.Write(value));
        Assert.Equal("3ca1fce9c81ae8d821669f44463598bfd9aa9cfa52e9f1ddb2b9456e397b42dd", CanonicalHash.Compute(VectorTag, value));
    }

    [Fact]
    public void RefusesTextThatIsNotValidUtf16() =>
        Assert.Throws<ArgumentException>(() => CanonicalWriter.Write("lone \ud800 surrogate"));

    [Fact]
    public void WritesIntegersAsSignedDecimalIncludingBoundaries() =>
        AssertText(
            "[-9223372036854775808,-1,0,9223372036854775807]",
            RulesValue.List(long.MinValue, -1L, 0L, long.MaxValue));

    [Fact]
    public void WritesNullBooleansAndNestedLists()
    {
        AssertText("null", RulesValue.Null);
        AssertText("[true,false,null]", RulesValue.List(true, false, RulesValue.Null));
        AssertText("[[],[[1]],\"x\"]", RulesValue.List(RulesValue.List(), RulesValue.List(RulesValue.List(1L)), "x"));
    }

    [Fact]
    public void OrdersKeyedEntriesByOrdinalNotCulture()
    {
        var value = RulesValue.Map(("b", 4L), ("é", 5L), ("a", 3L), ("Z", 2L), ("B", 1L));

        AssertText("{\"B\":1,\"Z\":2,\"a\":3,\"b\":4,\"é\":5}", value);
    }

    [Fact]
    public void WritesAMapOfListsOfMaps()
    {
        var value = RulesValue.Map(
            ("version", 2L),
            ("decks", RulesValue.List(
                RulesValue.Map(
                    ("name", "Blue"),
                    ("cards", RulesValue.List(
                        RulesValue.Map(("quantity", 30L), ("id", "island")),
                        RulesValue.Map(("id", "sol-ring"), ("quantity", 1L))))),
                RulesValue.Map(("name", "Empty"), ("cards", RulesValue.List())))));

        AssertText(
            "{\"decks\":[{\"cards\":[{\"id\":\"island\",\"quantity\":30},{\"id\":\"sol-ring\",\"quantity\":1}],\"name\":\"Blue\"}," +
            "{\"cards\":[],\"name\":\"Empty\"}],\"version\":2}",
            value);
        Assert.Equal("56e221e30ddb1e1358b1e007c63ce02b0ef2c17b8a25cd105c19bc38605e2451", CanonicalHash.Compute(VectorTag, value));
    }

    [Fact]
    public void RefusesADuplicateKeyInANestedMap()
    {
        Assert.Throws<ArgumentException>(() => RulesValue.Map(
            ("decks", RulesValue.List(RulesValue.Map(("id", "a"), ("id", "b"))))));
        Assert.False(RulesValue.TryCreateMap([("id", "a"), ("id", "b")], out var map));
        Assert.Null(map);
    }

    [Fact]
    public void WritesInstantsAsUtcWithSevenFractionalDigits()
    {
        var instant = new DateTimeOffset(2026, 4, 17, 9, 30, 15, TimeSpan.FromHours(-5)).AddTicks(1_234_567);

        Assert.Equal("\"2026-04-17T14:30:15.1234567Z\"", Written(writer => writer.WriteInstant(instant)));
    }

    [Fact]
    public void WritesDatesAsYearMonthDay() =>
        Assert.Equal("\"2026-04-07\"", Written(writer => writer.WriteDate(new DateOnly(2026, 4, 7))));

    [Fact]
    public void RefusesReservedAndEmptyDomainTags()
    {
        Assert.Equal(["bundle", "event", "rank", "shuffle", "state"], CanonicalHash.ReservedTags);
        foreach (var tag in CanonicalHash.ReservedTags.Append(string.Empty))
        {
            Assert.Throws<ArgumentException>(() => CanonicalHash.Compute(tag, "value"));
        }
    }

    private static void AssertText(string expected, RulesValue value) =>
        Assert.Equal(expected, Encoding.UTF8.GetString(CanonicalWriter.Write(value)));

    private static string Written(Action<CanonicalWriter> write)
    {
        var writer = new CanonicalWriter();
        write(writer);
        return Encoding.UTF8.GetString(writer.WrittenSpan);
    }
}
