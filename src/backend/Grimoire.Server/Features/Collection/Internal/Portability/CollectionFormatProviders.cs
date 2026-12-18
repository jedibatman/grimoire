using System.Buffers;
using System.Data.Common;
using System.Diagnostics.CodeAnalysis;
using Grimoire.Server.Features.Collection.Contracts;
using Grimoire.Server.Features.Collection.Internal.Persistence;

namespace Grimoire.Server.Features.Collection.Internal.Portability;

/// <summary>
/// What the import pipeline gives a provider's plan: the uploaded file's bytes, the requested
/// mode, the request's <c>noAccountIds</c> (<see cref="UseIds"/> or <see cref="NewIds"/>; only a
/// provider that <see cref="ICollectionImportProvider.AcceptsNoAccountIds">accepts it</see> is
/// ever sent <see cref="NewIds"/>), the owner, and the mutation clock.
/// </summary>
internal sealed record CollectionImportPlanInput(ReadOnlyMemory<byte> File, string Mode, string NoAccountIds, Guid OwnerId, DateTime Now)
{
    /// <summary>The <c>noAccountIds</c> value that uses a file's ids, and the default when the request has no such part.</summary>
    public const string UseIds = "use";

    /// <summary>The <c>noAccountIds</c> value that adds every copy of a file naming no account as new.</summary>
    public const string NewIds = "new";
}

/// <summary>
/// A provider's plan of one file (design Decision 14): whether it can be applied, the preview
/// fingerprint and source hash the envelope carries, and the catalog prints the apply holds
/// before anything is written. Each format subclasses it with what its section and write need.
/// </summary>
internal abstract record CollectionImportPlan(
    bool Complete,
    string PreviewFingerprint,
    string SourceHash,
    IReadOnlyList<Guid> PrintIds);

/// <summary>
/// A provider's write: its applied counts, and whether it changed a copy. A write that changed
/// nothing ends without committing and tells no observer.
/// </summary>
internal abstract record CollectionImportApplied(bool Changed);

/// <summary>
/// One import format, registered once in the collection module (design Decision 14). The
/// pipeline owns every check every format shares; a provider supplies only what differs: its
/// identity, limits, and modes, how it plans a file on the pipeline's transaction, how it writes
/// a checked plan inside the pipeline's collection mutation, and its own diagnostics.
/// </summary>
internal interface ICollectionImportProvider
{
    /// <summary>The path segment that names the format, such as <c>manabox-csv</c>.</summary>
    string FormatId { get; }

    string DisplayName { get; }

    /// <summary>The file extensions and media types the browser's file control accepts.</summary>
    IReadOnlyList<string> AcceptedFileTypes { get; }

    /// <summary>The largest file the format reads; a larger one plans as incomplete.</summary>
    int FileLimitBytes { get; }

    /// <summary>The largest request body the routes read for this format; a larger one answers <c>413</c>.</summary>
    int BodyLimitBytes { get; }

    /// <summary>The import modes, the default first.</summary>
    IReadOnlyList<string> Modes { get; }

    string DefaultMode { get; }

    /// <summary>The kind the mutation observers hear after a committed apply.</summary>
    CollectionMutationKind MutationKind { get; }

    /// <summary>The kind token the retry and conflict events log.</summary>
    string KindToken { get; }

    /// <summary>The validation message for a request with no file part.</summary>
    string MissingFileMessage { get; }

    /// <summary>
    /// Whether the routes accept a <c>noAccountIds</c> part for this format (design, No-Account
    /// Choice); for a format that does not, any such part is invalid.
    /// </summary>
    bool AcceptsNoAccountIds { get; }

    /// <summary>
    /// Plans <paramref name="input"/> on <paramref name="context"/> and its open
    /// <paramref name="transaction"/>. A plan MUST only read: the preview's transaction is read-only,
    /// but an apply hands over the mutation's read-write transaction before the pipeline has held
    /// the prints and compared the fingerprint, so a write here would bypass those checks.
    /// </summary>
    Task<CollectionImportPlan> PlanAsync(
        CollectionImportPlanInput input,
        CollectionDbContext context,
        DbTransaction transaction,
        CancellationToken cancellationToken);

    /// <summary>Writes a plan the pipeline has held, compared, and found complete.</summary>
    Task<CollectionImportApplied> WriteAsync(
        CollectionImportPlan plan,
        CollectionDbContext context,
        Guid ownerId,
        DateTime now,
        CancellationToken cancellationToken);

    void LogPreviewed(CollectionImportPlan plan, double elapsedMilliseconds);

    void LogApplied(CollectionImportPlan plan, CollectionImportApplied applied, double elapsedMilliseconds);

    /// <summary>A stale or incomplete apply; <paramref name="plan"/> is null when the refusal came before a rebuilt plan.</summary>
    void LogRefused(CollectionImportPlan? plan, string outcome, string reason, double elapsedMilliseconds);
}

/// <summary>What the export pipeline gives a provider's snapshot read: the owner and the export instant (the read transaction's start, whole seconds, UTC).</summary>
internal sealed record CollectionExportInput(Guid OwnerId, DateTime ExportedAt);

/// <summary>Copies a format leaves out for one reason token, such as <c>not_magic</c>.</summary>
internal sealed record CollectionExportLeftOut(string Reason, int Copies);

/// <summary>
/// The export summary (design, Export Summary): the owner's copies, the copies the format
/// writes, and the copies it leaves out by reason, only reasons with a copy, in the format's
/// reason order.
/// </summary>
internal sealed record CollectionExportSummary(int Copies, int CopiesIncluded, IReadOnlyList<CollectionExportLeftOut> LeftOut);

/// <summary>
/// One export in progress on the pipeline's snapshot: the format's writer over its read. The
/// pipeline writes the header, then one item at a time (a backup copy, a CSV row), flushing
/// every <see cref="ICollectionExportProvider.ItemsPerFlush"/> items, then the trailer. Disposing
/// it closes the read.
/// </summary>
internal interface ICollectionExportReader : IAsyncDisposable
{
    /// <summary>The copies the items written so far hold.</summary>
    int CopiesWritten { get; }

    /// <summary>The owner's copies the format leaves out; final once the read is open.</summary>
    int CopiesLeftOut { get; }

    void WriteHeader(IBufferWriter<byte> output);

    /// <summary>Reads and writes the next item; false, writing nothing, when the read is done.</summary>
    ValueTask<bool> WriteNextAsync(IBufferWriter<byte> output, CancellationToken cancellationToken);

    void WriteTrailer(IBufferWriter<byte> output);
}

/// <summary>
/// One export format, registered once in the collection module (design Decision 14). The
/// pipeline owns the snapshot, the headers, the flush cadence and timeout, the abort, and the
/// events; a provider supplies its identity, media type, file name, flush unit, summary, and
/// the snapshot read and writer. The read gets the snapshot transaction and may run reads
/// before its first item (the ManaBox CSV export's label read), then yields items in the
/// format's order through a data reader.
/// </summary>
internal interface ICollectionExportProvider
{
    /// <summary>The path segment that names the format, such as <c>grimoire-backup</c>.</summary>
    string FormatId { get; }

    string DisplayName { get; }

    /// <summary>The export's <c>Content-Type</c>.</summary>
    string MediaType { get; }

    /// <summary>The items written between two flushes.</summary>
    int ItemsPerFlush { get; }

    /// <summary>The <c>Content-Disposition</c> file name for an export at <paramref name="exportedAt"/> (UTC).</summary>
    string FileName(DateTime exportedAt);

    /// <summary>Counts the owner's copies, included and left out, on the snapshot transaction.</summary>
    Task<CollectionExportSummary> SummarizeAsync(
        Guid ownerId,
        CollectionDbContext context,
        DbTransaction transaction,
        CancellationToken cancellationToken);

    /// <summary>Opens the snapshot read and its writer, after the pipeline has sent the headers.</summary>
    Task<ICollectionExportReader> OpenAsync(
        CollectionExportInput input,
        CollectionDbContext context,
        DbTransaction transaction,
        CancellationToken cancellationToken);
}

/// <summary>
/// The registered formats by id, for each direction. Ids match ordinally, so <c>ManaBox-CSV</c>
/// is not <c>manabox-csv</c>. Two providers of one direction with one id fail when the registry
/// is built, which mapping the routes does at startup.
/// </summary>
internal sealed class CollectionFormatRegistry
{
    private readonly Dictionary<string, ICollectionImportProvider> _imports = new(StringComparer.Ordinal);
    private readonly Dictionary<string, ICollectionExportProvider> _exports = new(StringComparer.Ordinal);

    public CollectionFormatRegistry(
        IEnumerable<ICollectionImportProvider> importProviders,
        IEnumerable<ICollectionExportProvider> exportProviders)
    {
        ArgumentNullException.ThrowIfNull(importProviders);
        ArgumentNullException.ThrowIfNull(exportProviders);

        ImportProviders = Index(importProviders, _imports, static provider => provider.FormatId, "import");
        ExportProviders = Index(exportProviders, _exports, static provider => provider.FormatId, "export");
    }

    /// <summary>The import providers in registration order.</summary>
    public IReadOnlyList<ICollectionImportProvider> ImportProviders { get; }

    /// <summary>The export providers in registration order.</summary>
    public IReadOnlyList<ICollectionExportProvider> ExportProviders { get; }

    /// <summary>The largest import request body limit, the import routes' request size limit.</summary>
    public int LargestImportBodyLimitBytes => ImportProviders.Max(static provider => provider.BodyLimitBytes);

    public bool TryGetImport(string formatId, [NotNullWhen(true)] out ICollectionImportProvider? provider) =>
        _imports.TryGetValue(formatId, out provider);

    /// <summary>The provider of a registered id; the route constraint admits no other.</summary>
    public ICollectionImportProvider Import(string formatId) =>
        TryGetImport(formatId, out var provider)
            ? provider
            : throw new InvalidOperationException("The route constraint admits only registered import formats.");

    public bool TryGetExport(string formatId, [NotNullWhen(true)] out ICollectionExportProvider? provider) =>
        _exports.TryGetValue(formatId, out provider);

    /// <summary>The provider of a registered id; the route constraint admits no other.</summary>
    public ICollectionExportProvider Export(string formatId) =>
        TryGetExport(formatId, out var provider)
            ? provider
            : throw new InvalidOperationException("The route constraint admits only registered export formats.");

    private static List<T> Index<T>(IEnumerable<T> providers, Dictionary<string, T> byId, Func<T, string> id, string direction)
    {
        var list = providers.ToList();
        foreach (var provider in list)
        {
            if (!byId.TryAdd(id(provider), provider))
            {
                throw new InvalidOperationException($"Two collection {direction} providers share the format id '{id(provider)}'.");
            }
        }

        return list;
    }
}
