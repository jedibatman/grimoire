using System.Globalization;
using System.Text;
using Grimoire.Server.Features.Catalog.Internal.Ingestion;

namespace Grimoire.Server.IntegrationTests.Catalog.Ingestion;

/// <summary>
/// The stored payload form (task 4.2): Phoenix decodes each card with Jason, and Postgrex
/// re-encodes floats with <c>:erlang.float_to_binary(f, [:short])</c>, whose text sets the
/// <c>numeric</c> scale <c>jsonb</c> keeps. The expected strings were produced by Erlang.
/// </summary>
public sealed class CatalogPayloadJsonTests
{
    [Theory]
    [InlineData("3.0", "3.0")]
    [InlineData("0.5", "0.5")]
    [InlineData("100.0", "100.0")]
    [InlineData("1000.0", "1.0e3")]
    [InlineData("1000000.0", "1.0e6")]
    [InlineData("123456.0", "123456.0")]
    [InlineData("1500.0", "1.5e3")]
    [InlineData("0.0001", "0.0001")]
    [InlineData("0.001", "0.001")]
    [InlineData("1e-05", "1.0e-5")]
    [InlineData("1.5e-7", "1.5e-7")]
    [InlineData("12345678901234567890.0", "1.2345678901234567e19")]
    [InlineData("1e15", "1.0e15")]
    [InlineData("1e16", "1.0e16")]
    [InlineData("0.1", "0.1")]
    [InlineData("2.25", "2.25")]
    [InlineData("1234.5", "1234.5")]
    [InlineData("-1000.0", "-1.0e3")]
    [InlineData("-0.5", "-0.5")]
    [InlineData("9999.0", "9999.0")]
    [InlineData("99999.0", "99999.0")]
    [InlineData("999999.0", "999999.0")]
    [InlineData("10000.0", "1.0e4")]
    [InlineData("0.00012", "1.2e-4")]
    [InlineData("0.000123", "1.23e-4")]
    [InlineData("1.7976931348623157e308", "1.7976931348623157e308")]
    [InlineData("5e-324", "5.0e-324")]
    [InlineData("2.2250738585072014e-308", "2.2250738585072014e-308")]
    [InlineData("0.3", "0.3")]
    [InlineData("33.33", "33.33")]
    [InlineData("1e22", "1.0e22")]
    [InlineData("1e21", "1.0e21")]
    [InlineData("123456789012.0", "123456789012.0")]
    [InlineData("0.30000000000000004", "0.30000000000000004")]
    [InlineData("1E2", "100.0")]
    [InlineData("4.0e1", "40.0")]
    [InlineData("7.25E+3", "7250.0")]
    [InlineData("-0.0", "-0.0")]
    [InlineData("9007199254740991.0", "9007199254740991.0")]
    [InlineData("9007199254740992.0", "9.007199254740992e15")]
    [InlineData("-9007199254740992.0", "-9.007199254740992e15")]
    [InlineData("18014398509481984.0", "1.8014398509481984e16")]
    [InlineData("4503599627370496.0", "4503599627370496.0")]
    public void FloatsTakeErlangsShortForm(string json, string erlang)
    {
        Assert.Equal(erlang, ShortestFloatText.Format(double.Parse(json, NumberStyles.Float, CultureInfo.InvariantCulture)));
    }

    [Fact]
    public void APayloadWithoutAFloatToRewriteIsStagedByteForByte()
    {
        var payload = Encoding.UTF8.GetBytes("{\"b\": 1, \"a\": [3.0, 0.5, \"1000.0\"], \"c\": {\"d\": null, \"e\": true}}");

        var canonical = CatalogPayloadJson.Canonicalize(payload);

        Assert.True(canonical.Span.SequenceEqual(payload));
    }

    [Fact]
    public void OnlyFloatsWhoseTextDiffersAreRewrittenAndEveryOtherTokenSurvives()
    {
        var payload = Encoding.UTF8.GetBytes(
            "{\"edhrec\": 1000000.0, \"cmc\": 3.0, \"n\": 12, \"big\": 123456789012345678901234567890, \"s\": \"caf\\u00e9 \\\"q\\\" \\n 1000.0\", \"x\": [1E2, false, null, {\"y\": 1e-05}]}");

        var canonical = Encoding.UTF8.GetString(CatalogPayloadJson.Canonicalize(payload).Span);

        Assert.Equal(
            "{\"edhrec\":1.0e6,\"cmc\":3.0,\"n\":12,\"big\":123456789012345678901234567890,\"s\":\"café \\\"q\\\" \\n 1000.0\",\"x\":[100.0,false,null,{\"y\":1.0e-5}]}",
            canonical);
    }
}
