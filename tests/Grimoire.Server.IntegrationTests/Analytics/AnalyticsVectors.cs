using System.Globalization;
using System.Text.Json;
using Grimoire.Server.Features.Analytics.Internal.Rules;
using Grimoire.Server.IntegrationTests.Persistence;

namespace Grimoire.Server.IntegrationTests.Analytics;

/// <summary>
/// The golden vectors that <c>scripts/target/analytics-parity/reference.exs</c> writes from
/// Phoenix's own functions into <c>tests/Fixtures/analytics</c>, and the readers the rule
/// tests share. Every family's case count is pinned, so a shrunk fixture fails.
/// </summary>
internal static class AnalyticsVectors
{
    public const int PositionKeyCases = 50;
    public const int CaptureAssemblyCases = 4;
    public const int MovementCases = 10;
    public const int ConcentrationCases = 11;
    public const int DivisionCases = 43;
    public const int PercentCases = 28;
    public const int DeltaCases = 34;
    public const int UsageMergeCases = 12;
    public const int EventCases = 22;

    private static readonly Lazy<JsonElement> PositionKeyDocument = new(() => Load("position-keys.json"));
    private static readonly Lazy<JsonElement> DashboardDocument = new(() => Load("dashboard-vectors.json"));
    private static readonly Lazy<JsonElement> EventDocument = new(() => Load("event-vectors.json"));

    public static JsonElement PositionKeys => PositionKeyDocument.Value.GetProperty("cases");

    public static JsonElement Dashboard(string family) => DashboardDocument.Value.GetProperty(family);

    public static JsonElement Events => EventDocument.Value.GetProperty("cases");

    /// <summary>The array, after asserting it holds exactly <paramref name="expected"/> cases.</summary>
    public static JsonElement.ArrayEnumerator Cases(JsonElement array, int expected)
    {
        Assert.Equal(JsonValueKind.Array, array.ValueKind);
        Assert.Equal(expected, array.GetArrayLength());
        return array.EnumerateArray();
    }

    public static string? Text(JsonElement element, string property) =>
        element.TryGetProperty(property, out var value) && value.ValueKind != JsonValueKind.Null ? value.GetString() : null;

    public static string Id(JsonElement element) => element.GetProperty("id").GetString()!;

    /// <summary>A decimal string as an exact .NET decimal; it must keep its scale.</summary>
    public static decimal? Decimal(JsonElement element, string property) =>
        Text(element, property) is { } text ? ExactDecimal(text) : null;

    public static decimal ExactDecimal(string text) =>
        TryExactDecimal(text, out var value) ? value : throw new FormatException($"{text} is not an exact decimal.");

    /// <summary>
    /// The decimal that holds exactly the Elixir value of <paramref name="text"/>, coefficient
    /// and exponent, or false when .NET <see cref="decimal"/> cannot.
    /// </summary>
    public static bool TryExactDecimal(string text, out decimal value)
    {
        var parsed = ElixirDecimal.Parse(text);
        return decimal.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out value)
            && ElixirDecimal.FromDecimal(value) == parsed;
    }

    /// <summary>The value as Elixir's <c>Decimal.to_string(:normal)</c> writes it, or null.</summary>
    public static string? Normal(decimal? value) => value is { } amount ? ElixirDecimal.FromDecimal(amount).ToString() : null;

    private static JsonElement Load(string name)
    {
        using var document = JsonDocument.Parse(File.ReadAllBytes(PostgreSqlFixture.FixturePath("analytics", name)));
        return document.RootElement.Clone();
    }
}
