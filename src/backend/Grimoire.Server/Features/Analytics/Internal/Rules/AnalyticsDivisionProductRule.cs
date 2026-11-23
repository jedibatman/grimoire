using Grimoire.Server.Features.Contracts;

namespace Grimoire.Server.Features.Analytics.Internal.Rules;

/// <summary>
/// Phoenix <c>Grimoire.Analytics.safe_div/2</c> (migrate-analytics design Decision 8): zero
/// for an absent numerator or a zero denominator, otherwise <c>Decimal.div/2</c> in the
/// default context (28 significant digits, half up, ideal exponent). .NET <see cref="decimal"/>
/// division rounds half to even and caps the scale at 28, so the quotient is an
/// <see cref="ElixirDecimal"/>.
/// </summary>
internal sealed class AnalyticsDivisionProductRule : IProductRule
{
    public static ElixirDecimal SafeDivide(decimal? numerator, decimal denominator) =>
        numerator is { } value
            ? SafeDivide(ElixirDecimal.FromDecimal(value), ElixirDecimal.FromDecimal(denominator))
            : ElixirDecimal.Zero;

    /// <inheritdoc cref="SafeDivide(decimal?, decimal)"/>
    public static ElixirDecimal SafeDivide(ElixirDecimal? numerator, ElixirDecimal denominator) =>
        numerator is { } value && !denominator.IsZero
            ? ElixirDecimal.Divide(value, denominator)
            : ElixirDecimal.Zero;
}
