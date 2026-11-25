using Grimoire.Server.Features.Contracts;

namespace Grimoire.Server.Features.Analytics.Internal.Rules;

/// <summary>
/// The dashboard's percent display: the share times 100, rounded half up to one fractional digit,
/// in plain notation with a <c>.</c> separator and a <c>%</c> suffix, whatever the display locale
/// (<c>12.5%</c>, <c>10.0%</c>). An absent share is <c>0%</c>.
/// </summary>
internal sealed class AnalyticsPercentProductRule : IProductRule
{
    public static string Format(ContextDecimal? share) =>
        share is { } value ? $"{value.TimesOneHundred().Round(1)}%" : "0%";
}

/// <summary>
/// The dashboard's delta display: <c>—</c> for an absent delta; otherwise <c>+</c> before a
/// positive value and <c>-</c> before the absolute value of a negative one, the sign taken from the
/// unrounded value (<c>-0.004</c> shows <c>-$0.00</c>), and no sign for zero. The currency text
/// comes from <paramref name="formatUsd"/>, the display locale's USD formatting.
/// </summary>
internal sealed class AnalyticsDeltaDisplayProductRule : IProductRule
{
    public const string Absent = "\u2014";

    public static string Format(decimal? delta, Func<decimal, string> formatUsd)
    {
        ArgumentNullException.ThrowIfNull(formatUsd);

        return delta switch
        {
            null => Absent,
            > 0m => "+" + formatUsd(delta.Value),
            < 0m => "-" + formatUsd(Math.Abs(delta.Value)),
            _ => formatUsd(delta.Value)
        };
    }
}
