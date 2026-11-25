using System.Globalization;
using System.Numerics;
using System.Text.Json;
using Grimoire.Server.Features.Analytics.Internal.Rules;
using Grimoire.Server.Features.Catalog.Contracts;
using Grimoire.Server.Features.Catalog.Internal.Rules;
using static Grimoire.Server.IntegrationTests.Analytics.AnalyticsVectors;

namespace Grimoire.Server.IntegrationTests.Analytics;

/// <summary>
/// Movement, concentration, division, and display formatting against the dashboard vectors.
/// </summary>
public sealed class AnalyticsDashboardRuleTests
{
    private static readonly DateOnly PriorSnapshotDate = new(2026, 11, 19);

    [Fact]
    public void MovementMatchesTheVectors()
    {
        foreach (var vector in Cases(Dashboard("movement"), MovementCases))
        {
            var direction = vector.GetProperty("direction").GetString() switch
            {
                "movers" => AnalyticsMovementDirection.Movers,
                "losers" => AnalyticsMovementDirection.Losers,
                var other => throw new InvalidOperationException(other)
            };
            var priorDate = vector.GetProperty("hasPrior").GetBoolean() ? PriorSnapshotDate : (DateOnly?)null;

            var queried = AnalyticsMovementProductRule.Query(Positions(vector, "latestPositions"), Positions(vector, "priorPositions"), priorDate, direction);
            var shown = AnalyticsMovementProductRule.Shown(queried, direction);

            Assert.Equal(ExpectedRows(vector, "queried"), queried.Select(Describe).ToArray());
            Assert.Equal(ExpectedRows(vector, "shown"), shown.Select(Describe).ToArray());
        }
    }

    [Fact]
    public void ConcentrationMatchesTheVectors()
    {
        foreach (var vector in Cases(Dashboard("concentration"), ConcentrationCases))
        {
            var total = ExactDecimal(vector.GetProperty("totalValueUsd").GetString()!);
            var rows = AnalyticsConcentrationProductRule.Select(Positions(vector, "positions"), total);

            var expected = vector.GetProperty("rows").EnumerateArray()
                .Select(row => $"{Text(row, "positionKey")}|{Text(row, "estimatedValueUsd")}|{Text(row, "shareOfTotal")}|{Text(row, "shareDisplay")}")
                .ToArray();
            var actual = rows
                .Select(row => $"{row.Position.PositionKey}|{Normal(row.Position.EstimatedValueUsd)}|{row.ShareOfTotal}|{AnalyticsPercentProductRule.Format(row.ShareOfTotal)}")
                .ToArray();
            Assert.Equal(expected, actual);
        }
    }

    /// <summary>
    /// Every pair runs through the <see cref="ContextDecimal"/> overload, and every pair .NET
    /// <see cref="decimal"/> holds exactly runs through the <see cref="decimal"/> overload too.
    /// </summary>
    [Fact]
    public void DivisionMatchesTheVectors()
    {
        var decimalPairs = 0;
        var mismatches = new List<string>();
        foreach (var vector in Cases(Dashboard("division"), DivisionCases))
        {
            var numerator = Text(vector, "numerator");
            var denominator = vector.GetProperty("denominator").GetString()!;
            var expected = vector.GetProperty("quotient").GetString();

            var viaContext = AnalyticsDivisionProductRule.SafeDivide(
                numerator is null ? null : ContextDecimal.Parse(numerator),
                ContextDecimal.Parse(denominator)).ToString();
            if (viaContext != expected)
            {
                mismatches.Add($"{numerator} / {denominator}: expected {expected}, got {viaContext}");
            }

            decimal numeratorValue = 0m;
            if ((numerator is null || TryExactDecimal(numerator, out numeratorValue)) && TryExactDecimal(denominator, out var denominatorValue))
            {
                decimalPairs++;
                var viaDecimal = AnalyticsDivisionProductRule.SafeDivide(numerator is null ? null : numeratorValue, denominatorValue).ToString();
                if (viaDecimal != expected)
                {
                    mismatches.Add($"{numerator} / {denominator} as decimal: expected {expected}, got {viaDecimal}");
                }
            }
        }

        Assert.Empty(mismatches);
        Assert.Equal(DivisionCases - 1, decimalPairs);
    }

    [Fact]
    public void PercentMatchesTheVectors()
    {
        var mismatches = new List<string>();
        foreach (var vector in Cases(Dashboard("percent"), PercentCases))
        {
            var share = Text(vector, "share");
            var expected = vector.GetProperty("display").GetString();
            var actual = AnalyticsPercentProductRule.Format(share is null ? null : ContextDecimal.Parse(share));
            if (actual != expected)
            {
                mismatches.Add($"{share}: expected {expected}, got {actual}");
            }
        }

        Assert.Empty(mismatches);
    }

    [Fact]
    public void DeltaDisplayMatchesTheVectorsThroughCatalogFormatting()
    {
        var formatting = new CatalogDisplayFormatting();
        var mismatches = new List<string>();
        var locales = new HashSet<string>(StringComparer.Ordinal);
        foreach (var vector in Cases(Dashboard("delta"), DeltaCases))
        {
            var locale = vector.GetProperty("locale").GetString()!;
            locales.Add(locale);
            var delta = AnalyticsVectors.Decimal(vector, "delta");
            var expected = vector.GetProperty("display").GetString();
            var actual = AnalyticsDeltaDisplayProductRule.Format(delta, value => formatting.FormatCurrency(value, DisplayCurrencies.Usd, locale)!);
            if (actual != expected)
            {
                mismatches.Add($"{delta} {locale}: expected {expected}, got {actual}");
            }
        }

        Assert.Empty(mismatches);
        Assert.Equal([DisplayLocales.EnglishGreatBritain, DisplayLocales.EnglishUnitedStates], locales.Order(StringComparer.Ordinal));
    }

    [Fact]
    public void ContextDecimalKeepsTheDecimalScaleAndSign()
    {
        Assert.Equal(new ContextDecimal(new BigInteger(49500), -4), ContextDecimal.FromDecimal(4.9500m));
        Assert.Equal(new ContextDecimal(new BigInteger(-225), -2), ContextDecimal.FromDecimal(-2.25m));
        Assert.Equal(new ContextDecimal(BigInteger.Parse("79228162514264337593543950335", CultureInfo.InvariantCulture), 0), ContextDecimal.FromDecimal(decimal.MaxValue));
        Assert.Equal(new ContextDecimal(BigInteger.One, -28), ContextDecimal.FromDecimal(0.0000000000000000000000000001m));
        Assert.Equal(new ContextDecimal(BigInteger.One, 3), ContextDecimal.Parse("1E+3"));
        Assert.Equal("1000", ContextDecimal.Parse("1E+3").ToString());
        Assert.NotEqual(ContextDecimal.Parse("0.25"), ContextDecimal.Parse("0.250"));
        Assert.Throws<DivideByZeroException>(() => ContextDecimal.Divide(ContextDecimal.Parse("1"), ContextDecimal.Parse("0.00")));
        Assert.Throws<FormatException>(() => ContextDecimal.Parse("1.2.3"));
    }

    [Fact]
    public void ContextDecimalRoundAppliesTheContextBeforeThePlaces()
    {
        Assert.Equal("0.1", ContextDecimal.Parse("0.049999999999999999999999999995").Round(1).ToString());
        Assert.Equal("1.1", ContextDecimal.FromDecimal(1.0499999999999999999999999995m).Round(1).ToString());
        Assert.Equal("0.0", ContextDecimal.Parse("0.0499999999999999999999999999").Round(1).ToString());
    }

    [Fact]
    public void ConcentrationNeedsAPositiveTotal()
    {
        AnalyticsPositionValues[] positions = [Position("a", "priced", 2m)];

        Assert.Empty(AnalyticsConcentrationProductRule.Select(positions, 0m));
        Assert.Empty(AnalyticsConcentrationProductRule.Select(positions, -4m));
        Assert.Single(AnalyticsConcentrationProductRule.Select(positions, 4m));
    }

    [Fact]
    public void APricedPriorWithoutAnEstimateHasNoPreviousValue()
    {
        AnalyticsPositionValues[] latest = [Position("a", "priced", 3m)];
        AnalyticsPositionValues[] prior = [Position("a", "priced", null)];

        var row = Assert.Single(AnalyticsMovementProductRule.Query(latest, prior, PriorSnapshotDate, AnalyticsMovementDirection.Movers));

        Assert.Null(row.PreviousValueUsd);
    }

    [Fact]
    public void DeltaDisplayTakesItsSignFromTheUnroundedValue()
    {
        static string Echo(decimal value) => value.ToString(CultureInfo.InvariantCulture);

        Assert.Equal("\u2014", AnalyticsDeltaDisplayProductRule.Format(null, Echo));
        Assert.Equal("+0.001", AnalyticsDeltaDisplayProductRule.Format(0.001m, Echo));
        Assert.Equal("-0.004", AnalyticsDeltaDisplayProductRule.Format(-0.004m, Echo));
        Assert.Equal("0.00", AnalyticsDeltaDisplayProductRule.Format(0.00m, Echo));
    }

    /// <summary>A vector position: fixed fields around the ones the vector varies.</summary>
    private static AnalyticsPositionValues[] Positions(JsonElement vector, string property) =>
    [
        .. vector.GetProperty(property).EnumerateArray().Select(position => new AnalyticsPositionValues(
            Text(position, "positionKey")!,
            "mtg",
            Text(position, "label")!,
            "tst",
            "1",
            null,
            "nonfoil",
            "near_mint",
            null,
            1,
            Text(position, "valuationStatus")!,
            AnalyticsVectors.Decimal(position, "estimatedValueUsd"),
            AnalyticsVectors.Decimal(position, "estimatedValueUsd")))
    ];

    private static AnalyticsPositionValues Position(string key, string status, decimal? estimate) =>
        new(key, "mtg", key, "tst", "1", null, "nonfoil", "near_mint", null, 1, status, estimate, estimate);

    private static string[] ExpectedRows(JsonElement vector, string property) =>
    [
        .. vector.GetProperty(property).EnumerateArray().Select(row =>
            $"{Text(row, "positionKey")}|{Text(row, "label")}|{Text(row, "currentValueUsd")}|{Text(row, "previousValueUsd")}|{Text(row, "deltaValueUsd")}|{Text(row, "previousSnapshotDate")}")
    ];

    private static string Describe(AnalyticsMovementRow row) =>
        $"{row.Position.PositionKey}|{row.Position.Name}|{Normal(row.CurrentValueUsd)}|{Normal(row.PreviousValueUsd)}|{Normal(row.DeltaValueUsd)}|{row.PreviousSnapshotDate?.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)}";
}
