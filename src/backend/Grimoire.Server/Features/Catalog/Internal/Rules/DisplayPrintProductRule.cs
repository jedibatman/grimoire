using System.Globalization;
using Grimoire.Server.Features.Contracts;

namespace Grimoire.Server.Features.Catalog.Internal.Rules;

/// <summary>The print facts the display-print key, families, and grouping read.</summary>
/// <param name="ReleasedAt">The stored release column only, never the payload date.</param>
internal sealed record PrintOrderFacts(
    Guid Id,
    bool IsSpecial,
    bool IsStandardFamilyPrint,
    DateOnly? ReleasedAt,
    string? StandardReleaseRootCode,
    string SetCode,
    string CollectorNumber,
    bool IsVariation,
    Guid? VariationOfPrintId,
    Guid? VariationRootPrintId)
{
    /// <summary>Phoenix <c>variation_root_print_id/1</c>: the stored root, then the parent, then the print itself.</summary>
    public Guid FamilyRootId => VariationRootPrintId ?? VariationOfPrintId ?? Id;
}

/// <summary>A base print and its variations, in display order.</summary>
internal sealed record PrintFamily<T>(Guid RootPrintId, T BasePrint, IReadOnlyList<T> Variations);

/// <summary>Grouped prints: the ordinary families and the special prints, each in display order.</summary>
internal sealed record GroupedPrints<T>(IReadOnlyList<PrintFamily<T>> Families, IReadOnlyList<T> SpecialPrints);

/// <summary>
/// Display-print ordering, families, featured-print choice, and grouping, ported from
/// Phoenix <c>print_display_sort_key/1</c>, <c>build_print_families/1</c>,
/// <c>variation_family_representatives/1</c>, <c>choose_display_print/3</c>, and
/// <c>group_prints/1</c>.
/// </summary>
/// <remarks>
/// The key is Phoenix's Erlang tuple compared in term order: special prints last,
/// standard-family prints first, released before unreleased or undated, newest date
/// first (undated after every date), then the standard root code, set code, natural
/// collector number, and the print <c>id</c>, each text compared in binary (code point)
/// order. The <c>id</c> is compared as its lowercase hyphenated string, never as a
/// <see cref="Guid"/>, whose <see cref="Guid.CompareTo(Guid)"/> order differs.
/// </remarks>
internal sealed class DisplayPrintProductRule : IProductRule
{
    /// <summary>Sorts by the display-print key; the sort is stable.</summary>
    public static IReadOnlyList<T> Sort<T>(IEnumerable<T> prints, Func<T, PrintOrderFacts> facts, DateOnly today)
    {
        ArgumentNullException.ThrowIfNull(prints);
        ArgumentNullException.ThrowIfNull(facts);

        var comparer = KeyComparer(today);
        return [.. prints.OrderBy(facts, comparer)];
    }

    /// <summary>Compares two prints by the display-print key on <paramref name="today"/>.</summary>
    public static IComparer<PrintOrderFacts> KeyComparer(DateOnly today)
    {
        return Comparer<PrintOrderFacts>.Create((left, right) => CompareKeys(left, right, today));
    }

    /// <summary>
    /// The ordinary print families: prints grouped by family root in order of each root's
    /// first appearance in display order. The base print is the first non-variation in the
    /// family, or its first print when every print is a variation.
    /// </summary>
    public static IReadOnlyList<PrintFamily<T>> BuildFamilies<T>(
        IEnumerable<T> prints,
        Func<T, PrintOrderFacts> facts,
        DateOnly today)
    {
        var sorted = Sort(prints, facts, today);
        var families = new List<PrintFamily<T>>();
        foreach (var group in sorted.GroupBy(print => facts(print).FamilyRootId))
        {
            var members = group.ToList();
            var basePrint = members.FirstOrDefault(print => !facts(print).IsVariation, members[0]);
            var baseId = facts(basePrint).Id;
            families.Add(new PrintFamily<T>(
                group.Key,
                basePrint,
                [.. members.Where(print => facts(print).Id != baseId)]));
        }

        return families;
    }

    /// <summary>Each family's base print, in display order.</summary>
    public static IReadOnlyList<T> FamilyRepresentatives<T>(
        IEnumerable<T> prints,
        Func<T, PrintOrderFacts> facts,
        DateOnly today)
    {
        return Sort(BuildFamilies(prints, facts, today).Select(static family => family.BasePrint), facts, today);
    }

    /// <summary>
    /// The displayed print among <paramref name="candidates"/>. Without set or rarity
    /// filters, the stored featured print wins when it is a family representative; then
    /// the first representative. With either filter active, the first representative of
    /// the matching candidates wins.
    /// </summary>
    public static T? ChooseDisplayPrint<T>(
        IReadOnlyCollection<T> candidates,
        Func<T, PrintOrderFacts> facts,
        Guid? featuredPrintId,
        bool printFiltersActive,
        DateOnly today)
        where T : class
    {
        ArgumentNullException.ThrowIfNull(candidates);

        if (candidates.Count == 0)
        {
            return null;
        }

        var representatives = FamilyRepresentatives(candidates, facts, today);
        if (printFiltersActive)
        {
            return representatives.Count > 0 ? representatives[0] : null;
        }

        return representatives.FirstOrDefault(print => facts(print).Id == featuredPrintId)
               ?? (representatives.Count > 0 ? representatives[0] : candidates.First());
    }

    /// <summary>
    /// Splits prints into ordinary families and special prints by
    /// <see cref="PrintOrderFacts.IsSpecial"/>, keeping display order in each.
    /// </summary>
    public static GroupedPrints<T> Group<T>(IEnumerable<T> prints, Func<T, PrintOrderFacts> facts, DateOnly today)
    {
        var sorted = Sort(prints, facts, today);
        return new GroupedPrints<T>(
            BuildFamilies(sorted.Where(print => !facts(print).IsSpecial), facts, today),
            [.. sorted.Where(print => facts(print).IsSpecial)]);
    }

    /// <summary>Erlang term order of the two display-print key tuples.</summary>
    public static int CompareKeys(PrintOrderFacts left, PrintOrderFacts right, DateOnly today)
    {
        ArgumentNullException.ThrowIfNull(left);
        ArgumentNullException.ThrowIfNull(right);

        var compared = Flag(left.IsSpecial).CompareTo(Flag(right.IsSpecial));
        if (compared != 0)
        {
            return compared;
        }

        compared = Flag(!left.IsStandardFamilyPrint).CompareTo(Flag(!right.IsStandardFamilyPrint));
        if (compared != 0)
        {
            return compared;
        }

        compared = ReleaseBucket(left.ReleasedAt, today).CompareTo(ReleaseBucket(right.ReleasedAt, today));
        if (compared != 0)
        {
            return compared;
        }

        compared = NegatedDayNumber(left.ReleasedAt).CompareTo(NegatedDayNumber(right.ReleasedAt));
        if (compared != 0)
        {
            return compared;
        }

        compared = CatalogText.CompareBinary(left.StandardReleaseRootCode ?? string.Empty, right.StandardReleaseRootCode ?? string.Empty);
        if (compared != 0)
        {
            return compared;
        }

        compared = CatalogText.CompareBinary(left.SetCode, right.SetCode);
        if (compared != 0)
        {
            return compared;
        }

        compared = CompareNatural(left.CollectorNumber, right.CollectorNumber);
        if (compared != 0)
        {
            return compared;
        }

        return string.CompareOrdinal(IdKey(left.Id), IdKey(right.Id));
    }

    /// <summary>
    /// Phoenix <c>natural_sort_key/1</c> compared in term order: the value splits into
    /// runs of ASCII digits and runs of anything else; a digit run is an arbitrary-size
    /// integer and sorts before any text run; text runs compare in binary order; and a
    /// key that is a prefix of another sorts first.
    /// </summary>
    public static int CompareNatural(string? left, string? right)
    {
        var leftRuns = NaturalRuns(left);
        var rightRuns = NaturalRuns(right);
        for (var index = 0; index < Math.Min(leftRuns.Count, rightRuns.Count); index++)
        {
            var (leftIsNumber, leftText) = leftRuns[index];
            var (rightIsNumber, rightText) = rightRuns[index];
            var compared = (leftIsNumber ? 0 : 1).CompareTo(rightIsNumber ? 0 : 1);
            if (compared == 0)
            {
                compared = leftIsNumber
                    ? CompareDigitRuns(leftText, rightText)
                    : CatalogText.CompareBinary(leftText, rightText);
            }

            if (compared != 0)
            {
                return compared;
            }
        }

        return leftRuns.Count.CompareTo(rightRuns.Count);
    }

    /// <summary>The print id as Phoenix held it: the lowercase hyphenated string.</summary>
    public static string IdKey(Guid id) => id.ToString("D", CultureInfo.InvariantCulture);

    private static int Flag(bool value) => value ? 1 : 0;

    private static int ReleaseBucket(DateOnly? releasedAt, DateOnly today)
    {
        return releasedAt is { } date && date <= today ? 0 : 1;
    }

    // -Date.to_gregorian_days(date), and 0 for no date, which sorts after every date.
    private static long NegatedDayNumber(DateOnly? releasedAt)
    {
        return releasedAt is { } date ? -(date.DayNumber + 366L) : 0L;
    }

    private static List<(bool IsNumber, string Text)> NaturalRuns(string? value)
    {
        // natural_sort_key(nil) is [{1, ""}].
        if (value is null)
        {
            return [(false, string.Empty)];
        }

        var runs = new List<(bool, string)>();
        var start = 0;
        while (start < value.Length)
        {
            var isNumber = char.IsAsciiDigit(value[start]);
            var end = start + 1;
            while (end < value.Length && char.IsAsciiDigit(value[end]) == isNumber)
            {
                end++;
            }

            runs.Add((isNumber, value[start..end]));
            start = end;
        }

        return runs;
    }

    private static int CompareDigitRuns(string left, string right)
    {
        var leftDigits = left.TrimStart('0');
        var rightDigits = right.TrimStart('0');
        var compared = leftDigits.Length.CompareTo(rightDigits.Length);
        return compared != 0 ? compared : string.CompareOrdinal(leftDigits, rightDigits);
    }
}
