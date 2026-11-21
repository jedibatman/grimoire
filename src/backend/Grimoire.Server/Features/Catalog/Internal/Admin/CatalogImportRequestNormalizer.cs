using System.Text.Json;
using Grimoire.Server.Features.Catalog.Internal.Ingestion;
using Grimoire.Server.Features.Catalog.Internal.Jobs;
using Grimoire.Server.Features.Catalog.Internal.Persistence;
using Grimoire.Server.Features.Catalog.Internal.Rules;
using Grimoire.Server.Infrastructure.Diagnostics;

namespace Grimoire.Server.Features.Catalog.Internal.Admin;

/// <summary>
/// One administrator import request after transport binding: the raw source, the coerced
/// force flag, and each server-local file as given (trimmed, or <see langword="null"/> when
/// absent). A source that is present but not a string is <see cref="SourceInvalid"/>.
/// </summary>
internal sealed record CatalogImportInput(
    string? Source,
    bool SourceInvalid,
    bool Force,
    string? FromFile,
    string? SetsFromFile)
{
    /// <summary>
    /// The baseline controller's loose binding of a raw JSON body (design Decision 11): only
    /// a JSON object carries fields, the last duplicate member wins, <c>force</c> is true only
    /// for <c>true</c>, <c>"true"</c>, <c>"1"</c>, or the number <c>1</c>, and a file that is
    /// blank or not a string is absent. Anything that is not an object binds as an empty
    /// request, so it fails under <c>source_kind</c>.
    /// </summary>
    public static CatalogImportInput FromJson(JsonElement? body, string sourceMember, string fromFileMember, string setsFromFileMember)
    {
        if (body is not { ValueKind: JsonValueKind.Object } root)
        {
            return new CatalogImportInput(null, false, false, null, null);
        }

        JsonElement? source = null;
        JsonElement? force = null;
        JsonElement? fromFile = null;
        JsonElement? setsFromFile = null;
        foreach (var property in root.EnumerateObject())
        {
            if (property.NameEquals(sourceMember))
            {
                source = property.Value;
            }
            else if (property.NameEquals("force"))
            {
                force = property.Value;
            }
            else if (property.NameEquals(fromFileMember))
            {
                fromFile = property.Value;
            }
            else if (property.NameEquals(setsFromFileMember))
            {
                setsFromFile = property.Value;
            }
        }

        return new CatalogImportInput(
            source is { ValueKind: JsonValueKind.String } text ? text.GetString() : null,
            source is { ValueKind: not (JsonValueKind.String or JsonValueKind.Null) },
            IsTruthy(force),
            OptionalString(fromFile),
            OptionalString(setsFromFile));
    }

    /// <summary>Phoenix <c>truthy?/1</c>: <c>true</c>, <c>"true"</c>, <c>"1"</c>, or the integer <c>1</c>.</summary>
    private static bool IsTruthy(JsonElement? value)
    {
        return value switch
        {
            { ValueKind: JsonValueKind.True } => true,
            { ValueKind: JsonValueKind.String } text => text.GetString() is "true" or "1",
            { ValueKind: JsonValueKind.Number } number => number.GetRawText() == "1",
            _ => false
        };
    }

    /// <summary>Phoenix <c>normalize_optional_string/1</c>: trimmed, and absent when blank or not a string.</summary>
    private static string? OptionalString(JsonElement? value)
    {
        return value is { ValueKind: JsonValueKind.String } text &&
               PhoenixWhitespace.Trim(text.GetString()!) is { Length: > 0 } trimmed
            ? trimmed
            : null;
    }
}

/// <summary>
/// The validated outcome: the job arguments to enqueue, or the field errors keyed by the
/// snake_case field names (<see cref="CatalogImportRequestNormalizer.SourceKindField"/>,
/// <see cref="CatalogImportRequestNormalizer.FromFileField"/>, and
/// <see cref="CatalogImportRequestNormalizer.SetsFromFileField"/>), each newest message
/// first, as Phoenix's <c>traverse_errors/2</c> lists them.
/// </summary>
internal sealed record CatalogImportValidation(
    CatalogRefreshJobArgs? Args,
    IReadOnlyDictionary<string, IReadOnlyList<string>> Errors)
{
    public bool IsValid => Args is not null;
}

/// <summary>
/// Phoenix <c>Operations.catalog_refresh_changeset/1</c> for every administrator seam: the
/// API, the browser, and <c>catalog-sync</c> (design Decisions 11 and 12). The source is
/// trimmed and lowercased and must be <c>seed</c> or <c>snapshot</c>; each present file must
/// be confined to <c>Catalog:ImportDirectory</c> (stored canonical) and is accepted only for a
/// snapshot refresh. A refused path is logged by base name only.
/// </summary>
internal static class CatalogImportRequestNormalizer
{
    public const string SourceKindField = "source_kind";
    public const string FromFileField = "from_file";
    public const string SetsFromFileField = "sets_from_file";

    public const string BlankMessage = "can't be blank";
    public const string InvalidMessage = "is invalid";
    public const string SnapshotOnlyMessage = "is only supported for `snapshot` refreshes";

    public static CatalogImportValidation Validate(CatalogImportInput input, string? importDirectory, ILogger logger)
    {
        ArgumentNullException.ThrowIfNull(input);
        ArgumentNullException.ThrowIfNull(logger);

        var errors = new Dictionary<string, List<string>>(StringComparer.Ordinal);

        var sourceKind = input.Source is { } source ? PhoenixWhitespace.Trim(source).ToLowerInvariant() : null;
        if (input.SourceInvalid)
        {
            Add(errors, SourceKindField, InvalidMessage);
        }
        else if (string.IsNullOrEmpty(sourceKind))
        {
            Add(errors, SourceKindField, BlankMessage);
        }
        else if (sourceKind is not (CatalogAuditValues.SeedSourceKind or CatalogAuditValues.SnapshotSourceKind))
        {
            Add(errors, SourceKindField, InvalidMessage);
        }

        var fromFile = ConfineField(errors, FromFileField, input.FromFile, importDirectory, logger);
        var setsFromFile = ConfineField(errors, SetsFromFileField, input.SetsFromFile, importDirectory, logger);

        if (sourceKind == CatalogAuditValues.SeedSourceKind)
        {
            if (input.FromFile is not null)
            {
                Add(errors, FromFileField, SnapshotOnlyMessage);
            }

            if (input.SetsFromFile is not null)
            {
                Add(errors, SetsFromFileField, SnapshotOnlyMessage);
            }
        }

        if (errors.Count > 0)
        {
            return new CatalogImportValidation(
                null,
                errors.ToDictionary(
                    static entry => entry.Key,
                    static entry => (IReadOnlyList<string>)[.. Enumerable.Reverse(entry.Value)],
                    StringComparer.Ordinal));
        }

        return new CatalogImportValidation(
            new CatalogRefreshJobArgs(sourceKind!, input.Force, fromFile, setsFromFile),
            new Dictionary<string, IReadOnlyList<string>>(StringComparer.Ordinal));
    }

    private static string? ConfineField(
        Dictionary<string, List<string>> errors,
        string field,
        string? requested,
        string? importDirectory,
        ILogger logger)
    {
        if (requested is null)
        {
            return null;
        }

        var trimmed = PhoenixWhitespace.Trim(requested);
        if (trimmed.Length == 0)
        {
            Add(errors, field, BlankMessage);
            return null;
        }

        var result = CatalogImportPathConfinement.Confine(importDirectory, trimmed);
        if (result.IsConfined)
        {
            return result.CanonicalPath;
        }

        TargetDiagnosticEvents.CatalogImportPathRefused(logger, field, result.Refusal!.Value.ToString(), Path.GetFileName(trimmed));
        Add(errors, field, result.Message!);
        return null;
    }

    private static void Add(Dictionary<string, List<string>> errors, string field, string message)
    {
        if (!errors.TryGetValue(field, out var messages))
        {
            messages = [];
            errors[field] = messages;
        }

        messages.Add(message);
    }
}
