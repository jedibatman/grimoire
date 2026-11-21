using Grimoire.Server.Features.Catalog.Internal.Signals;

namespace Grimoire.Server.IntegrationTests.Catalog.Signals;

/// <summary>The signal text bounds: grapheme truncation with "…", and the key and code lists.</summary>
public sealed class CatalogSignalTextTests
{
    [Fact]
    public void TextWithinTheBoundIsKept()
    {
        var reason = new string('a', 280);
        Assert.Same(reason, CatalogSignalText.BoundReason(reason));
        Assert.Null(CatalogSignalText.BoundError(null));
    }

    [Fact]
    public void TruncationCountsGraphemesAndAppendsAnEllipsis()
    {
        // A family emoji is one grapheme of several code units, so 281 of them truncate to 279 plus "…".
        const string family = "\U0001F468‍\U0001F469‍\U0001F467";
        var reason = string.Concat(Enumerable.Repeat(family, 281));

        var bounded = CatalogSignalText.BoundReason(reason)!;

        Assert.Equal(string.Concat(Enumerable.Repeat(family, 279)) + "…", bounded);
        Assert.Equal(280, new System.Globalization.StringInfo(bounded).LengthInTextElements);
        Assert.Equal(500, CatalogSignalText.BoundError(new string('e', 501))!.Length);
    }

    [Fact]
    public void SignalKeysAreTrimmedDeduplicatedSortedAndCapped()
    {
        Assert.Equal(
            ["a", "b", "c", "d", "e", "f", "g", "h"],
            CatalogSignalText.NormalizeSignalKeys([" i ", "h", "g", null, "f", "e", "", "d", "c", "b", "a", "a "]));
        Assert.Empty(CatalogSignalText.NormalizeSignalKeys(null));
    }

    [Fact]
    public void SetCodesAreUppercasedDeduplicatedSortedAndCapped()
    {
        Assert.Equal(["ABC", "Z1"], CatalogSignalText.NormalizeSetCodes(["z1", " abc ", "ABC", " "]));
        Assert.Equal(64, CatalogSignalText.NormalizeSetCodes([.. Enumerable.Range(0, 100).Select(static n => $"c{n:D3}")]).Length);
    }

    [Fact]
    public void BoundsMatchTheBaseline()
    {
        Assert.Equal(
            (280, 500, 8, 64),
            (CatalogSignalText.MaxReasonLength, CatalogSignalText.MaxErrorLength, CatalogSignalText.MaxSignalKeys, CatalogSignalText.MaxSetCodes));
    }
}
