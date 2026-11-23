using System.Globalization;
using Grimoire.Server.Features.Catalog.Contracts;
using Grimoire.Server.Features.Decks.Internal.Construction;

namespace Grimoire.Server.Features.Decks.Internal.Reporting;

/// <summary>
/// Phoenix <c>Grimoire.Decks.Report.build/2</c> (migrate-decks-and-import design Decision 10,
/// Repository Owner decision OD-2) as pure code over <see cref="DeckReportInput"/>.
/// <list type="bullet">
/// <item><b>Allocation.</b> Each Oracle card's owned copies (negative counts as zero) go to
/// its entries in section priority (mainboard, sideboard, maybeboard, then anything else),
/// then <c>inserted_at</c>, then identifier. An entry owns <c>min(required, remaining)</c>,
/// and the remainder drops by the entry's stored quantity, floored at zero, exactly as
/// Phoenix's <c>map_reduce</c> does.</item>
/// <item><b>Order.</b> Entries sort by section priority, the <c>String.downcase/1</c> Oracle
/// name in binary (code point) order, <c>inserted_at</c>, then the identifier as lowercase
/// UUID text. Phoenix compares <c>inserted_at</c> with Erlang term order, which for a
/// <c>DateTime</c> struct compares its fields in key order (day, hour, microsecond, minute,
/// month, second, year) rather than chronologically; <see cref="CompareInsertedAt"/> keeps
/// that order, and a missing timestamp is <c>0001-01-01T00:00:00Z</c>.</item>
/// <item><b>Price.</b> The display print is the exact print when the entry has one and
/// <see cref="DeckReportInput.ExactPrints"/> holds it, otherwise the featured print; its
/// <c>price_usd</c> is the anchor. Values are <c>unit * quantity</c> in
/// <see cref="decimal"/>, which keeps the scale <c>Decimal.mult/2</c> produces; a priced
/// zero quantity is <c>0</c>; an unpriced entry adds its owned and missing quantities and
/// one entry to the unpriced counters.</item>
/// <item><b>Composition.</b> Mana value is the <c>cmc</c> number truncated toward zero;
/// a negative or missing one is unavailable, and <c>6</c> and above share <c>6+</c>. An
/// empty color identity is colorless (<c>C</c>); otherwise the known colors <c>W</c>,
/// <c>U</c>, <c>B</c>, <c>R</c>, <c>G</c> are kept once each in order, and a null or
/// colorless-of-known-colors list is unavailable. Each count adds the required quantity.</item>
/// <item><b>Legality.</b> The status of the deck's format in the card's legalities, when it
/// is one of the four known tokens, else <c>unavailable</c>.</item>
/// </list>
/// <para>
/// <b>What Slice 3 must supply</b> in <see cref="DeckCardFacts"/>, mirroring
/// <c>CardPresentation</c> over the stored Oracle payload:
/// <see cref="DeckCardFacts.ColorIdentity"/> is an empty list when the payload has no
/// <c>color_identity</c> key, null when it holds JSON <c>null</c> or a non-array, and
/// otherwise every element in order, a non-string element kept as some text that is not a
/// color symbol (its raw JSON, say) rather than dropped, because <c>[1]</c> is
/// color-unavailable while <c>[]</c> is colorless.
/// <see cref="DeckCardFacts.ManaValue"/> is the <c>cmc</c> value when it is a JSON number,
/// else null. <see cref="DeckCardFacts.Legalities"/> is null unless <c>legalities</c> is a
/// JSON object, keyed ordinally with the last duplicate key winning; a non-string value may
/// be omitted. <see cref="DeckCardFacts.Name"/> is the Oracle card's stored name. Every entry's
/// Oracle card must have facts, and each print anchor must keep the stored <c>price_usd</c>
/// scale (<c>2.50</c>, not <c>2.5</c>).
/// </para>
/// </summary>
internal static class DeckReportCalculator
{
    private const string SixPlus = "6+";

    private static readonly IReadOnlyList<string> CurveLabels = ["0", "1", "2", "3", "4", "5", SixPlus];

    private static readonly IReadOnlyList<(string Symbol, string Label)> ColorRows =
    [
        ("W", "White"),
        ("U", "Blue"),
        ("B", "Black"),
        ("R", "Red"),
        ("G", "Green"),
        ("C", "Colorless")
    ];

    private static readonly IReadOnlyList<string> KnownColors = ["W", "U", "B", "R", "G"];

    private static readonly IReadOnlyList<string> Colorless = ["C"];

    /// <summary>Phoenix's <c>~U[0001-01-01 00:00:00Z]</c> fallback for an entry without <c>inserted_at</c>.</summary>
    private static readonly DateTimeOffset MissingInsertedAt = new(1, 1, 1, 0, 0, 0, TimeSpan.Zero);

    /// <summary>Builds the report.</summary>
    public static DeckReport Build(DeckReportInput input)
    {
        ArgumentNullException.ThrowIfNull(input);

        var ownershipKnown = input.OwnedCopies is not null;
        var entryReports = new List<DeckEntryReport>(input.Entries.Count);

        // Phoenix groups by Oracle card, orders the groups by lowercased name then Oracle
        // identifier, and flat-maps each group's allocation before the final (stable) sort.
        var groups = input.Entries
            .GroupBy(static entry => entry.OracleCardId)
            .Select(group => (OracleCardId: group.Key, Name: SortName(Facts(input, group.Key)), Entries: group.ToList()))
            .OrderBy(static group => group.Name, ElixirCaseMapping.BinaryComparer)
            .ThenBy(static group => UuidText(group.OracleCardId), StringComparer.Ordinal);

        foreach (var (oracleCardId, _, entries) in groups)
        {
            var facts = Facts(input, oracleCardId);
            input.FeaturedPrints.TryGetValue(oracleCardId, out var featured);
            long remaining = 0;
            if (input.OwnedCopies is { } owned && owned.TryGetValue(oracleCardId, out var copies))
            {
                remaining = Math.Max(copies, 0);
            }

            foreach (var entry in entries.OrderBy(static entry => entry, AllocationOrder.Instance))
            {
                entryReports.Add(BuildEntry(input, entry, facts, featured, ownershipKnown ? remaining : null));
                remaining = Math.Max(remaining - entry.Quantity, 0);
            }
        }

        var sorted = entryReports
            .Select(report => (Report: report, Name: SortName(Facts(input, report.Entry.OracleCardId))))
            .OrderBy(static pair => pair, DisplayOrder.Instance)
            .Select(static pair => pair.Report)
            .ToList();

        return Aggregate(input.Format, sorted, ownershipKnown);
    }

    private static DeckEntryReport BuildEntry(
        DeckReportInput input,
        DeckReportEntry entry,
        DeckCardFacts facts,
        DeckPrintAnchor? featured,
        long? remaining)
    {
        var display = entry.CatalogPrintId is { } printId && input.ExactPrints.TryGetValue(printId, out var exact)
            ? exact
            : featured;
        var required = Math.Max(entry.Quantity, 0);
        int? owned = remaining is { } left ? (int)Math.Min(required, Math.Max(left, 0)) : null;
        int? missing = owned is { } ownedCount ? Math.Max(required - ownedCount, 0) : null;
        var unit = display?.PriceUsd;
        var manaValue = NormalizeManaValue(facts.ManaValue);
        var status = LegalityStatus(facts.Legalities, input.Format);

        return new DeckEntryReport(
            entry,
            display?.PrintId,
            required,
            owned,
            missing,
            unit,
            ExtendedValue(unit, owned),
            ExtendedValue(unit, missing),
            manaValue,
            CurveBucket(manaValue),
            NormalizeColorIdentity(facts.ColorIdentity),
            status,
            DeckLegalityStatuses.Label(status));
    }

    private static DeckReport Aggregate(string format, List<DeckEntryReport> entries, bool ownershipKnown)
    {
        long required = 0, owned = 0, missing = 0, ownedWithoutPrice = 0, missingWithoutPrice = 0;
        long curveUnavailable = 0, colorUnavailable = 0;
        decimal currentValue = 0m, missingValue = 0m;
        var unpricedEntries = 0;
        var curve = CurveLabels.ToDictionary(static label => label, static _ => 0L, StringComparer.Ordinal);
        var colors = ColorRows.ToDictionary(static row => row.Symbol, static _ => 0L, StringComparer.Ordinal);
        var legality = DeckLegalityStatuses.Order.ToDictionary(static status => status, static _ => 0L, StringComparer.Ordinal);

        foreach (var entry in entries)
        {
            required += entry.RequiredQuantity;
            owned += entry.OwnedQuantity ?? 0;
            missing += entry.MissingQuantity ?? 0;
            currentValue += entry.OwnedValueUsd ?? 0m;
            missingValue += entry.MissingValueUsd ?? 0m;

            if (entry.UnitPriceUsd is null)
            {
                ownedWithoutPrice += entry.OwnedQuantity ?? 0;
                missingWithoutPrice += entry.MissingQuantity ?? 0;
                unpricedEntries++;
            }

            if (entry.CurveBucket is { } bucket)
            {
                curve[bucket] += entry.RequiredQuantity;
            }
            else
            {
                curveUnavailable += entry.RequiredQuantity;
            }

            if (entry.ColorIdentity.Count == 0)
            {
                colorUnavailable += entry.RequiredQuantity;
            }
            else
            {
                foreach (var color in entry.ColorIdentity)
                {
                    colors[color] += entry.RequiredQuantity;
                }
            }

            legality[entry.FormatLegalityStatus] += entry.RequiredQuantity;
        }

        return new DeckReport(
            entries,
            required,
            ownershipKnown ? owned : null,
            ownershipKnown ? missing : null,
            ownershipKnown ? currentValue : null,
            ownershipKnown ? missingValue : null,
            ownershipKnown ? ownedWithoutPrice : null,
            ownershipKnown ? missingWithoutPrice : null,
            unpricedEntries,
            [.. CurveLabels.Select(label => new DeckCurveBucket(label, curve[label]))],
            curveUnavailable,
            [.. ColorRows.Select(row => new DeckColorTotal(row.Symbol, row.Label, colors[row.Symbol]))],
            colorUnavailable,
            new DeckLegalitySummary(
                format,
                FormatLabel(format),
                [.. DeckLegalityStatuses.Order.Select(status => new DeckLegalityRow(status, DeckLegalityStatuses.Label(status), legality[status]))]));
    }

    /// <summary>
    /// Phoenix's <c>format_label/1</c>: <c>oathbreaker</c> is <c>Oathbreaker</c>; any other
    /// format has underscores replaced by spaces and is then <c>String.capitalize/1</c>d.
    /// </summary>
    public static string FormatLabel(string format)
    {
        ArgumentNullException.ThrowIfNull(format);

        return format == "oathbreaker"
            ? "Oathbreaker"
            : ElixirCaseMapping.Capitalize(format.Replace('_', ' '));
    }

    /// <summary>
    /// Phoenix's <c>normalize_mana_value/1</c>: a nonnegative number truncated toward zero, or
    /// null. A value beyond <see cref="long"/> saturates, which keeps its <c>6+</c> bucket.
    /// </summary>
    public static long? NormalizeManaValue(decimal? value)
    {
        if (value is not { } number || number < 0m)
        {
            return null;
        }

        var truncated = decimal.Truncate(number);
        return truncated > long.MaxValue ? long.MaxValue : (long)truncated;
    }

    /// <summary>Phoenix's <c>curve_bucket/1</c>.</summary>
    public static string? CurveBucket(long? manaValue) => manaValue switch
    {
        null => null,
        >= 6 => SixPlus,
        { } value => value.ToString(CultureInfo.InvariantCulture)
    };

    /// <summary>
    /// Phoenix's <c>normalize_color_identity/1</c>: an empty list is <c>["C"]</c>; otherwise the
    /// known colors, each once, in order; a list without one, or null, is empty (unavailable).
    /// </summary>
    public static IReadOnlyList<string> NormalizeColorIdentity(IReadOnlyList<string>? colors)
    {
        if (colors is null)
        {
            return [];
        }

        if (colors.Count == 0)
        {
            return Colorless;
        }

        var normalized = new List<string>(colors.Count);
        foreach (var color in colors)
        {
            if (color is not null && KnownColors.Contains(color, StringComparer.Ordinal) && !normalized.Contains(color, StringComparer.Ordinal))
            {
                normalized.Add(color);
            }
        }

        return normalized;
    }

    /// <summary>Phoenix's <c>legality_status/2</c> over the card's legalities.</summary>
    public static string LegalityStatus(IReadOnlyDictionary<string, string>? legalities, string format)
    {
        if (legalities is null || !legalities.TryGetValue(format, out var status))
        {
            return DeckLegalityStatuses.Unavailable;
        }

        return status switch
        {
            DeckLegalityStatuses.Legal or DeckLegalityStatuses.NotLegal or DeckLegalityStatuses.Restricted or DeckLegalityStatuses.Banned => status,
            _ => DeckLegalityStatuses.Unavailable
        };
    }

    /// <summary>
    /// Erlang term order of two <c>DateTime</c> structs with the same calendar and zone, as
    /// Phoenix's <c>Enum.sort_by/2</c> compares <c>inserted_at</c>: map values in key order,
    /// so day, hour, microsecond, minute, month, second, then year. A missing value is
    /// <c>0001-01-01T00:00:00Z</c>.
    /// </summary>
    public static int CompareInsertedAt(DateTimeOffset? left, DateTimeOffset? right)
    {
        var x = (left ?? MissingInsertedAt).UtcDateTime;
        var y = (right ?? MissingInsertedAt).UtcDateTime;

        var compared = x.Day.CompareTo(y.Day);
        if (compared == 0)
        {
            compared = x.Hour.CompareTo(y.Hour);
        }

        if (compared == 0)
        {
            compared = Microsecond(x).CompareTo(Microsecond(y));
        }

        if (compared == 0)
        {
            compared = x.Minute.CompareTo(y.Minute);
        }

        if (compared == 0)
        {
            compared = x.Month.CompareTo(y.Month);
        }

        if (compared == 0)
        {
            compared = x.Second.CompareTo(y.Second);
        }

        return compared != 0 ? compared : x.Year.CompareTo(y.Year);
    }

    private static long Microsecond(DateTime value) => value.Ticks % TimeSpan.TicksPerSecond / TimeSpan.TicksPerMicrosecond;

    private static decimal? ExtendedValue(decimal? unit, int? quantity) => unit switch
    {
        null => null,
        { } price when quantity is > 0 => price * quantity.Value,
        _ when quantity is null => null,
        _ => 0m
    };

    private static DeckCardFacts Facts(DeckReportInput input, Guid oracleCardId) =>
        input.Cards.TryGetValue(oracleCardId, out var facts)
            ? facts
            : throw new ArgumentException($"The report input has no card facts for Oracle card {oracleCardId}.", nameof(input));

    private static string SortName(DeckCardFacts facts) => ElixirCaseMapping.Downcase(facts.Name ?? string.Empty);

    private static string UuidText(Guid id) => id.ToString("D", CultureInfo.InvariantCulture);

    private static int SectionPriority(DeckSection section) => section switch
    {
        DeckSection.Mainboard => 0,
        DeckSection.Sideboard => 1,
        DeckSection.Maybeboard => 2,
        _ => 99
    };

    /// <summary>Phoenix's <c>entry_priority_sort_key/1</c>: section, <c>inserted_at</c>, identifier.</summary>
    private sealed class AllocationOrder : IComparer<DeckReportEntry>
    {
        public static AllocationOrder Instance { get; } = new();

        public int Compare(DeckReportEntry? x, DeckReportEntry? y)
        {
            ArgumentNullException.ThrowIfNull(x);
            ArgumentNullException.ThrowIfNull(y);

            var compared = SectionPriority(x.Section).CompareTo(SectionPriority(y.Section));
            if (compared == 0)
            {
                compared = CompareInsertedAt(x.InsertedAt, y.InsertedAt);
            }

            return compared != 0 ? compared : string.CompareOrdinal(UuidText(x.Id), UuidText(y.Id));
        }
    }

    /// <summary>Phoenix's <c>entry_sort_key/1</c>: section, lowercased name, <c>inserted_at</c>, identifier.</summary>
    private sealed class DisplayOrder : IComparer<(DeckEntryReport Report, string Name)>
    {
        public static DisplayOrder Instance { get; } = new();

        public int Compare((DeckEntryReport Report, string Name) x, (DeckEntryReport Report, string Name) y)
        {
            var compared = SectionPriority(x.Report.Entry.Section).CompareTo(SectionPriority(y.Report.Entry.Section));
            if (compared == 0)
            {
                compared = ElixirCaseMapping.CompareBinary(x.Name, y.Name);
            }

            if (compared == 0)
            {
                compared = CompareInsertedAt(x.Report.Entry.InsertedAt, y.Report.Entry.InsertedAt);
            }

            return compared != 0 ? compared : string.CompareOrdinal(UuidText(x.Report.Entry.Id), UuidText(y.Report.Entry.Id));
        }
    }
}
