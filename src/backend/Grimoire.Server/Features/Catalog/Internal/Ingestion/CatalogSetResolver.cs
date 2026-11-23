using System.Text.Json;
using Grimoire.Server.Features.Catalog.Internal.Rules;
using Grimoire.Server.Features.Catalog.Internal.Scryfall;

namespace Grimoire.Server.Features.Catalog.Internal.Ingestion;

/// <summary>
/// One resolved set, with the fields of a <c>catalog_sets</c> row other than
/// <c>catalog_import_id</c> and the timestamps (Phoenix <c>catalog_set_row/3</c>).
/// </summary>
/// <param name="Code">The uppercase set code. <see langword="null"/> when the row has none; upserting it fails the import, as in Phoenix.</param>
internal sealed record ResolvedCatalogSet(
    string? Code,
    Guid? ScryfallId,
    string? Name,
    string? SetType,
    DateOnly? ReleasedAt,
    string? ParentSetCode,
    string? IconSvgUri,
    string? SearchUri,
    int? CardCount,
    bool Digital,
    string? StandardReleaseRootCode,
    bool IsMainlineStandardRelease,
    bool IsStandardReleaseMember);

/// <summary>
/// The resolved sets of one import, keyed by code. As in Phoenix's map, a repeated code
/// keeps its last row, and a row without a code is kept under the <see langword="null"/> key.
/// </summary>
internal sealed class CatalogResolvedSets
{
    private readonly Dictionary<string, ResolvedCatalogSet> _byCode;
    private readonly ResolvedCatalogSet? _withoutCode;

    public CatalogResolvedSets(Dictionary<string, ResolvedCatalogSet> byCode, ResolvedCatalogSet? withoutCode)
    {
        _byCode = byCode;
        _withoutCode = withoutCode;
    }

    public static CatalogResolvedSets Empty { get; } = new(new Dictionary<string, ResolvedCatalogSet>(StringComparer.Ordinal), null);

    /// <summary>Phoenix <c>map_size(resolved_sets)</c>, the audit's <c>set_count</c>.</summary>
    public int Count => _byCode.Count + (_withoutCode is null ? 0 : 1);

    /// <summary>Every row to upsert, ordered by code in binary order, a code-less row first.</summary>
    public IReadOnlyList<ResolvedCatalogSet> Rows =>
    [
        .. _withoutCode is null ? [] : new[] { _withoutCode },
        .. _byCode.Values.OrderBy(static set => set.Code!, CatalogText.BinaryComparer)
    ];

    public ResolvedCatalogSet? Find(string? code)
    {
        return code is null ? _withoutCode : _byCode.GetValueOrDefault(code);
    }
}

/// <summary>
/// Loads and resolves Scryfall set rows, ported from Phoenix
/// <c>Grimoire.Catalog.SetFamily</c>: each set's Standard release root is the nearest
/// <c>core</c> or <c>expansion</c> set reached through <c>parent_set_code</c>, with a
/// visited set that stops cycles.
/// </summary>
internal static class CatalogSetResolver
{
    private static readonly HashSet<string> MainlineSetTypes = new(["core", "expansion"], StringComparer.Ordinal);

    /// <summary>
    /// <c>load_set_rows!/1</c> then <c>resolve/1</c>. The document may be the raw
    /// <c>/sets</c> object or its <c>data</c> array; any other JSON value has no rows.
    /// </summary>
    public static CatalogResolvedSets Load(ReadOnlyMemory<byte> utf8Json)
    {
        JsonDocument document;
        try
        {
            document = JsonDocument.Parse(utf8Json, new JsonDocumentOptions { MaxDepth = 256 });
        }
        catch (JsonException exception)
        {
            throw new CatalogSourceFormatException("The set source is not valid JSON.", exception);
        }

        using (document)
        {
            if (!ScryfallRows.TryGetRows(document.RootElement, out var rows))
            {
                return CatalogResolvedSets.Empty;
            }

            return Resolve([.. rows.EnumerateArray().Select(static (row, index) => NormalizeRow(row, index))]);
        }
    }

    /// <summary><c>resolve/1</c> over already normalized rows.</summary>
    public static CatalogResolvedSets Resolve(IReadOnlyList<NormalizedCatalogSet> rows)
    {
        ArgumentNullException.ThrowIfNull(rows);

        // rows_by_code: a repeated code keeps its last row. A code-less row is never a parent.
        var rowsByCode = new Dictionary<string, NormalizedCatalogSet>(StringComparer.Ordinal);
        foreach (var row in rows)
        {
            if (row.Code is not null)
            {
                rowsByCode[row.Code] = row;
            }
        }

        var resolved = new Dictionary<string, ResolvedCatalogSet>(StringComparer.Ordinal);
        ResolvedCatalogSet? resolvedWithoutCode = null;
        foreach (var row in rows)
        {
            var root = StandardReleaseRootCode(row.Code, rowsByCode);
            var set = new ResolvedCatalogSet(
                row.Code,
                row.ScryfallId,
                row.Name,
                row.SetType,
                row.ReleasedAt,
                row.ParentSetCode,
                row.IconSvgUri,
                row.SearchUri,
                row.CardCount,
                row.Digital,
                root,
                row.SetType is not null && MainlineSetTypes.Contains(row.SetType),
                root is not null);
            if (row.Code is null)
            {
                resolvedWithoutCode = set;
            }
            else
            {
                resolved[row.Code] = set;
            }
        }

        return new CatalogResolvedSets(resolved, resolvedWithoutCode);
    }

    /// <summary>
    /// Phoenix <c>normalize_set_row/1</c>. A field Phoenix would have stored but its
    /// column cannot hold (a non-string name, a non-integer card count, a malformed id)
    /// is a format error, as Phoenix's insert failed and rolled the import back.
    /// </summary>
    public static NormalizedCatalogSet NormalizeRow(JsonElement row, int index)
    {
        if (row.ValueKind != JsonValueKind.Object)
        {
            throw new CatalogSourceFormatException($"Set row {index} is not a JSON object.");
        }

        var payload = new ProviderPayload(row);
        var code = NormalizeCode(payload.Get("code"));
        var name = payload.GetTruthy("name") is { } nameValue
            ? StringColumn(nameValue, index, "name")
            : code;

        return new NormalizedCatalogSet(
            code,
            UuidColumn(payload.Get("id"), index, "id"),
            name,
            OptionalString(payload, index, "set_type"),
            DateColumn(payload.Get("released_at"), index, "released_at"),
            NormalizeCode(payload.Get("parent_set_code")),
            OptionalString(payload, index, "icon_svg_uri"),
            OptionalString(payload, index, "search_uri"),
            IntegerColumn(payload.Get("card_count"), index, "card_count"),
            BooleanColumn(payload.GetTruthy("digital"), index, "digital"));
    }

    /// <summary><c>normalize_code/1</c>: a string is uppercased; anything else is <see langword="null"/>.</summary>
    public static string? NormalizeCode(JsonElement? value)
    {
        return value is { ValueKind: JsonValueKind.String } text ? CatalogText.Upcase(text.GetString()!) : null;
    }

    private static string? StandardReleaseRootCode(string? code, Dictionary<string, NormalizedCatalogSet> rowsByCode)
    {
        var seen = new HashSet<string>(StringComparer.Ordinal);
        while (code is not null)
        {
            if (!seen.Add(code) || !rowsByCode.TryGetValue(code, out var row))
            {
                return null;
            }

            if (row.SetType is not null && MainlineSetTypes.Contains(row.SetType))
            {
                return code;
            }

            code = row.ParentSetCode;
        }

        return null;
    }

    private static string? OptionalString(ProviderPayload payload, int index, string field)
    {
        return payload.Get(field) is { } value ? NullableStringColumn(value, index, field) : null;
    }

    private static string? NullableStringColumn(JsonElement value, int index, string field)
    {
        return value.ValueKind == JsonValueKind.Null ? null : StringColumn(value, index, field);
    }

    private static string StringColumn(JsonElement value, int index, string field)
    {
        return value.ValueKind == JsonValueKind.String
            ? value.GetString()!
            : throw new CatalogSourceFormatException($"Set row {index} field {field} is not a string.");
    }

    private static Guid? UuidColumn(JsonElement? value, int index, string field)
    {
        if (value is null || value.Value.ValueKind == JsonValueKind.Null)
        {
            return null;
        }

        return value.Value.ValueKind == JsonValueKind.String &&
               Guid.TryParseExact(value.Value.GetString(), "D", out var id)
            ? id
            : throw new CatalogSourceFormatException($"Set row {index} field {field} is not a UUID.");
    }

    private static DateOnly? DateColumn(JsonElement? value, int index, string field)
    {
        return value switch
        {
            null or { ValueKind: JsonValueKind.Null } => null,
            { ValueKind: JsonValueKind.String } text => CatalogDateTimeText.ParseDate(text.GetString()),
            _ => throw new CatalogSourceFormatException($"Set row {index} field {field} is not a date string.")
        };
    }

    private static int? IntegerColumn(JsonElement? value, int index, string field)
    {
        return value switch
        {
            null or { ValueKind: JsonValueKind.Null } => null,
            { ValueKind: JsonValueKind.Number } number when number.TryGetInt32(out var parsed) => parsed,
            _ => throw new CatalogSourceFormatException($"Set row {index} field {field} is not an integer.")
        };
    }

    private static bool BooleanColumn(JsonElement? truthy, int index, string field)
    {
        return truthy switch
        {
            null => false,
            { ValueKind: JsonValueKind.True } => true,
            _ => throw new CatalogSourceFormatException($"Set row {index} field {field} is not a boolean.")
        };
    }
}

/// <summary>A set row after Phoenix <c>normalize_set_row/1</c>, before family resolution.</summary>
internal sealed record NormalizedCatalogSet(
    string? Code,
    Guid? ScryfallId,
    string? Name,
    string? SetType,
    DateOnly? ReleasedAt,
    string? ParentSetCode,
    string? IconSvgUri,
    string? SearchUri,
    int? CardCount,
    bool Digital);
