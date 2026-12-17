using System.Text.Json;
using System.Text.Unicode;
using Grimoire.Server.Features.Collection.Internal.Rules;
using static Grimoire.Server.Features.Collection.Internal.Backup.CollectionBackupFormat;

namespace Grimoire.Server.Features.Collection.Internal.Backup;

/// <summary>
/// Reads a backup file's bytes into a document (design, Format Version 1): file-level checks
/// 1 to 9 in order (of check 9, only ids equal ignoring case; the planner checks the derived
/// chains, which need the owner), then each row's first error or its normalized copy. Pure:
/// no clock, owner, catalog, or database.
/// </summary>
internal static class CollectionBackupReader
{
    private static readonly JsonDocumentOptions Options = new()
    {
        MaxDepth = MaxDepth,
        AllowDuplicateProperties = false,
        AllowTrailingCommas = false,
        CommentHandling = JsonCommentHandling.Disallow
    };

    private static ReadOnlySpan<byte> ByteOrderMark => [0xEF, 0xBB, 0xBF];

    public static CollectionBackupDocument Read(ReadOnlySpan<byte> bytes)
    {
        if (bytes.Length > MaxFileBytes)
        {
            return Refused(Codes.FileTooLarge, null);
        }

        if (!Utf8.IsValid(bytes))
        {
            return Refused(Codes.InvalidEncoding, null);
        }

        if (bytes.StartsWith(ByteOrderMark))
        {
            bytes = bytes[ByteOrderMark.Length..];
        }

        JsonDocument json;
        try
        {
            json = JsonDocument.Parse(bytes.ToArray(), Options);
        }
        catch (Exception exception) when (exception is JsonException or InvalidOperationException)
        {
            // A duplicate, comment, trailing value, depth over 64, or a name that does not unescape.
            return Refused(Codes.MalformedJson, null);
        }

        using (json)
        {
            if (!NamesUnescape(json.RootElement))
            {
                return Refused(Codes.MalformedJson, null);
            }

            return json.RootElement.ValueKind == JsonValueKind.Object
                ? ReadDocument(json.RootElement)
                : Refused(Codes.UnsupportedFormat, null);
        }
    }

    private static CollectionBackupDocument ReadDocument(JsonElement root)
    {
        if (!root.TryGetProperty(Members.Format, out var format) || !TryText(format, out var formatText) || formatText != FormatName)
        {
            return Refused(Codes.UnsupportedFormat, null);
        }

        var accountValid = TryAccount(root, out var account);
        var header = new CollectionBackupHeader(
            root.TryGetProperty(Members.Version, out var version) && version.ValueKind == JsonValueKind.Number ? version.GetRawText() : null,
            root.TryGetProperty(Members.ExportedAt, out var exportedAt) && TryText(exportedAt, out var exportedAtText) ? exportedAtText : null,
            root.TryGetProperty(Members.Source, out var source) && TryText(source, out var sourceText) ? sourceText : null,
            root.TryGetProperty(Members.Copies, out var copies) && copies.ValueKind == JsonValueKind.Array ? copies.GetArrayLength() : null,
            account,
            !accountValid);

        if (VersionIssue(header.Version) is { } versionIssue)
        {
            return Refused(versionIssue, header);
        }

        if (!TryParseTimestamp(header.ExportedAt, out _) || header.Source is null || !IsSource(header.Source) || header.Copies is null ||
            header.AccountInvalid)
        {
            return Refused(Codes.InvalidDocument, header);
        }

        if (header.Copies > MaxCopies)
        {
            return Refused(Codes.TooManyCopies, header);
        }

        var rows = new List<CollectionBackupRow>(header.Copies.Value);
        foreach (var element in copies.EnumerateArray())
        {
            rows.Add(ReadRow(rows.Count, element));
        }

        if (FirstSharedId(rows) is { } shared)
        {
            return Refused(Codes.DuplicateCopyId, header, CollectionBackupIssue.Detail(CollectionBackupTokens.CopyIdDetail, IdText(shared)));
        }

        return new CollectionBackupDocument(null, header, rows);
    }

    /// <summary>
    /// The <c>account</c> member: absent or null names no account; else it must be a marker,
    /// read by the copy id rule (a hyphenated UUID of exactly 36 characters, not trimmed,
    /// either case, not the nil UUID). False when it is present and not one.
    /// </summary>
    private static bool TryAccount(JsonElement root, out Guid? account)
    {
        account = null;
        if (!root.TryGetProperty(Members.Account, out var element) || element.ValueKind == JsonValueKind.Null)
        {
            return true;
        }

        if (!TryText(element, out var text) || !CollectionCastingProductRule.TryParseHyphenatedUuid(text, out var marker) || marker == Guid.Empty)
        {
            return false;
        }

        account = marker;
        return true;
    }

    /// <summary>
    /// The version check, comparing the number token's text: an integer only when it matches
    /// <c>-?[0-9]+</c>, <c>1</c> supported, above 1 newer, anything else unsupported.
    /// </summary>
    internal static string? VersionIssue(string? token)
    {
        if (token is null || token.Length == 0)
        {
            return Codes.UnsupportedVersion;
        }

        var negative = token[0] == '-';
        var digits = negative ? token.AsSpan(1) : token.AsSpan();
        if (digits.IsEmpty || digits.ContainsAnyExceptInRange('0', '9'))
        {
            return Codes.UnsupportedVersion;
        }

        var magnitude = digits.TrimStart('0');
        if (negative || magnitude.IsEmpty)
        {
            return Codes.UnsupportedVersion;
        }

        return magnitude is "1" ? null : Codes.NewerVersion;
    }

    private static CollectionBackupRow ReadRow(int index, JsonElement element)
    {
        if (element.ValueKind != JsonValueKind.Object)
        {
            return Skipped(index, null, Codes.InvalidCopy);
        }

        if (!element.TryGetProperty(Members.Id, out var idElement) || !TryText(idElement, out var idText) ||
            !CollectionCastingProductRule.TryParseHyphenatedUuid(idText, out var id) || id == Guid.Empty)
        {
            return Skipped(index, null, Codes.InvalidId);
        }

        if (!TryToken(element, Members.Game, Games, out var game))
        {
            return Skipped(index, id, Codes.InvalidGame);
        }

        if (!element.TryGetProperty(Members.Name, out var nameElement) || !TryText(nameElement, out var nameText) ||
            CollectionNormalizationProductRule.OptionalTrim(nameText) is not { } name || !WithinBound(name))
        {
            return Skipped(index, id, Codes.InvalidName);
        }

        if (!TryOptionalText(element, Members.SetCode, CollectionNormalizationProductRule.SetCode, out var setCode))
        {
            return Skipped(index, id, Codes.InvalidSetCode);
        }

        if (!TryOptionalText(element, Members.CollectorNumber, CollectionNormalizationProductRule.OptionalTrim, out var collectorNumber))
        {
            return Skipped(index, id, Codes.InvalidCollectorNumber);
        }

        if (!TryPrintId(element, out var printId))
        {
            return Skipped(index, id, Codes.InvalidPrintId);
        }

        if (printId is not null && game != PrintGame)
        {
            return Skipped(index, id, Codes.PrintGameMismatch);
        }

        if (!TryToken(element, Members.Finish, Finishes, out var finish))
        {
            return Skipped(index, id, Codes.InvalidFinish);
        }

        if (!TryToken(element, Members.Condition, Conditions, out var condition))
        {
            return Skipped(index, id, Codes.InvalidCondition);
        }

        if (!TryOptionalText(element, Members.Notes, CollectionNormalizationProductRule.OptionalTrim, out var notes))
        {
            return Skipped(index, id, Codes.InvalidNotes);
        }

        if (!TryTimestamp(element, Members.InsertedAt, out var insertedAt) ||
            !TryTimestamp(element, Members.UpdatedAt, out var updatedAt) ||
            updatedAt < insertedAt)
        {
            return Skipped(index, id, Codes.InvalidTimestamp);
        }

        return new CollectionBackupRow(
            index,
            id,
            null,
            new CollectionBackupCopy(id, game, name, setCode, collectorNumber, printId, finish, condition, notes, insertedAt, updatedAt));
    }

    private static CollectionBackupRow Skipped(int index, Guid? id, string code) => new(index, id, code, null);

    /// <summary>A token member: a string equal to one of <paramref name="tokens"/>, compared exactly.</summary>
    private static bool TryToken(JsonElement copy, string member, IReadOnlyList<string> tokens, out string token)
    {
        token = string.Empty;
        if (!copy.TryGetProperty(member, out var element) || !TryText(element, out var text))
        {
            return false;
        }

        foreach (var candidate in tokens)
        {
            if (string.Equals(candidate, text, StringComparison.Ordinal))
            {
                token = candidate;
                return true;
            }
        }

        return false;
    }

    /// <summary>
    /// A nullable text member: absent or null reads as null; otherwise a storable string,
    /// normalized by <paramref name="normalize"/> (blank to null), within the bound after that.
    /// </summary>
    private static bool TryOptionalText(JsonElement copy, string member, Func<string, string?> normalize, out string? value)
    {
        value = null;
        if (!copy.TryGetProperty(member, out var element) || element.ValueKind == JsonValueKind.Null)
        {
            return true;
        }

        if (!TryText(element, out var text))
        {
            return false;
        }

        value = normalize(text);
        return value is null || WithinBound(value);
    }

    /// <summary>The print id: absent, null, or blank reads as none; otherwise a hyphenated UUID after trimming.</summary>
    private static bool TryPrintId(JsonElement copy, out Guid? printId)
    {
        printId = null;
        if (!TryOptionalText(copy, Members.CatalogPrintId, CollectionNormalizationProductRule.OptionalTrim, out var text))
        {
            return false;
        }

        if (text is null)
        {
            return true;
        }

        if (!CollectionCastingProductRule.TryParseHyphenatedUuid(text, out var id))
        {
            return false;
        }

        printId = id;
        return true;
    }

    private static bool TryTimestamp(JsonElement copy, string member, out DateTime value)
    {
        value = default;
        return copy.TryGetProperty(member, out var element) && TryText(element, out var text) && TryParseTimestamp(text, out value);
    }

    /// <summary>
    /// A string value that holds no U+0000 and no unpaired surrogate. An unpaired surrogate
    /// escape fails only when the value is read, so only known members are ever read.
    /// </summary>
    private static bool TryText(JsonElement element, out string text)
    {
        text = string.Empty;
        if (element.ValueKind != JsonValueKind.String)
        {
            return false;
        }

        try
        {
            text = element.GetString()!;
        }
        catch (InvalidOperationException)
        {
            return false;
        }

        return CollectionCastingProductRule.IsStorable(text);
    }

    private static bool WithinBound(string text) => text.EnumerateRunes().Count() <= MaxTextCodePoints;

    /// <summary>
    /// Whether every member name in the document unescapes to text. An unpaired surrogate
    /// escape in any name, unknown members' included, makes the file malformed.
    /// </summary>
    private static bool NamesUnescape(JsonElement element)
    {
        switch (element.ValueKind)
        {
            case JsonValueKind.Object:
                foreach (var property in element.EnumerateObject())
                {
                    try
                    {
                        _ = property.Name;
                    }
                    catch (InvalidOperationException)
                    {
                        return false;
                    }

                    if (!NamesUnescape(property.Value))
                    {
                        return false;
                    }
                }

                return true;
            case JsonValueKind.Array:
                foreach (var item in element.EnumerateArray())
                {
                    if (!NamesUnescape(item))
                    {
                        return false;
                    }
                }

                return true;
            default:
                return true;
        }
    }

    /// <summary>The id of the first row, in file order, whose valid id another row also holds, ignoring case.</summary>
    private static Guid? FirstSharedId(List<CollectionBackupRow> rows)
    {
        var counts = new Dictionary<Guid, int>(rows.Count);
        foreach (var row in rows)
        {
            if (row.CopyId is { } id)
            {
                counts[id] = counts.GetValueOrDefault(id) + 1;
            }
        }

        foreach (var row in rows)
        {
            if (row.CopyId is { } id && counts[id] > 1)
            {
                return id;
            }
        }

        return null;
    }

    private static CollectionBackupDocument Refused(
        string code,
        CollectionBackupHeader? header,
        IReadOnlyDictionary<string, string>? details = null) =>
        new(CollectionBackupIssue.FileError(code, details), header, []);
}
