using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace Grimoire.Server.Features.Playtesting.Internal.Commands;

/// <summary>One entry of a <c>banlist-snapshot-v1</c> file, as supplied.</summary>
internal sealed record BanlistFileEntry(string SourceName, string RestrictionKind, string? ConditionText, string? Category);

/// <summary>
/// A validated <c>banlist-snapshot-v1</c> file with its defaults applied and its source
/// fingerprint computed.
/// </summary>
internal sealed record BanlistSnapshotFile(
    string Format,
    string SourceKind,
    string SourceUri,
    string? SourceVersion,
    DateOnly? EffectiveDate,
    IReadOnlyList<BanlistFileEntry> Entries,
    string Fingerprint)
{
    /// <summary>The snapshot's stored <c>source_version</c>: the given version, or the fingerprint.</summary>
    public string StoredSourceVersion => SourceVersion ?? Fingerprint;

    /// <summary>Card names, the URI, and the version are never printed, even when the record is.</summary>
    public override string ToString() => nameof(BanlistSnapshotFile);
}

/// <summary>
/// Reads the <c>banlist-snapshot-v1</c> JSON format:
/// <code>
/// {
///   "format": "commander",
///   "sourceKind": "url" | "file" | "manual",       (optional, default "manual")
///   "sourceUri": "...",                            (optional, default "manual")
///   "sourceVersion": "...",                        (optional, default the fingerprint)
///   "effectiveDate": "yyyy-mm-dd",                 (optional)
///   "sourceBody": "...",                           (optional, fingerprint only, never stored)
///   "entries": [
///     { "sourceName": "...", "restrictionKind": "banned", "conditionText": "...", "category": "..." }
///   ]
/// }
/// </code>
/// Only these members are accepted, each at most once; an optional member may be
/// <see langword="null"/>, which means absent. <c>restrictionKind</c> defaults to
/// <c>banned</c>.
/// <para>
/// The fingerprint is the lowercase hex SHA-256 of canonical UTF-8 JSON of exactly
/// <c>source_version</c> (the empty string when absent), <c>effective_date</c>
/// (<c>yyyy-mm-dd</c> or null), <c>source_body</c> (or null), and <c>entries</c> as supplied,
/// in file order. Canonical JSON sorts every object's members by UTF-16 code unit, writes no
/// insignificant whitespace, writes every character literally except <c>"</c>, <c>\</c>, and
/// control characters (<c>\b</c>, <c>\t</c>, <c>\n</c>, <c>\f</c>, <c>\r</c>, else
/// <c>\u00xx</c>), so neither member order nor escape spelling in the file changes it. The
/// format, source kind, and source URI are not inputs.
/// </para>
/// </summary>
internal static class BanlistSnapshotFileReader
{
    public const string FormatName = "banlist-snapshot-v1";
    public const string DefaultSource = "manual";
    public const string DefaultRestrictionKind = "banned";
    public const string CategoryRestrictionKind = "category";

    /// <summary>The longest stored short text (<c>character varying(255)</c>).</summary>
    public const int MaxShortText = 255;

    public static readonly IReadOnlyList<string> SourceKinds = ["url", "file", DefaultSource];

    public static readonly IReadOnlyList<string> RestrictionKinds =
        [DefaultRestrictionKind, "restricted", "companion_only", CategoryRestrictionKind, "unsupported_mechanic"];

    private static readonly string[] SnapshotMembers =
        ["format", "sourceKind", "sourceUri", "sourceVersion", "effectiveDate", "sourceBody", "entries"];

    private static readonly string[] EntryMembers = ["sourceName", "restrictionKind", "conditionText", "category"];

    private static readonly JsonDocumentOptions DocumentOptions = new()
    {
        AllowTrailingCommas = false,
        CommentHandling = JsonCommentHandling.Disallow,
        MaxDepth = 8
    };

    /// <summary>
    /// The validated file, or the reason it is invalid. The reason names a member and an entry
    /// position, never a value.
    /// </summary>
    public static bool TryRead(byte[] bytes, out BanlistSnapshotFile? file, out string error)
    {
        ArgumentNullException.ThrowIfNull(bytes);

        file = null;
        ReadOnlyMemory<byte> json = bytes;
        if (json.Span.StartsWith(Encoding.UTF8.Preamble))
        {
            json = json[Encoding.UTF8.Preamble.Length..];
        }

        JsonDocument document;
        try
        {
            document = JsonDocument.Parse(json, DocumentOptions);
        }
        catch (JsonException)
        {
            error = $"the file is not valid JSON in the {FormatName} format";
            return false;
        }

        using (document)
        {
            try
            {
                return TryRead(document.RootElement, out file, out error);
            }
            catch (InvalidOperationException)
            {
                // A string escape that is not valid UTF-16, such as an unpaired surrogate.
                file = null;
                error = $"the file is not valid JSON in the {FormatName} format";
                return false;
            }
        }
    }

    private static bool TryRead(JsonElement root, out BanlistSnapshotFile? file, out string error)
    {
        file = null;
        if (!TryMembers(root, SnapshotMembers, "the document", out var members, out error))
        {
            return false;
        }

        if (!TryRequiredText(members, "format", MaxShortText, out var format, out error) ||
            !TryOptionalText(members, "sourceKind", MaxShortText, out var sourceKind, out error) ||
            !TryOptionalText(members, "sourceUri", null, out var sourceUri, out error) ||
            !TryOptionalText(members, "sourceVersion", MaxShortText, out var sourceVersion, out error) ||
            !TryOptionalText(members, "effectiveDate", null, out var effectiveDateText, out error) ||
            !TryOptionalText(members, "sourceBody", null, out var sourceBody, out error))
        {
            return false;
        }

        if (sourceKind is not null && !SourceKinds.Contains(sourceKind, StringComparer.Ordinal))
        {
            error = $"sourceKind must be one of {string.Join(", ", SourceKinds)}";
            return false;
        }

        if (sourceUri is not null && string.IsNullOrWhiteSpace(sourceUri))
        {
            error = "sourceUri must not be blank";
            return false;
        }

        if (sourceVersion is not null && string.IsNullOrWhiteSpace(sourceVersion))
        {
            error = "sourceVersion must not be blank";
            return false;
        }

        DateOnly? effectiveDate = null;
        if (effectiveDateText is not null)
        {
            if (!PlaytestIngestText.TryParseDate(effectiveDateText, out var date))
            {
                error = "effectiveDate must be a date as yyyy-mm-dd";
                return false;
            }

            effectiveDate = date;
        }

        if (!members.TryGetValue("entries", out var entriesElement) || entriesElement.ValueKind != JsonValueKind.Array)
        {
            error = "entries must be an array";
            return false;
        }

        var entries = new List<BanlistFileEntry>(entriesElement.GetArrayLength());
        var position = 0;
        foreach (var element in entriesElement.EnumerateArray())
        {
            var label = $"entries[{position.ToString(CultureInfo.InvariantCulture)}]";
            if (!TryMembers(element, EntryMembers, label, out var entryMembers, out error) ||
                !TryRequiredText(entryMembers, "sourceName", null, out var sourceName, out error, label) ||
                !TryOptionalText(entryMembers, "restrictionKind", MaxShortText, out var restrictionKind, out error, label) ||
                !TryOptionalText(entryMembers, "conditionText", null, out var conditionText, out error, label) ||
                !TryOptionalText(entryMembers, "category", MaxShortText, out var category, out error, label))
            {
                return false;
            }

            restrictionKind ??= DefaultRestrictionKind;
            if (!RestrictionKinds.Contains(restrictionKind, StringComparer.Ordinal))
            {
                error = $"{label}.restrictionKind must be one of {string.Join(", ", RestrictionKinds)}";
                return false;
            }

            entries.Add(new BanlistFileEntry(sourceName, restrictionKind, conditionText, category));
            position++;
        }

        var fingerprint = Fingerprint(sourceVersion, effectiveDate, sourceBody, entriesElement);
        file = new BanlistSnapshotFile(
            format,
            sourceKind ?? DefaultSource,
            sourceUri ?? DefaultSource,
            sourceVersion,
            effectiveDate,
            entries,
            fingerprint);
        error = string.Empty;
        return true;
    }

    /// <summary>The source fingerprint over the four inputs; see the type's remarks.</summary>
    public static string Fingerprint(string? sourceVersion, DateOnly? effectiveDate, string? sourceBody, JsonElement entries)
    {
        var builder = new StringBuilder();
        builder.Append("{\"effective_date\":");
        WriteNullableString(builder, effectiveDate?.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture));
        builder.Append(",\"entries\":");
        WriteCanonical(builder, entries);
        builder.Append(",\"source_body\":");
        WriteNullableString(builder, sourceBody);
        builder.Append(",\"source_version\":");
        WriteString(builder, sourceVersion ?? string.Empty);
        builder.Append('}');
        return Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(builder.ToString())));
    }

    private static void WriteCanonical(StringBuilder builder, JsonElement element)
    {
        switch (element.ValueKind)
        {
            case JsonValueKind.Object:
                builder.Append('{');
                var first = true;
                foreach (var member in element.EnumerateObject().OrderBy(static member => member.Name, StringComparer.Ordinal))
                {
                    if (!first)
                    {
                        builder.Append(',');
                    }

                    first = false;
                    WriteString(builder, member.Name);
                    builder.Append(':');
                    WriteCanonical(builder, member.Value);
                }

                builder.Append('}');
                break;
            case JsonValueKind.Array:
                builder.Append('[');
                var index = 0;
                foreach (var item in element.EnumerateArray())
                {
                    if (index++ > 0)
                    {
                        builder.Append(',');
                    }

                    WriteCanonical(builder, item);
                }

                builder.Append(']');
                break;
            case JsonValueKind.String:
                WriteString(builder, element.GetString()!);
                break;
            case JsonValueKind.Null:
                builder.Append("null");
                break;
            default:
                // Validation admits only objects, arrays, strings, and null in the entries.
                throw new InvalidOperationException("The banlist entries hold a value the format does not admit.");
        }
    }

    private static void WriteNullableString(StringBuilder builder, string? value)
    {
        if (value is null)
        {
            builder.Append("null");
        }
        else
        {
            WriteString(builder, value);
        }
    }

    private static void WriteString(StringBuilder builder, string value)
    {
        builder.Append('"');
        foreach (var symbol in value)
        {
            switch (symbol)
            {
                case '"':
                    builder.Append("\\\"");
                    break;
                case '\\':
                    builder.Append("\\\\");
                    break;
                case '\b':
                    builder.Append("\\b");
                    break;
                case '\t':
                    builder.Append("\\t");
                    break;
                case '\n':
                    builder.Append("\\n");
                    break;
                case '\f':
                    builder.Append("\\f");
                    break;
                case '\r':
                    builder.Append("\\r");
                    break;
                case < ' ':
                    builder.Append("\\u00").Append(((int)symbol).ToString("x2", CultureInfo.InvariantCulture));
                    break;
                default:
                    builder.Append(symbol);
                    break;
            }
        }

        builder.Append('"');
    }

    private static bool TryMembers(
        JsonElement element,
        IReadOnlyCollection<string> allowed,
        string label,
        out Dictionary<string, JsonElement> members,
        out string error)
    {
        members = new Dictionary<string, JsonElement>(StringComparer.Ordinal);
        if (element.ValueKind != JsonValueKind.Object)
        {
            error = $"{label} must be an object";
            return false;
        }

        foreach (var member in element.EnumerateObject())
        {
            if (!allowed.Contains(member.Name))
            {
                error = $"{label} has a member the {FormatName} format does not define";
                return false;
            }

            if (!members.TryAdd(member.Name, member.Value))
            {
                error = $"{label} repeats the member {member.Name}";
                return false;
            }
        }

        error = string.Empty;
        return true;
    }

    private static bool TryRequiredText(
        Dictionary<string, JsonElement> members,
        string name,
        int? maxLength,
        out string value,
        out string error,
        string? label = null)
    {
        if (!TryOptionalText(members, name, maxLength, out var optional, out error, label))
        {
            value = string.Empty;
            return false;
        }

        if (string.IsNullOrWhiteSpace(optional))
        {
            value = string.Empty;
            error = $"{Qualified(label, name)} is required and must not be blank";
            return false;
        }

        value = optional;
        return true;
    }

    private static bool TryOptionalText(
        Dictionary<string, JsonElement> members,
        string name,
        int? maxLength,
        out string? value,
        out string error,
        string? label = null)
    {
        value = null;
        error = string.Empty;
        if (!members.TryGetValue(name, out var element) || element.ValueKind == JsonValueKind.Null)
        {
            return true;
        }

        if (element.ValueKind != JsonValueKind.String)
        {
            error = $"{Qualified(label, name)} must be a string";
            return false;
        }

        var text = element.GetString()!;
        if (!PlaytestIngestText.IsStorable(text))
        {
            error = $"{Qualified(label, name)} holds a character that cannot be stored";
            return false;
        }

        if (maxLength is { } max && text.Length > max)
        {
            error = $"{Qualified(label, name)} must be at most {max.ToString(CultureInfo.InvariantCulture)} characters";
            return false;
        }

        value = text;
        return true;
    }

    private static string Qualified(string? label, string name) => label is null ? name : $"{label}.{name}";
}
