using System.Security.Cryptography;
using System.Text.Encodings.Web;
using System.Text.Json;

namespace Grimoire.Server.Features.Collection.Internal.Backup;

/// <summary>
/// The preview's hashes (design, Preview Fingerprint And Collection Digest), each the
/// lowercase SHA-256 hex of compact UTF-8 JSON: the source hash over the file's bytes as
/// received; the collection digest over every member of every copy of the owner in id order;
/// and the fingerprint over the mode, the account match, the request's <c>noAccountIds</c>, both
/// hashes, completeness, every row's planned values, and every issue's severity, code, and
/// index. Messages, details, and the listed subsets are not in it.
/// </summary>
internal static class CollectionBackupFingerprint
{
    private const string DigestVersion = "grimoire-collection-digest-v1";

    private const string FingerprintVersion = "grimoire-collection-backup-preview-v1";

    private static readonly JsonWriterOptions WriterOptions = new() { Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping };

    public static string SourceHash(ReadOnlySpan<byte> bytes) => Convert.ToHexStringLower(SHA256.HashData(bytes));

    /// <summary>The digest of the owner's copies, in whatever order they were read.</summary>
    public static string CollectionDigest(IEnumerable<CollectionBackupCopy> ownerCopies)
    {
        ArgumentNullException.ThrowIfNull(ownerCopies);

        return Hash(writer =>
        {
            writer.WriteStartArray();
            writer.WriteStringValue(DigestVersion);
            writer.WriteStartArray();
            foreach (var copy in ownerCopies.OrderBy(static copy => copy.Id, CollectionBackupFormat.IdOrder))
            {
                writer.WriteStartArray();
                writer.WriteStringValue(CollectionBackupFormat.IdText(copy.Id));
                writer.WriteStringValue(copy.Game);
                writer.WriteStringValue(copy.Name);
                WriteNullable(writer, copy.SetCode);
                WriteNullable(writer, copy.CollectorNumber);
                WriteNullable(writer, copy.CatalogPrintId);
                writer.WriteStringValue(copy.Finish);
                writer.WriteStringValue(copy.Condition);
                WriteNullable(writer, copy.Notes);
                writer.WriteStringValue(CollectionBackupFormat.FormatTimestamp(copy.InsertedAt));
                writer.WriteStringValue(CollectionBackupFormat.FormatTimestamp(copy.UpdatedAt));
                writer.WriteEndArray();
            }

            writer.WriteEndArray();
            writer.WriteEndArray();
        });
    }

    /// <summary>
    /// The fingerprint. Each row is <c>[index, copyId, action, restoredCopyId, printId, name,
    /// setCode, collectorNumber, finish, condition]</c> with the values it would write, a
    /// skipped row's unread members null; each issue is <c>[severity, code, index]</c>.
    /// </summary>
    public static string Compute(string sourceHash, string collectionDigest, CollectionBackupPlan plan)
    {
        ArgumentNullException.ThrowIfNull(sourceHash);
        ArgumentNullException.ThrowIfNull(collectionDigest);
        ArgumentNullException.ThrowIfNull(plan);

        return Hash(writer =>
        {
            writer.WriteStartArray();
            writer.WriteStringValue(FingerprintVersion);
            writer.WriteStringValue(CollectionBackupTokens.Mode(plan.Mode));
            WriteNullable(writer, plan.Account is { } account ? CollectionBackupTokens.Account(account) : null);
            writer.WriteStringValue(CollectionBackupTokens.NoAccountIds(plan.NoAccountIds));
            writer.WriteStringValue(sourceHash);
            writer.WriteStringValue(collectionDigest);
            writer.WriteBooleanValue(plan.Complete);

            writer.WriteStartArray();
            foreach (var row in plan.Rows)
            {
                var written = row.Written;
                writer.WriteStartArray();
                writer.WriteNumberValue(row.Index);
                WriteNullable(writer, row.CopyId);
                writer.WriteStringValue(row.Action);
                WriteNullable(writer, row.RestoredCopyId);
                WriteNullable(writer, written?.CatalogPrintId);
                WriteNullable(writer, written?.Name);
                WriteNullable(writer, written?.SetCode);
                WriteNullable(writer, written?.CollectorNumber);
                WriteNullable(writer, written?.Finish);
                WriteNullable(writer, written?.Condition);
                writer.WriteEndArray();
            }

            writer.WriteEndArray();

            writer.WriteStartArray();
            foreach (var issue in plan.Issues)
            {
                writer.WriteStartArray();
                writer.WriteStringValue(issue.Severity);
                writer.WriteStringValue(issue.Code);
                if (issue.Index is { } index)
                {
                    writer.WriteNumberValue(index);
                }
                else
                {
                    writer.WriteNullValue();
                }

                writer.WriteEndArray();
            }

            writer.WriteEndArray();
            writer.WriteEndArray();
        });
    }

    private static string Hash(Action<Utf8JsonWriter> write)
    {
        using var buffer = new MemoryStream();
        using (var writer = new Utf8JsonWriter(buffer, WriterOptions))
        {
            write(writer);
        }

        return Convert.ToHexStringLower(SHA256.HashData(buffer.GetBuffer().AsSpan(0, (int)buffer.Length)));
    }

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

    private static void WriteNullable(Utf8JsonWriter writer, Guid? value) =>
        WriteNullable(writer, value is { } id ? CollectionBackupFormat.IdText(id) : null);
}
