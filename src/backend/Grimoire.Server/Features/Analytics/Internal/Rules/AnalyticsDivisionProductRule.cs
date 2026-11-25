using Grimoire.Server.Features.Contracts;

namespace Grimoire.Server.Features.Analytics.Internal.Rules;

/// <summary>
/// Safe division for dashboard shares: zero for an absent numerator or a zero denominator,
/// otherwise the quotient in the 28-significant-digit context (half up, ideal exponent).
/// .NET <see cref="decimal"/> division rounds half to even and caps the scale at 28, so the
/// quotient is a <see cref="ContextDecimal"/>.
/// </summary>
internal sealed class AnalyticsDivisionProductRule : IProductRule
{
    public static ContextDecimal SafeDivide(decimal? numerator, decimal denominator) =>
        numerator is { } value
            ? SafeDivide(ContextDecimal.FromDecimal(value), ContextDecimal.FromDecimal(denominator))
            : ContextDecimal.Zero;

    /// <inheritdoc cref="SafeDivide(decimal?, decimal)"/>
    public static ContextDecimal SafeDivide(ContextDecimal? numerator, ContextDecimal denominator) =>
        numerator is { } value && !denominator.IsZero
            ? ContextDecimal.Divide(value, denominator)
            : ContextDecimal.Zero;
}
