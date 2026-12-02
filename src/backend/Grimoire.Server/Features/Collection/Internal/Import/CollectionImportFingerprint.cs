using System.Security.Cryptography;
using System.Text.Json;

namespace Grimoire.Server.Features.Collection.Internal.Import;

/// <summary>
/// The preview fingerprint: the lowercase SHA-256 hex of a canonical UTF-8 JSON array of a
/// version tag, the source hash, completeness, each row's line, status, print identifier,
/// the print's canonical name, set code, and collector number, finish, condition, and copies,
/// and each issue's severity, code, and line. Messages and details are not in it; the source
/// hash already covers the file's own text.
/// </summary>
internal static class CollectionImportFingerprint
{
    private const string Version = "grimoire-collection-import-preview-v1";

    public static string Compute(
        string sourceHash,
        bool complete,
        IReadOnlyList<CollectionImportRow> rows,
        IReadOnlyList<CollectionImportIssue> issues)
    {
        ArgumentNullException.ThrowIfNull(sourceHash);
        ArgumentNullException.ThrowIfNull(rows);
        ArgumentNullException.ThrowIfNull(issues);

        using var buffer = new MemoryStream();
        using (var writer = new Utf8JsonWriter(buffer))
        {
            writer.WriteStartArray();
            writer.WriteStringValue(Version);
            writer.WriteStringValue(sourceHash);
            writer.WriteBooleanValue(complete);

            writer.WriteStartArray();
            foreach (var row in rows)
            {
                writer.WriteStartArray();
                writer.WriteNumberValue(row.LineNumber);
                writer.WriteStringValue(StatusToken(row.Status));
                WriteNullable(writer, row.Print?.Id.ToString("D"));
                WriteNullable(writer, row.Print?.Name);
                WriteNullable(writer, row.Print?.SetCode);
                WriteNullable(writer, row.Print?.CollectorNumber);
                WriteNullable(writer, row.Finish);
                WriteNullable(writer, row.Condition);
                if (row.Copies is { } copies)
                {
                    writer.WriteNumberValue(copies);
                }
                else
                {
                    writer.WriteNullValue();
                }

                writer.WriteEndArray();
            }

            writer.WriteEndArray();

            writer.WriteStartArray();
            foreach (var issue in issues)
            {
                writer.WriteStartArray();
                writer.WriteStringValue(SeverityToken(issue.Severity));
                writer.WriteStringValue(issue.Code);
                if (issue.LineNumber is { } line)
                {
                    writer.WriteNumberValue(line);
                }
                else
                {
                    writer.WriteNullValue();
                }

                writer.WriteEndArray();
            }

            writer.WriteEndArray();
            writer.WriteEndArray();
        }

        return Convert.ToHexStringLower(SHA256.HashData(buffer.ToArray()));
    }

    public static string StatusToken(CollectionImportRowStatus status) => status switch
    {
        CollectionImportRowStatus.Importable => "importable",
        CollectionImportRowStatus.Skipped => "skipped",
        _ => throw new ArgumentOutOfRangeException(nameof(status), status, null)
    };

    public static string SeverityToken(CollectionImportIssueSeverity severity) => severity switch
    {
        CollectionImportIssueSeverity.Error => "error",
        CollectionImportIssueSeverity.Warning => "warning",
        _ => throw new ArgumentOutOfRangeException(nameof(severity), severity, null)
    };

    private static void WriteNullable(Utf8JsonWriter writer, string? value)
    {
        if (value is null)
        {
            writer.WriteNullValue();
        }
        else
        {
            writer.WriteStringValue(value);
        }
    }
}
