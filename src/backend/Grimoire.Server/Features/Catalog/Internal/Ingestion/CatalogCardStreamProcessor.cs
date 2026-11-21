using System.Diagnostics;
using System.Text.Json;
using Grimoire.Server.Features.Catalog.Internal.Rules;
using Grimoire.Server.Infrastructure.Diagnostics;

namespace Grimoire.Server.Features.Catalog.Internal.Ingestion;

/// <summary>
/// Receives each normalized print as it streams, in source order. The database half
/// binary-copies it, raw payload included, into the session staging table, which keeps
/// the last occurrence of a repeated print id (design Decisions 7 and 10).
/// </summary>
internal interface ICatalogPrintSink
{
    /// <param name="row">The print; its <see cref="NormalizedCatalogPrint.Payload"/> is valid only until this call completes.</param>
    /// <param name="sourceOrdinal">The zero-based element index in the source, for last-occurrence deduplication.</param>
    ValueTask WriteAsync(NormalizedCatalogPrint row, int sourceOrdinal, CancellationToken cancellationToken);
}

/// <summary>
/// The compact per-print record of design Decision 7: exactly what the variation and
/// featured-print passes read. Memory is bounded by these records, never by payloads.
/// </summary>
internal sealed record CompactCatalogPrint(
    Guid Id,
    Guid OracleCardId,
    bool IsVariation,
    Guid? VariationOfPrintId,
    bool IsStandardFamilyPrint,
    DateOnly? ReleasedAt,
    string? StandardReleaseRootCode,
    string SetCode,
    string CollectorNumber,
    string? Layout,
    string? SetType,
    string? SetName);

/// <summary>What one pass over the card source produced.</summary>
/// <param name="Prints">One compact record per distinct print id, keeping each id's last occurrence, in order of first occurrence.</param>
/// <param name="ElementCount">Every element read, valid or not.</param>
/// <param name="ValidCount">Every valid element, repeats included.</param>
/// <param name="SkippedCount">The audit's <c>skipped_count</c>: invalid elements.</param>
/// <param name="WarningSummary">The audit's <c>warning_summary</c>, or <see langword="null"/> when nothing was skipped.</param>
internal sealed record CatalogStreamResult(
    IReadOnlyList<CompactCatalogPrint> Prints,
    int ElementCount,
    int ValidCount,
    int SkippedCount,
    string? WarningSummary)
{
    /// <summary>Valid elements whose print id repeated an earlier one.</summary>
    public int DuplicateCount => ValidCount - Prints.Count;
}

/// <summary>
/// Streams a card source once (design Decision 7): each element is checked for the
/// required fields, counted into the skip summary when invalid, otherwise normalized,
/// handed to the sink, and kept as a compact record.
/// </summary>
internal static class CatalogCardStreamProcessor
{
    private static readonly JsonDocumentOptions DocumentOptions = new() { MaxDepth = 256 };

    public static async Task<CatalogStreamResult> ProcessAsync(
        Stream cards,
        CatalogCardFileFormat format,
        CatalogResolvedSets sets,
        ICatalogPrintSink sink,
        ILogger logger,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(cards);
        ArgumentNullException.ThrowIfNull(logger);
        ArgumentNullException.ThrowIfNull(sets);
        ArgumentNullException.ThrowIfNull(sink);

        var accumulator = new CompactPrintAccumulator();
        var skipped = new CatalogSkipSummary();
        var validCount = 0;
        var started = Stopwatch.GetTimestamp();

        var elementCount = await CatalogCardFileReader.ReadAsync(
            cards,
            format,
            async (element, index, token) =>
            {
                var row = Decode(element, index, sets, skipped);
                if (row is null)
                {
                    return;
                }

                validCount++;
                await sink.WriteAsync(row, index, token);
                accumulator.Add(row);
            },
            cancellationToken);

        var result = new CatalogStreamResult(
            accumulator.Prints,
            elementCount,
            validCount,
            skipped.Count,
            skipped.Summary());
        var elapsedMs = Stopwatch.GetElapsedTime(started).TotalMilliseconds;
        TargetDiagnosticEvents.CatalogCardSourceStreamed(
            logger,
            result.ElementCount,
            result.Prints.Count,
            result.DuplicateCount,
            result.SkippedCount,
            elapsedMs);
        return result;
    }

    private static NormalizedCatalogPrint? Decode(
        ReadOnlyMemory<byte> element,
        int index,
        CatalogResolvedSets sets,
        CatalogSkipSummary skipped)
    {
        JsonDocument document;
        try
        {
            document = JsonDocument.Parse(element, DocumentOptions);
        }
        catch (JsonException exception)
        {
            throw new CatalogSourceFormatException($"Card source element {index} is not valid JSON.", exception);
        }

        using (document)
        {
            if (document.RootElement.ValueKind != JsonValueKind.Object)
            {
                throw new CatalogSourceFormatException($"Card source element {index} is not a JSON object.");
            }

            var payload = new ProviderPayload(document.RootElement);
            var missing = CatalogPrintNormalizer.MissingRequiredFields(payload);
            if (missing.Count > 0)
            {
                skipped.Add(CatalogPrintNormalizer.SkipReason(missing));
                return null;
            }

            return CatalogPrintNormalizer.Normalize(payload, element, sets, index);
        }
    }
}

/// <summary>
/// Phoenix's <c>skipped_reasons</c> map and <c>skipped_reason_summary/1</c>: reasons by
/// descending count, then reason in binary order, as <c>"{count} {reason}"</c> joined by
/// <c>"; "</c>.
/// </summary>
internal sealed class CatalogSkipSummary
{
    private readonly Dictionary<string, int> _reasons = new(StringComparer.Ordinal);

    public int Count { get; private set; }

    public void Add(string reason)
    {
        ArgumentNullException.ThrowIfNull(reason);

        _reasons[reason] = _reasons.GetValueOrDefault(reason) + 1;
        Count++;
    }

    public string? Summary()
    {
        if (_reasons.Count == 0)
        {
            return null;
        }

        return string.Join(
            "; ",
            _reasons
                .OrderByDescending(static pair => pair.Value)
                .ThenBy(static pair => pair.Key, ElixirText.BinaryComparer)
                .Select(static pair => $"{pair.Value} {pair.Key}"));
    }
}

/// <summary>
/// Keeps one compact record per print id, replacing it on a repeat so the last
/// occurrence wins, and interns the repeated set and layout strings.
/// </summary>
internal sealed class CompactPrintAccumulator
{
    private readonly Dictionary<Guid, int> _positions = [];
    private readonly List<CompactCatalogPrint> _prints = [];
    private readonly Dictionary<string, string> _strings = new(StringComparer.Ordinal);

    public IReadOnlyList<CompactCatalogPrint> Prints => _prints;

    public void Add(NormalizedCatalogPrint row)
    {
        ArgumentNullException.ThrowIfNull(row);

        var compact = new CompactCatalogPrint(
            row.Id,
            row.OracleCardId,
            row.IsVariation,
            row.VariationOfPrintId,
            row.IsStandardFamilyPrint,
            row.ReleasedAt,
            Intern(row.StandardReleaseRootCode),
            Intern(row.SetCode)!,
            row.CollectorNumber,
            Intern(row.Layout),
            Intern(row.SetType),
            Intern(row.SetName));

        if (_positions.TryGetValue(row.Id, out var position))
        {
            _prints[position] = compact;
        }
        else
        {
            _positions.Add(row.Id, _prints.Count);
            _prints.Add(compact);
        }
    }

    private string? Intern(string? value)
    {
        if (value is null)
        {
            return null;
        }

        if (_strings.TryGetValue(value, out var interned))
        {
            return interned;
        }

        _strings.Add(value, value);
        return value;
    }
}
