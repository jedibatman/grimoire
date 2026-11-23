using System.Globalization;
using System.Numerics;
using System.Text;

namespace Grimoire.Server.Features.Analytics.Internal.Rules;

/// <summary>
/// An Elixir <c>Decimal</c> value: a signed coefficient and a base-10 exponent, so it holds
/// results beyond .NET <see cref="decimal"/>'s scale of 28 (<c>0.01 ÷ 7000</c> is
/// <c>0.000001428571428571428571428571429</c>). The arithmetic ports Decimal 2.4's default
/// context: precision 28, rounding <c>:half_up</c>, and no normalization of results, so an
/// ideal exponent survives (<c>4.9500 ÷ 1</c> is <c>4.9500</c>). Equality is structural, as
/// for Elixir's struct: <c>0.25</c> and <c>0.250</c> differ. A negative zero, which Elixir can
/// hold and PostgreSQL <c>numeric</c> cannot, is not represented.
/// </summary>
internal readonly record struct ElixirDecimal(BigInteger Coefficient, int Exponent)
{
    /// <summary>The default context's precision, in significant digits.</summary>
    public const int Precision = 28;

    /// <summary><c>Decimal.new("0")</c>.</summary>
    public static ElixirDecimal Zero { get; } = new(BigInteger.Zero, 0);

    private static readonly ElixirDecimal OneHundred = new(new BigInteger(100), 0);

    public bool IsZero => Coefficient.IsZero;

    /// <summary>The same coefficient and exponent as the .NET value: its scale is kept.</summary>
    public static ElixirDecimal FromDecimal(decimal value)
    {
        Span<int> bits = stackalloc int[4];
        _ = decimal.GetBits(value, bits);
        var magnitude = (new BigInteger((uint)bits[2]) << 64) | (new BigInteger((uint)bits[1]) << 32) | (uint)bits[0];
        var scale = (bits[3] >> 16) & 0xFF;
        return new ElixirDecimal(bits[3] < 0 ? -magnitude : magnitude, -scale);
    }

    /// <summary>
    /// <c>Decimal.new/1</c> for finite text: an optional sign, digits with an optional
    /// fraction, and an optional exponent (<c>1.50</c>, <c>-0.125</c>, <c>1E+3</c>).
    /// </summary>
    public static ElixirDecimal Parse(string text)
    {
        ArgumentException.ThrowIfNullOrEmpty(text);

        var index = 0;
        var negative = false;
        if (text[index] is '+' or '-')
        {
            negative = text[index] == '-';
            index++;
        }

        var digits = new StringBuilder();
        var exponent = 0;
        var sawPoint = false;
        for (; index < text.Length && (char.IsAsciiDigit(text[index]) || (text[index] == '.' && !sawPoint)); index++)
        {
            if (text[index] == '.')
            {
                sawPoint = true;
                continue;
            }

            digits.Append(text[index]);
            if (sawPoint)
            {
                exponent--;
            }
        }

        if (digits.Length == 0)
        {
            throw new FormatException($"'{text}' is not a decimal.");
        }

        if (index < text.Length)
        {
            if (text[index] is not ('e' or 'E'))
            {
                throw new FormatException($"'{text}' is not a decimal.");
            }

            exponent += int.Parse(text.AsSpan(index + 1), NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture);
        }

        var coefficient = BigInteger.Parse(digits.ToString(), NumberStyles.None, CultureInfo.InvariantCulture);
        return new ElixirDecimal(negative ? -coefficient : coefficient, exponent);
    }

    /// <summary>
    /// <c>Decimal.div/2</c> in the default context, step for step: align the coefficients,
    /// long-divide until the dividend is exhausted at a non-negative adjustment or the
    /// quotient reaches 29 digits, then round to 28 significant digits half up. The divisor
    /// must not be zero.
    /// </summary>
    public static ElixirDecimal Divide(ElixirDecimal numerator, ElixirDecimal denominator)
    {
        if (denominator.IsZero)
        {
            throw new DivideByZeroException("Decimal.div/2 signals division_by_zero for a zero divisor.");
        }

        var negative = numerator.Coefficient.Sign * denominator.Coefficient.Sign < 0;
        if (numerator.IsZero)
        {
            return Context(BigInteger.Zero, numerator.Exponent - denominator.Exponent, negative: false);
        }

        var dividend = BigInteger.Abs(numerator.Coefficient);
        var divisor = BigInteger.Abs(denominator.Coefficient);
        var adjust = 0;

        // div_adjust/3
        while (dividend < divisor)
        {
            dividend *= 10;
            adjust++;
        }

        while (dividend >= divisor * 10)
        {
            divisor *= 10;
            adjust--;
        }

        // div_calc/5: repeated subtraction is a quotient and remainder.
        var precisionLimit = BigInteger.Pow(10, Precision);
        var quotient = BigInteger.Zero;
        while (true)
        {
            if (dividend >= divisor)
            {
                quotient += BigInteger.DivRem(dividend, divisor, out dividend);
                continue;
            }

            if ((dividend.IsZero && adjust >= 0) || quotient >= precisionLimit)
            {
                break;
            }

            dividend *= 10;
            quotient *= 10;
            adjust++;
        }

        return Context(quotient, numerator.Exponent - denominator.Exponent - adjust, negative);
    }

    /// <summary><c>Decimal.mult/2</c> in the default context.</summary>
    public static ElixirDecimal Multiply(ElixirDecimal left, ElixirDecimal right)
    {
        var product = left.Coefficient * right.Coefficient;
        return Context(BigInteger.Abs(product), left.Exponent + right.Exponent, product.Sign < 0);
    }

    /// <summary>
    /// <c>Decimal.round(value, places)</c> with the default <c>:half_up</c> mode: normalize
    /// (strip trailing zeros, then apply the default context), round the magnitude half up (or pad with zeros) to exactly <paramref name="places"/>
    /// fractional digits, then apply the default context.
    /// </summary>
    public ElixirDecimal Round(int places)
    {
        var negative = Coefficient.Sign < 0;
        var magnitude = BigInteger.Abs(Coefficient);
        var exponent = Exponent;

        // normalize/1
        if (magnitude.IsZero)
        {
            exponent = 0;
        }
        else
        {
            while ((magnitude % 10).IsZero)
            {
                magnitude /= 10;
                exponent++;
            }

            // normalize/1 also applies the default context, so a coefficient over 28 digits
            // is rounded half up to 28 before rounding to the places.
            var contexted = Context(magnitude, exponent, negative);
            magnitude = BigInteger.Abs(contexted.Coefficient);
            exponent = contexted.Exponent;
        }

        var target = -places;
        if (exponent < target)
        {
            magnitude = RoundHalfUp(magnitude, target - exponent);
        }
        else if (exponent > target)
        {
            magnitude *= BigInteger.Pow(10, exponent - target);
        }

        return Context(magnitude, target, negative);
    }

    /// <summary><c>Decimal.mult(value, Decimal.new("100"))</c>, the percent's scaling.</summary>
    public ElixirDecimal TimesOneHundred() => Multiply(this, OneHundred);

    /// <summary><c>Decimal.to_string(value, :normal)</c>: plain notation, never an exponent.</summary>
    public override string ToString()
    {
        var digits = BigInteger.Abs(Coefficient).ToString(CultureInfo.InvariantCulture);
        var builder = new StringBuilder();
        if (Coefficient.Sign < 0)
        {
            builder.Append('-');
        }

        if (Exponent >= 0)
        {
            builder.Append(digits).Append('0', Exponent);
        }
        else
        {
            var integerDigits = digits.Length + Exponent;
            if (integerDigits > 0)
            {
                builder.Append(digits, 0, integerDigits).Append('.').Append(digits, integerDigits, digits.Length - integerDigits);
            }
            else
            {
                builder.Append("0.").Append('0', -integerDigits).Append(digits);
            }
        }

        return builder.ToString();
    }

    /// <summary>
    /// <c>context/2</c>'s precision step: a coefficient longer than 28 digits keeps its first
    /// 28, incremented when the first dropped digit is 5 or more, and the exponent grows by
    /// the dropped count. As in Decimal, an increment that carries to 29 digits stays.
    /// </summary>
    private static ElixirDecimal Context(BigInteger magnitude, int exponent, bool negative)
    {
        var digitCount = magnitude.IsZero ? 1 : magnitude.ToString(CultureInfo.InvariantCulture).Length;
        if (digitCount > Precision)
        {
            magnitude = RoundHalfUp(magnitude, digitCount - Precision);
            exponent += digitCount - Precision;
        }

        return new ElixirDecimal(negative ? -magnitude : magnitude, exponent);
    }

    /// <summary>
    /// Drops <paramref name="dropped"/> trailing digits, adding one when the first dropped
    /// digit is 5 or more (<c>increment?(:half_up, ...)</c>).
    /// </summary>
    private static BigInteger RoundHalfUp(BigInteger magnitude, int dropped)
    {
        var divisor = BigInteger.Pow(10, dropped);
        var kept = BigInteger.DivRem(magnitude, divisor, out var remainder);
        return remainder * 2 >= divisor ? kept + 1 : kept;
    }
}
