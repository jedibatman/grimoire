using Grimoire.Server.Features.Collection.Internal.Import.Csv;
using Grimoire.Server.Features.Collection.Internal.Rules;

namespace Grimoire.Server.Features.Collection.Internal.Import.ManaBox;

/// <summary>
/// One data record mapped to collection values, before catalog resolution. The source fields
/// are the record's own values at the header's positions (empty past the record's last field),
/// shown so a skipped row can be recognized; a <c>malformed_row</c> record's may be shifted.
/// <paramref name="ErrorCode"/> is the first mapping error (<c>malformed_row</c>,
/// <c>invalid_quantity</c>, <c>invalid_finish</c>, <c>invalid_condition</c>), and a value
/// that did not map is null. <paramref name="Warnings"/> holds the unrecorded-language and
/// unrecorded-attribute warnings of a record with no mapping error.
/// </summary>
internal sealed record ManaBoxMappedRow(
    int LineNumber,
    string Name,
    string SetCode,
    string CollectorNumber,
    string ScryfallId,
    string? ErrorCode,
    int? Copies,
    string? Finish,
    string? Condition,
    IReadOnlyList<CollectionImportIssue> Warnings);

/// <summary>
/// Maps a ManaBox data record's quantity, finish, condition, language, and flags to collection
/// values (design Decision 5). Values compare trimmed and case-insensitively.
/// </summary>
internal static class ManaBoxFieldMapping
{
    /// <summary>
    /// ManaBox's Cardmarket grades mapped to the collection's US grades by scale: Cardmarket
    /// grades are stricter than their US namesakes, so most land one grade lower.
    /// </summary>
    private static readonly IReadOnlyDictionary<string, string> Conditions =
        new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            ["mint"] = "mint",
            ["near_mint"] = "near_mint",
            ["excellent"] = "light_played",
            ["good"] = "moderately_played",
            ["light_played"] = "heavily_played",
            ["played"] = "damaged",
            ["poor"] = "damaged"
        };

    private static readonly IReadOnlyDictionary<string, string> Finishes =
        new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            [string.Empty] = CollectionTokens.Nonfoil,
            ["normal"] = CollectionTokens.Nonfoil,
            ["foil"] = CollectionTokens.Foil,
            ["etched"] = CollectionTokens.Etched
        };

    public static ManaBoxMappedRow Map(ManaBoxHeader header, CollectionCsvRecord record)
    {
        ArgumentNullException.ThrowIfNull(header);
        ArgumentNullException.ThrowIfNull(record);

        var fields = record.Fields;
        string Field(int index) => index < fields.Count ? fields[index] : string.Empty;
        string? Optional(int? index) => index is { } present ? Field(present).Trim() : null;

        var name = Field(header.Name);
        var setCode = Field(header.SetCode);
        var collectorNumber = Field(header.CollectorNumber);
        var scryfallId = Field(header.ScryfallId);

        ManaBoxMappedRow Row(string? error, int? copies, string? finish, string? condition, IReadOnlyList<CollectionImportIssue> warnings) =>
            new(record.LineNumber, name, setCode, collectorNumber, scryfallId, error, copies, finish, condition, warnings);

        if (fields.Count != header.FieldCount)
        {
            return Row(CollectionImportIssues.MalformedRow, null, null, null, []);
        }

        var copies = Quantity(Field(header.Quantity));
        var finish = Finishes.GetValueOrDefault(Field(header.Foil).Trim());
        var conditionValue = Optional(header.Condition) ?? string.Empty;
        var condition = conditionValue.Length == 0 ? CollectionTokens.NearMint : Conditions.GetValueOrDefault(conditionValue);

        var error = copies is null ? CollectionImportIssues.InvalidQuantity
            : finish is null ? CollectionImportIssues.InvalidFinish
            : condition is null ? CollectionImportIssues.InvalidCondition
            : null;
        if (error is not null)
        {
            return Row(error, copies, finish, condition, []);
        }

        var warnings = new List<CollectionImportIssue>(2);
        var language = Optional(header.Language) ?? string.Empty;
        if (language.Length > 0 && !language.Equals("en", StringComparison.OrdinalIgnoreCase))
        {
            warnings.Add(CollectionImportIssues.RowWarning(
                CollectionImportIssues.LanguageNotRecorded,
                record.LineNumber,
                CollectionImportIssues.Details(("language", language))));
        }

        var flagged = header.PresentFlags()
            .Where(flag => Field(flag.Index).Trim().Equals("true", StringComparison.OrdinalIgnoreCase))
            .Select(static flag => flag.Column)
            .ToList();
        if (flagged.Count > 0)
        {
            warnings.Add(CollectionImportIssues.RowWarning(
                CollectionImportIssues.AttributeNotRecorded,
                record.LineNumber,
                CollectionImportIssues.Details(("attributes", string.Join(", ", flagged)))));
        }

        return Row(null, copies, finish, condition, warnings);
    }

    /// <summary>A trimmed string of ASCII digits from 1 to 5,000, or null.</summary>
    private static int? Quantity(string raw)
    {
        var value = raw.Trim();
        if (value.Length == 0)
        {
            return null;
        }

        var quantity = 0;
        foreach (var character in value)
        {
            if (character is < '0' or > '9')
            {
                return null;
            }

            quantity = (quantity * 10) + (character - '0');
            if (quantity > CollectionChangesetProductRule.MaximumQuantity)
            {
                return null;
            }
        }

        return quantity >= 1 ? quantity : null;
    }
}
