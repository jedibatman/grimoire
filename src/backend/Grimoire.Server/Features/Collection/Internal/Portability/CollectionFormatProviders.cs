using System.Data.Common;
using System.Diagnostics.CodeAnalysis;
using Grimoire.Server.Features.Collection.Contracts;
using Grimoire.Server.Features.Collection.Internal.Persistence;

namespace Grimoire.Server.Features.Collection.Internal.Portability;

/// <summary>What the import pipeline gives a provider's plan: the uploaded file's bytes, the requested mode, the owner, and the mutation clock.</summary>
internal sealed record CollectionImportPlanInput(ReadOnlyMemory<byte> File, string Mode, Guid OwnerId, DateTime Now);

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

    /// <summary>Plans <paramref name="input"/> on <paramref name="transaction"/>, writing nothing.</summary>
    Task<CollectionImportPlan> PlanAsync(CollectionImportPlanInput input, DbTransaction transaction, CancellationToken cancellationToken);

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

/// <summary>
/// The registered formats by id. Ids match ordinally, so <c>ManaBox-CSV</c> is not
/// <c>manabox-csv</c>. Two providers with one id fail when the registry is built, which mapping
/// the routes does at startup.
/// </summary>
internal sealed class CollectionFormatRegistry
{
    private readonly Dictionary<string, ICollectionImportProvider> _imports = new(StringComparer.Ordinal);

    public CollectionFormatRegistry(IEnumerable<ICollectionImportProvider> importProviders)
    {
        ArgumentNullException.ThrowIfNull(importProviders);

        var providers = importProviders.ToList();
        foreach (var provider in providers)
        {
            if (!_imports.TryAdd(provider.FormatId, provider))
            {
                throw new InvalidOperationException($"Two collection import providers share the format id '{provider.FormatId}'.");
            }
        }

        ImportProviders = providers;
    }

    /// <summary>The import providers in registration order.</summary>
    public IReadOnlyList<ICollectionImportProvider> ImportProviders { get; }

    /// <summary>The largest import request body limit, the import routes' request size limit.</summary>
    public int LargestImportBodyLimitBytes => ImportProviders.Max(static provider => provider.BodyLimitBytes);

    public bool TryGetImport(string formatId, [NotNullWhen(true)] out ICollectionImportProvider? provider) =>
        _imports.TryGetValue(formatId, out provider);

    /// <summary>The provider of a registered id; the route constraint admits no other.</summary>
    public ICollectionImportProvider Import(string formatId) =>
        TryGetImport(formatId, out var provider)
            ? provider
            : throw new InvalidOperationException("The route constraint admits only registered import formats.");
}
