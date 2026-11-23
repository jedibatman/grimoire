using System.Text.Json;
using Grimoire.Server.Features.Catalog.Internal.Ingestion;
using Grimoire.Server.Features.Catalog.Internal.Persistence;
using Grimoire.Server.Features.Catalog.Internal.Rules;
using Grimoire.Server.Features.Catalog.Internal.Scryfall;
using Grimoire.Server.Features.Catalog.Internal.Summaries;
using Microsoft.EntityFrameworkCore;

namespace Grimoire.Server.Features.Catalog.Internal.Signals;

/// <summary>Produces one refresh signal evaluation; the runner validates and persists it.</summary>
internal interface ICatalogSignalEvaluator
{
    Task<CatalogSignalEvaluation> EvaluateAsync(DateTimeOffset now, CancellationToken cancellationToken);
}

/// <summary>
/// The conservative, fail-closed refresh signals (design Decision 9), ported from Phoenix
/// <c>RefreshSignals.evaluate/1</c>:
/// <list type="bullet">
/// <item>no completed snapshot, or one without comparison metadata, is a <c>skip</c>;</item>
/// <item><c>bulk_metadata_updated</c> when the <c>default_cards</c> download URI, timestamp,
/// or size differs from the baseline snapshot;</item>
/// <item><c>released_set_delta</c> for each well-formed, already-released <c>/sets</c> row
/// that is missing locally or differs in release date, type, parent, Standard root, or
/// family flags;</item>
/// <item>a fetch failure or malformed metadata is <c>failed</c>, never a queue.</item>
/// </list>
/// </summary>
internal sealed class CatalogSignalEvaluator(
    IDbContextFactory<CatalogDbContext> contexts,
    IScryfallSource scryfall) : ICatalogSignalEvaluator
{
    public const string BulkSignalKey = "bulk_metadata_updated";
    public const string SetsSignalKey = "released_set_delta";

    public const string NoBaselineReason = "No successful snapshot baseline is available for smart signals yet.";
    public const string IncompleteBaselineReason = "Latest snapshot baseline is missing Scryfall comparison metadata.";
    public const string NoChangeReason = "No queue-worthy Scryfall signal changes were detected.";
    public const string BulkChangeReason = "Scryfall default_cards metadata changed since the latest successful snapshot import.";
    public const string BulkFetchFailedReason = "Smart-signal evaluation failed while fetching Scryfall bulk metadata.";
    public const string BulkMalformedReason = "Scryfall bulk metadata was missing required default_cards fields.";
    public const string SetsFetchFailedReason = "Smart-signal evaluation failed while fetching Scryfall set metadata.";
    public const string SetsNotAListError = "Scryfall /sets payload did not contain a list of rows.";

    private const int DisplayedSetCodes = 5;

    public async Task<CatalogSignalEvaluation> EvaluateAsync(DateTimeOffset now, CancellationToken cancellationToken)
    {
        var evaluatedAt = CatalogDateTimeText.TruncateToSeconds(now);
        var today = DateOnly.FromDateTime(evaluatedAt.UtcDateTime);

        CatalogImportRow? baseline;
        List<CatalogSetRow> localSets;
        await using (var context = await contexts.CreateDbContextAsync(cancellationToken))
        {
            baseline = await CatalogImportAuditReads.LatestSuccessful(context, CatalogAuditValues.SnapshotSourceKind)
                .FirstOrDefaultAsync(cancellationToken);
            if (baseline is null)
            {
                return CatalogSignalEvaluation.Skip(evaluatedAt, NoBaselineReason);
            }

            if (!IsPresent(baseline.DownloadUri) || baseline.SourceUpdatedAt is null || baseline.Size is null)
            {
                return CatalogSignalEvaluation.Skip(evaluatedAt, IncompleteBaselineReason);
            }

            localSets = await context.Sets.AsNoTracking().ToListAsync(cancellationToken);
        }

        ScryfallBulkDataset dataset;
        try
        {
            dataset = await scryfall.FetchBulkDatasetAsync(CatalogAuditValues.DatasetType, cancellationToken);
        }
        catch (Exception exception) when (!IsCancellation(exception, cancellationToken))
        {
            return CatalogSignalEvaluation.Failed(evaluatedAt, BulkFetchFailedReason, exception.Message);
        }

        if (NormalizeBulk(dataset.MetadataJson) is not { } bulk)
        {
            return CatalogSignalEvaluation.Failed(evaluatedAt, BulkMalformedReason, MissingFieldsError(dataset.MetadataJson));
        }

        ScryfallFetchedDocument document;
        try
        {
            document = await scryfall.FetchSetsAsync(cancellationToken);
        }
        catch (Exception exception) when (!IsCancellation(exception, cancellationToken))
        {
            return CatalogSignalEvaluation.Failed(evaluatedAt, SetsFetchFailedReason, exception.Message, bulk.UpdatedAt, bulk.Size);
        }

        if (RemoteSets(document.Body) is not { } remoteSets)
        {
            return CatalogSignalEvaluation.Failed(evaluatedAt, SetsFetchFailedReason, SetsNotAListError, bulk.UpdatedAt, bulk.Size);
        }

        // fetch_sets! records the response Date, or the clock when there is none.
        var setsUpdatedAt = CatalogDateTimeText.TruncateToSeconds(document.ResponseDate ?? now);
        var deltaCodes = ReleasedSetDeltaCodes(remoteSets, localSets, today);

        var signalKeys = new List<string?>();
        if (BulkChanged(baseline, bulk))
        {
            signalKeys.Add(BulkSignalKey);
        }

        if (deltaCodes.Count != 0)
        {
            signalKeys.Add(SetsSignalKey);
        }

        if (signalKeys.Count == 0)
        {
            return CatalogSignalEvaluation.Skip(evaluatedAt, NoChangeReason) with
            {
                ObservedBulkUpdatedAt = bulk.UpdatedAt,
                ObservedBulkSize = bulk.Size,
                ObservedSetsUpdatedAt = setsUpdatedAt
            };
        }

        return new CatalogSignalEvaluation(
            CatalogSignalDecisions.Queue,
            signalKeys,
            QueueReason(signalKeys, deltaCodes),
            null,
            bulk.UpdatedAt,
            bulk.Size,
            setsUpdatedAt,
            [.. deltaCodes.Take(CatalogSignalText.MaxSetCodes)],
            evaluatedAt);
    }

    /// <summary>
    /// <c>normalize_bulk_dataset/1</c> over the raw row: a present download URI string, an
    /// <c>updated_at</c> string <c>DateTime.from_iso8601/1</c> accepts, and an integer size,
    /// with the URI and size fields <see cref="ScryfallBulkFields.Pair"/> chooses.
    /// <see langword="null"/> when any is missing or malformed.
    /// </summary>
    private static BulkMetadata? NormalizeBulk(ReadOnlyMemory<byte> metadataJson)
    {
        var (downloadUri, updatedAt, size, _) = ReadBulkFields(metadataJson);
        return downloadUri is not null && updatedAt is not null && size is not null
            ? new BulkMetadata(downloadUri, updatedAt.Value, size.Value)
            : null;
    }

    private static string MissingFieldsError(ReadOnlyMemory<byte> metadataJson)
    {
        var (_, _, _, missing) = ReadBulkFields(metadataJson);
        return CatalogSignalText.BoundError("Missing required fields: " + string.Join(", ", missing))!;
    }

    private static (string? DownloadUri, DateTimeOffset? UpdatedAt, long? Size, List<string> Missing) ReadBulkFields(
        ReadOnlyMemory<byte> metadataJson)
    {
        string? downloadUri = null;
        DateTimeOffset? updatedAt = null;
        long? size = null;
        var (uriField, sizeField) = (ScryfallBulkFields.DownloadUri, ScryfallBulkFields.Size);

        JsonDocument? document = null;
        try
        {
            document = JsonDocument.Parse(metadataJson);
        }
        catch (JsonException)
        {
            // An unreadable row is a non-map: every field is missing.
        }

        using (document)
        {
            if (document?.RootElement is { ValueKind: JsonValueKind.Object } row)
            {
                var payload = new ProviderPayload(row);
                (uriField, sizeField) = ScryfallBulkFields.Pair(row);
                if (payload.Get(uriField) is { ValueKind: JsonValueKind.String } uri && IsPresent(uri.GetString()))
                {
                    downloadUri = uri.GetString();
                }

                if (payload.Get("updated_at") is { ValueKind: JsonValueKind.String } stamp &&
                    CatalogDateTimeText.TryParseIso8601(stamp.GetString()!, out var parsed))
                {
                    updatedAt = CatalogDateTimeText.TruncateToSeconds(parsed);
                }

                if (payload.Get(sizeField) is { ValueKind: JsonValueKind.Number } number &&
                    number.GetRawText().AsSpan().IndexOfAny(".eE") < 0 &&
                    number.TryGetInt64(out var integer))
                {
                    size = integer;
                }
            }
        }

        var missing = new List<string>(3);
        if (downloadUri is null)
        {
            missing.Add(uriField);
        }

        if (updatedAt is null)
        {
            missing.Add("updated_at");
        }

        if (size is null)
        {
            missing.Add(sizeField);
        }

        return (downloadUri, updatedAt, size, missing);
    }

    /// <summary>
    /// <c>normalize_sets_dataset/1</c>: the rows normalized as <c>SetFamily.normalize_rows/1</c>
    /// does (leniently: a malformed field is <see langword="null"/>, not an error), only the
    /// well-formed ones resolved, sorted by code. <see langword="null"/> when the document
    /// holds no list of rows.
    /// </summary>
    private static IReadOnlyList<ResolvedCatalogSet>? RemoteSets(ReadOnlyMemory<byte> body)
    {
        using var document = JsonDocument.Parse(body);
        if (!ScryfallRows.TryGetRows(document.RootElement, out var rows))
        {
            return null;
        }

        var wellFormed = rows.EnumerateArray()
            .Select(NormalizeRemoteRow)
            .Where(static row =>
                IsPresent(row.Code) &&
                IsPresent(row.SetType) &&
                (row.ParentSetCode is null || IsPresent(row.ParentSetCode)))
            .ToList();
        return CatalogSetResolver.Resolve(wellFormed).Rows;
    }

    /// <summary>
    /// <c>normalize_set_row/1</c> for comparison only. A JSON <c>null</c> row reads as a row
    /// with no fields, as <c>nil["code"]</c> does; any other non-object row raises, as Elixir's
    /// <c>Access</c> on it does, and the runner records the evaluation as raised.
    /// </summary>
    private static NormalizedCatalogSet NormalizeRemoteRow(JsonElement row)
    {
        if (row.ValueKind == JsonValueKind.Null)
        {
            return new NormalizedCatalogSet(null, null, null, null, null, null, null, null, null, false);
        }

        if (row.ValueKind != JsonValueKind.Object)
        {
            throw new InvalidOperationException("A Scryfall /sets row is not a JSON object.");
        }

        var payload = new ProviderPayload(row);
        var setType = payload.Get("set_type") is { ValueKind: JsonValueKind.String } type ? type.GetString() : null;
        DateOnly? releasedAt = payload.Get("released_at") switch
        {
            null or { ValueKind: JsonValueKind.Null } => null,
            { ValueKind: JsonValueKind.String } text => CatalogDateTimeText.ParseDate(text.GetString()),
            _ => throw new InvalidOperationException("A Scryfall /sets row has a released_at that is not a string.")
        };

        return new NormalizedCatalogSet(
            CatalogSetResolver.NormalizeCode(payload.Get("code")),
            null,
            null,
            setType,
            releasedAt,
            CatalogSetResolver.NormalizeCode(payload.Get("parent_set_code")),
            null,
            null,
            null,
            false);
    }

    /// <summary><c>released_set_delta_codes/3</c>, sorted in binary order.</summary>
    private static List<string> ReleasedSetDeltaCodes(
        IReadOnlyList<ResolvedCatalogSet> remoteSets,
        IReadOnlyList<CatalogSetRow> localSets,
        DateOnly today)
    {
        var localByCode = new Dictionary<string, CatalogSetRow>(StringComparer.Ordinal);
        foreach (var local in localSets)
        {
            if (IsPresent(local.Code))
            {
                localByCode[CatalogText.Upcase(local.Code)] = local;
            }
        }

        return
        [
            .. remoteSets
                .Where(remote => remote.ReleasedAt is { } released && released <= today)
                .Where(remote => IsDelta(remote, localByCode.GetValueOrDefault(remote.Code!)))
                .Select(static remote => remote.Code!)
                .Distinct(StringComparer.Ordinal)
                .Order(CatalogText.BinaryComparer)
        ];
    }

    private static bool IsDelta(ResolvedCatalogSet remote, CatalogSetRow? local)
    {
        if (local is null)
        {
            return true;
        }

        return remote.ReleasedAt != local.ReleasedAt ||
               !string.Equals(remote.SetType, local.SetType, StringComparison.Ordinal) ||
               !string.Equals(remote.ParentSetCode, UpcaseOrNull(local.ParentSetCode), StringComparison.Ordinal) ||
               !string.Equals(remote.StandardReleaseRootCode, UpcaseOrNull(local.StandardReleaseRootCode), StringComparison.Ordinal) ||
               remote.IsMainlineStandardRelease != local.IsMainlineStandardRelease ||
               remote.IsStandardReleaseMember != local.IsStandardReleaseMember;
    }

    private static bool BulkChanged(CatalogImportRow baseline, BulkMetadata bulk)
    {
        return !string.Equals(baseline.DownloadUri, bulk.DownloadUri, StringComparison.Ordinal) ||
               baseline.SourceUpdatedAt != CatalogAuditClock.UtcSeconds(bulk.UpdatedAt) ||
               baseline.Size != bulk.Size;
    }

    /// <summary><c>queue_reason_summary/2</c>.</summary>
    private static string QueueReason(List<string?> signalKeys, List<string> deltaCodes)
    {
        var summary = signalKeys switch
        {
            [BulkSignalKey] => BulkChangeReason,
            [SetsSignalKey] => ReleasedSetsReason(deltaCodes),
            _ => BulkChangeReason + " " + ReleasedSetsReason(deltaCodes)
        };
        return CatalogSignalText.BoundReason(summary)!;
    }

    private static string ReleasedSetsReason(List<string> deltaCodes)
    {
        if (deltaCodes.Count == 0)
        {
            return "Released set metadata changed.";
        }

        var displayed = string.Join(", ", deltaCodes.Take(DisplayedSetCodes));
        var hidden = Math.Max(deltaCodes.Count - DisplayedSetCodes, 0);
        var text = $"Released set metadata changed for {displayed}" +
                   (hidden > 0 ? $", and {hidden} more set codes." : ".");
        return CatalogSignalText.BoundReason(text)!;
    }

    private static string? UpcaseOrNull(string? code) => code is null ? null : CatalogText.Upcase(code);

    private static bool IsPresent(string? value) => value is not null && !CatalogText.IsBlank(value);

    private static bool IsCancellation(Exception exception, CancellationToken cancellationToken) =>
        exception is OperationCanceledException && cancellationToken.IsCancellationRequested;

    private sealed record BulkMetadata(string DownloadUri, DateTimeOffset UpdatedAt, long Size);
}
