namespace Grimoire.Server.Features.Collection.Internal.Import.ManaBox;

/// <summary>
/// The columns of a ManaBox export the import reads, found by header name (trimmed,
/// case-insensitive), never by position. Each required column's index is set; an optional
/// column's index is null when the header lacks it. Other columns are ignored.
/// </summary>
internal sealed record ManaBoxHeader(
    int FieldCount,
    int Name,
    int SetCode,
    int CollectorNumber,
    int Quantity,
    int Foil,
    int ScryfallId,
    int? Condition,
    int? Language,
    int? Misprint,
    int? Altered,
    int? Signed,
    int? Proxy)
{
    public const string NameColumn = "Name";
    public const string SetCodeColumn = "Set code";
    public const string CollectorNumberColumn = "Collector number";
    public const string QuantityColumn = "Quantity";
    public const string FoilColumn = "Foil";
    public const string ScryfallIdColumn = "Scryfall ID";
    public const string ConditionColumn = "Condition";
    public const string LanguageColumn = "Language";
    public const string MisprintColumn = "Misprint";
    public const string AlteredColumn = "Altered";
    public const string SignedColumn = "Signed";
    public const string ProxyColumn = "Proxy";

    /// <summary>The required columns, in the order an unsupported header names them.</summary>
    public static readonly IReadOnlyList<string> RequiredColumns =
        [NameColumn, SetCodeColumn, CollectorNumberColumn, QuantityColumn, FoilColumn, ScryfallIdColumn];

    /// <summary>The flag columns whose <c>true</c> value is warned about, in this order.</summary>
    public static readonly IReadOnlyList<string> FlagColumns = [MisprintColumn, AlteredColumn, SignedColumn, ProxyColumn];

    /// <summary>The flag columns' indexes, paired with their names, in <see cref="FlagColumns"/> order.</summary>
    public IEnumerable<(string Column, int Index)> PresentFlags()
    {
        foreach (var (column, index) in new[] { (MisprintColumn, Misprint), (AlteredColumn, Altered), (SignedColumn, Signed), (ProxyColumn, Proxy) })
        {
            if (index is { } present)
            {
                yield return (column, present);
            }
        }
    }

    /// <summary>
    /// Recognizes a header record. A required column that is missing or appears more than once
    /// makes the header unsupported; a repeated optional column uses its first occurrence.
    /// </summary>
    public static ManaBoxHeaderRecognition Recognize(IReadOnlyList<string> fields)
    {
        ArgumentNullException.ThrowIfNull(fields);
        var positions = new Dictionary<string, List<int>>(StringComparer.OrdinalIgnoreCase);
        for (var index = 0; index < fields.Count; index++)
        {
            var name = fields[index].Trim();
            if (!positions.TryGetValue(name, out var found))
            {
                positions[name] = found = [];
            }

            found.Add(index);
        }

        var missing = RequiredColumns.Where(column => !positions.ContainsKey(column)).ToList();
        var duplicated = RequiredColumns.Where(column => positions.TryGetValue(column, out var found) && found.Count > 1).ToList();
        if (missing.Count > 0 || duplicated.Count > 0)
        {
            return new ManaBoxHeaderRecognition.Unsupported(missing, duplicated);
        }

        int Required(string column) => positions[column][0];
        int? Optional(string column) => positions.TryGetValue(column, out var found) ? found[0] : null;

        return new ManaBoxHeaderRecognition.Supported(new ManaBoxHeader(
            fields.Count,
            Required(NameColumn),
            Required(SetCodeColumn),
            Required(CollectorNumberColumn),
            Required(QuantityColumn),
            Required(FoilColumn),
            Required(ScryfallIdColumn),
            Optional(ConditionColumn),
            Optional(LanguageColumn),
            Optional(MisprintColumn),
            Optional(AlteredColumn),
            Optional(SignedColumn),
            Optional(ProxyColumn)));
    }
}

/// <summary>A recognized ManaBox header, or the required columns it lacks or repeats.</summary>
internal abstract record ManaBoxHeaderRecognition
{
    private ManaBoxHeaderRecognition()
    {
    }

    public sealed record Supported(ManaBoxHeader Header) : ManaBoxHeaderRecognition;

    public sealed record Unsupported(IReadOnlyList<string> Missing, IReadOnlyList<string> Duplicated) : ManaBoxHeaderRecognition;
}
