using System.Diagnostics;
using Grimoire.GameRules.Compilation;
using Grimoire.Server.Features.Catalog.Contracts;
using Grimoire.Server.Infrastructure.Diagnostics;

namespace Grimoire.Server.Features.Catalog.Internal.Seed;

/// <summary>
/// The one <see cref="ICatalogSupportManifest"/>: it reads <see cref="FileName"/> from the
/// resolved seed directory once per process and parses it with <see cref="SupportManifest.Parse"/>.
/// Concurrent callers of <see cref="EnsureLoadedAsync"/> share that one read. A missing or
/// unreadable file, a malformed one, and one for another parser version or grammar digest each
/// leave the process with <see cref="SupportManifest.Unavailable"/> instead of failing it. The
/// load writes exactly one event: <c>1500</c> when the manifest is available, <c>1501</c> otherwise.
/// </summary>
internal sealed class CatalogSupportManifestLoader : ICatalogSupportManifest
{
    /// <summary>The manifest's file name in the seed directory.</summary>
    public const string FileName = "rules_support_manifest.jsonl";

    private readonly CatalogSeedBundle _seed;
    private readonly ILogger<CatalogSupportManifestLoader> _logger;
    private readonly Lazy<Task<Loaded>> _load;
    private Loaded? _loaded;
    private int _reads;

    public CatalogSupportManifestLoader(CatalogSeedBundle seed, ILogger<CatalogSupportManifestLoader> logger)
    {
        ArgumentNullException.ThrowIfNull(seed);
        ArgumentNullException.ThrowIfNull(logger);
        _seed = seed;
        _logger = logger;
        _load = new Lazy<Task<Loaded>>(() => Task.Run(Load), LazyThreadSafetyMode.ExecutionAndPublication);
    }

    /// <summary>How many times this loader has opened the manifest file; one at most.</summary>
    public int ReadCount => Volatile.Read(ref _reads);

    public SupportManifest Manifest => Current.Manifest;

    public CatalogSupportManifestAvailability Availability => Current.Availability;

    private Loaded Current => Volatile.Read(ref _loaded)
        ?? throw new InvalidOperationException("The support manifest is read only by EnsureLoadedAsync, which has not completed.");

    public async Task EnsureLoadedAsync(CancellationToken cancellationToken)
    {
        // The shared load never observes a caller's token, so one cancelled caller cannot fail
        // the load for the others; a cancelled caller just stops waiting.
        var loaded = await _load.Value.WaitAsync(cancellationToken).ConfigureAwait(false);
        Volatile.Write(ref _loaded, loaded);
    }

    private Loaded Load()
    {
        Interlocked.Increment(ref _reads);
        var started = Stopwatch.GetTimestamp();
        var path = Path.Combine(_seed.Directory, FileName);
        SupportManifestParse parse;
        try
        {
            parse = SupportManifest.Parse(File.ReadLines(path));
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            DiagnosticEvents.SupportManifestUnavailable(
                _logger,
                FileName,
                CatalogSupportManifestAvailabilityTokens.ManifestMissing,
                null,
                null,
                Stopwatch.GetElapsedTime(started).TotalMilliseconds);
            return new Loaded(SupportManifest.Unavailable, CatalogSupportManifestAvailability.ManifestMissing);
        }

        var availability = parse.Availability switch
        {
            SupportManifestAvailability.Available => CatalogSupportManifestAvailability.Available,
            SupportManifestAvailability.ManifestMalformed => CatalogSupportManifestAvailability.ManifestMalformed,
            SupportManifestAvailability.ManifestVersionMismatch => CatalogSupportManifestAvailability.ManifestVersionMismatch,
            _ => throw new InvalidOperationException("Unknown support manifest availability.")
        };
        var elapsed = Stopwatch.GetElapsedTime(started).TotalMilliseconds;
        if (availability == CatalogSupportManifestAvailability.Available)
        {
            var header = parse.Header!;
            DiagnosticEvents.SupportManifestLoaded(_logger, FileName, header.Format, header.ParserVersion, header.Cards, header.Rows, elapsed);
        }
        else
        {
            DiagnosticEvents.SupportManifestUnavailable(
                _logger,
                FileName,
                CatalogSupportManifestAvailabilityTokens.ToToken(availability),
                parse.Header?.ParserVersion,
                parse.Header?.GrammarDigest,
                elapsed);
        }

        return new Loaded(parse.Manifest, availability);
    }

    private sealed record Loaded(SupportManifest Manifest, CatalogSupportManifestAvailability Availability);
}
