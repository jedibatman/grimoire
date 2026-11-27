using System.Security.Cryptography;
using System.Text;
using Grimoire.Server.Features.Catalog.Internal.Ingestion;
using Grimoire.Server.Features.Catalog.Internal.Scryfall;
using Grimoire.Server.Features.Catalog.Internal.Seed;
using Microsoft.Extensions.Logging.Abstractions;
using static Grimoire.Server.IntegrationTests.Catalog.Ingestion.IngestionTestSupport;

namespace Grimoire.Server.IntegrationTests.Catalog.Ingestion;

/// <summary>
/// Source preparation and provenance: live, local-file, and
/// seed sources; a local card file paired with the committed set seed; confinement before
/// any network call; and the set digest over fetched bytes.
/// </summary>
public sealed class CatalogSourcePreparerTests : IDisposable
{
    private static readonly byte[] SetsBody = Encoding.UTF8.GetBytes("{\"data\":[{\"code\":\"ldg\",\"set_type\":\"core\"}]}");

    private readonly ScratchDirectory _scratch = new();
    private readonly FakeScryfallSource _scryfall = new();
    private readonly string _imports;

    public CatalogSourcePreparerTests()
    {
        _imports = _scratch.Combine("imports");
        Directory.CreateDirectory(_imports);
    }

    public void Dispose() => _scratch.Dispose();

    [Fact]
    public async Task ALiveSnapshotRecordsScryfallProvenanceAndTheFetchedSetDigest()
    {
        _scryfall.SetsDate = new DateTimeOffset(2026, 11, 19, 8, 0, 0, TimeSpan.Zero);

        var prepared = await Preparer().PrepareAsync(Snapshot(), TestContext.Current.CancellationToken);

        Assert.Equal(
            new CatalogImportProvenance(
                "snapshot",
                "full_default_cards",
                "https://data.scryfall.io/default-cards/default-cards-20261120.json",
                new DateTimeOffset(2026, 11, 20, 9, 10, 11, TimeSpan.Zero),
                123_456,
                "https://api.scryfall.com/sets",
                _scryfall.SetsDate,
                Convert.ToHexStringLower(SHA256.HashData(SetsBody))),
            prepared.Provenance);
        Assert.Equal(SetsBody, prepared.Sets.FetchedBody!.Value.ToArray());
        Assert.Null(prepared.Cards.FilePath);
        Assert.Equal(0, _scryfall.Downloads);

        // The bulk download happens only when the caller materializes the card file.
        Assert.Equal("/cache/default-cards.json", await Preparer().MaterializeCardFileAsync(prepared, TestContext.Current.CancellationToken));
        Assert.Equal(1, _scryfall.Downloads);
    }

    [Fact]
    public async Task WithoutADateHeaderTheSetUpdateTimeComesFromTheClock()
    {
        var prepared = await Preparer().PrepareAsync(Snapshot(), TestContext.Current.CancellationToken);

        Assert.Equal(new DateTimeOffset(2026, 11, 20, 12, 34, 56, TimeSpan.Zero), prepared.Provenance.SetsUpdatedAt);
    }

    [Fact]
    public async Task ALocalCardFileWithoutASetsFilePairsWithTheCommittedSetSeed()
    {
        var cards = _scratch.Write(Path.Combine("imports", "cards.json"), "[]"u8.ToArray());
        File.SetLastWriteTimeUtc(cards, new DateTime(2026, 3, 4, 5, 6, 7, 890, DateTimeKind.Utc));

        var prepared = await Preparer().PrepareAsync(Snapshot(fromFile: cards), TestContext.Current.CancellationToken);

        Assert.Equal(
            new CatalogImportProvenance(
                "snapshot",
                "full_default_cards",
                "file://" + cards,
                new DateTimeOffset(2026, 3, 4, 5, 6, 7, TimeSpan.Zero),
                2,
                "https://api.scryfall.com/sets",
                new DateTimeOffset(2026, 11, 27, 15, 48, 46, TimeSpan.Zero),
                "694e4fe492a77ab30b7fab78c38b6b98e571a12795f473d325df3a6a1a2083cf"),
            prepared.Provenance);
        Assert.Equal(Path.Combine(CommittedSeedDirectory(), "sets_seed.json"), prepared.Sets.FilePath);
        Assert.Equal(cards, prepared.Cards.FilePath);
        Assert.Equal(0, _scryfall.Calls);
    }

    [Fact]
    public async Task ALocalSetsFileRecordsItsFileDigest()
    {
        var cards = _scratch.Write(Path.Combine("imports", "cards.json"), "[]"u8.ToArray());
        var sets = _scratch.Write(Path.Combine("imports", "sets.json"), SetsBody);

        var prepared = await Preparer().PrepareAsync(Snapshot(fromFile: cards, setsFromFile: sets), TestContext.Current.CancellationToken);

        Assert.Equal("file://" + sets, prepared.Provenance.SetsSourceUri);
        Assert.Equal(Convert.ToHexStringLower(SHA256.HashData(SetsBody)), prepared.Provenance.SetsDigest);
        Assert.Equal(sets, prepared.Sets.FilePath);
        Assert.Equal(1, (await CatalogSourcePreparer.LoadSetsAsync(prepared, TestContext.Current.CancellationToken)).Count);
    }

    /// <summary>
    /// The sets file is read once at preparation: the digest and the set load use the same
    /// bytes, so a file replaced after preparation changes neither.
    /// </summary>
    [Fact]
    public async Task ALocalSetsFileIsReadOnceForBothItsDigestAndItsLoad()
    {
        var cards = _scratch.Write(Path.Combine("imports", "cards.json"), "[]"u8.ToArray());
        var sets = _scratch.Write(Path.Combine("imports", "sets.json"), SetsBody);

        var prepared = await Preparer().PrepareAsync(Snapshot(fromFile: cards, setsFromFile: sets), TestContext.Current.CancellationToken);
        await File.WriteAllTextAsync(sets, "{\"data\":[{\"code\":\"aaa\"},{\"code\":\"bbb\"}]}", TestContext.Current.CancellationToken);

        Assert.Equal(SetsBody, prepared.Sets.FetchedBody!.Value.ToArray());
        Assert.Equal(Convert.ToHexStringLower(SHA256.HashData(SetsBody)), prepared.Provenance.SetsDigest);
        var loaded = await CatalogSourcePreparer.LoadSetsAsync(prepared, TestContext.Current.CancellationToken);
        Assert.Equal(1, loaded.Count);
    }

    /// <summary>
    /// A local card file is confined again immediately before it opens: one swapped for a link
    /// leading outside the import directory after preparation is refused.
    /// </summary>
    [Fact]
    public async Task ALocalCardFileIsConfinedAgainWhenItOpens()
    {
        var cards = _scratch.Write(Path.Combine("imports", "cards.json"), "[]"u8.ToArray());
        var outside = _scratch.Write("outside.json", "[]"u8.ToArray());
        var preparer = Preparer();
        var prepared = await preparer.PrepareAsync(Snapshot(fromFile: cards), TestContext.Current.CancellationToken);
        var path = await preparer.MaterializeCardFileAsync(prepared, TestContext.Current.CancellationToken);

        await using (var stream = preparer.OpenCardFile(prepared, path, out _))
        {
            Assert.Equal(2, stream.Length);
        }

        File.Delete(path);
        File.CreateSymbolicLink(path, outside);

        var refused = Assert.Throws<CatalogSourceRequestException>(() => preparer.OpenCardFile(prepared, path, out _));
        Assert.Equal(("from_file", "must be inside the import directory"), (refused.Field, refused.Message));
    }

    [Fact]
    public async Task ASetsFileAloneKeepsTheLiveCardSource()
    {
        var sets = _scratch.Write(Path.Combine("imports", "sets.json"), SetsBody);

        var prepared = await Preparer().PrepareAsync(Snapshot(setsFromFile: sets), TestContext.Current.CancellationToken);

        Assert.Equal("https://data.scryfall.io/default-cards/default-cards-20261120.json", prepared.Provenance.DownloadUri);
        Assert.Equal("file://" + sets, prepared.Provenance.SetsSourceUri);
        Assert.Equal(1, _scryfall.Calls);
    }

    [Fact]
    public async Task ASeedImportRecordsTheCommittedBundleProvenance()
    {
        var prepared = await Preparer().PrepareAsync(new CatalogSourceRequest("seed", Force: false), TestContext.Current.CancellationToken);

        Assert.Equal(
            new CatalogImportProvenance(
                "seed",
                "full_default_cards",
                "https://data.scryfall.io/default-cards/default-cards-20261127100622.jsonl.gz",
                new DateTimeOffset(2026, 11, 27, 10, 6, 22, TimeSpan.Zero),
                new FileInfo(Path.Combine(CommittedSeedDirectory(), "default_cards_seed.json.gz")).Length,
                "https://api.scryfall.com/sets",
                new DateTimeOffset(2026, 11, 27, 15, 48, 46, TimeSpan.Zero),
                "694e4fe492a77ab30b7fab78c38b6b98e571a12795f473d325df3a6a1a2083cf"),
            prepared.Provenance);
        Assert.Equal(0, _scryfall.Calls);
        Assert.Equal(1069, (await CatalogSourcePreparer.LoadSetsAsync(prepared, TestContext.Current.CancellationToken)).Count);
    }

    [Fact]
    public async Task ASeedManifestWithoutSetProvenanceFallsBackToItsDownloadUri()
    {
        var bundle = _scratch.Combine("bundle");
        _scratch.Write(Path.Combine("bundle", CatalogSeedBundle.CardsFileName), Gzip("[]"u8.ToArray()));
        var setsPath = _scratch.Write(Path.Combine("bundle", CatalogSeedBundle.SetsFileName), SetsBody);
        _scratch.Write(Path.Combine("bundle", CatalogSeedBundle.ManifestFileName), Encoding.UTF8.GetBytes(
            "{\"download_uri\":\"https://example.test/no-set-provenance.json\",\"generated_at\":\"2026-01-02T03:04:05Z\",\"selection\":null}"));

        var prepared = await Preparer(new CatalogSeedBundle(bundle)).PrepareAsync(new CatalogSourceRequest("seed", Force: false), TestContext.Current.CancellationToken);

        Assert.Equal("https://example.test/no-set-provenance.json", prepared.Provenance.DownloadUri);
        Assert.Null(prepared.Provenance.SourceUpdatedAt);
        Assert.Null(prepared.Provenance.Selection);
        Assert.Equal(CatalogSourcePreparer.LocalSeedSetsUri, prepared.Provenance.SetsSourceUri);
        Assert.Equal(new DateTimeOffset(2026, 1, 2, 3, 4, 5, TimeSpan.Zero), prepared.Provenance.SetsUpdatedAt);
        Assert.Equal(CatalogSourcePreparer.FileDigest(setsPath), prepared.Provenance.SetsDigest);
    }

    [Theory]
    [InlineData(true, false, "from_file")]
    [InlineData(false, true, "sets_from_file")]
    public async Task ASeedRequestWithAFileOverrideIsRejected(bool cards, bool sets, string field)
    {
        var path = _scratch.Write(Path.Combine("imports", "cards.json"), "[]"u8.ToArray());
        var request = new CatalogSourceRequest("seed", Force: false, cards ? path : null, sets ? path : null);

        var error = await Assert.ThrowsAsync<CatalogSourceRequestException>(() => Preparer().PrepareAsync(request, TestContext.Current.CancellationToken));

        Assert.Equal(field, error.Field);
    }

    [Fact]
    public async Task AnUnconfinedFileIsRefusedBeforeAnyNetworkCall()
    {
        var outside = _scratch.Write("outside.json", "[]"u8.ToArray());

        var error = await Assert.ThrowsAsync<CatalogSourceRequestException>(() =>
            Preparer().PrepareAsync(Snapshot(setsFromFile: outside), TestContext.Current.CancellationToken));

        Assert.Equal("sets_from_file", error.Field);
        Assert.Equal("must be inside the import directory", error.Message);
        Assert.Equal(0, _scryfall.Calls);
    }

    [Fact]
    public async Task WithoutAnImportDirectoryEveryServerLocalPathIsRefused()
    {
        var cards = _scratch.Write(Path.Combine("imports", "cards.json"), "[]"u8.ToArray());
        var preparer = new CatalogSourcePreparer(
            _scryfall,
            Options(importDirectory: null),
            new CatalogSeedBundle(CommittedSeedDirectory()),
            new FixedTimeProvider(FixedNow),
            NullLogger<CatalogSourcePreparer>.Instance);

        var error = await Assert.ThrowsAsync<CatalogSourceRequestException>(() =>
            preparer.PrepareAsync(Snapshot(fromFile: cards), TestContext.Current.CancellationToken));

        Assert.Equal("from_file", error.Field);
    }

    [Fact]
    public async Task AMalformedSourceTimestampFailsPreparation()
    {
        _scryfall.UpdatedAt = "2026-11-20T09:10:11";

        await Assert.ThrowsAsync<FormatException>(() => Preparer().PrepareAsync(Snapshot(), TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task AMissingSourceTimestampIsRecordedAsMissing()
    {
        _scryfall.UpdatedAt = null;

        var prepared = await Preparer().PrepareAsync(Snapshot(), TestContext.Current.CancellationToken);

        Assert.Null(prepared.Provenance.SourceUpdatedAt);
    }

    [Fact]
    public void TheSeedDirectoryDefaultsToTheRepositoryBundleOnTheHostAndTheImageCopyElsewhere()
    {
        var serverProject = Path.Combine(RepositoryRoot(), "src", "backend", "Grimoire.Server");

        Assert.Equal(CommittedSeedDirectory(), CatalogSeedDirectory.Resolve(null, serverProject));
        Assert.Equal(CatalogSeedDirectory.ImageDefault, CatalogSeedDirectory.Resolve(null, _scratch.Root));
        Assert.Equal(_scratch.Combine("custom"), CatalogSeedDirectory.Resolve("custom", _scratch.Root));
    }

    private static CatalogSourceRequest Snapshot(string? fromFile = null, string? setsFromFile = null) =>
        new("snapshot", Force: false, fromFile, setsFromFile);

    private CatalogSourcePreparer Preparer(CatalogSeedBundle? bundle = null)
    {
        return new CatalogSourcePreparer(
            _scryfall,
            Options(importDirectory: _imports),
            bundle ?? new CatalogSeedBundle(CommittedSeedDirectory()),
            new FixedTimeProvider(FixedNow),
            NullLogger<CatalogSourcePreparer>.Instance);
    }

    private sealed class FakeScryfallSource : IScryfallSource
    {
        public DateTimeOffset? SetsDate { get; set; }

        public string? UpdatedAt { get; set; } = "2026-11-20T09:10:11.654+00:00";

        public int Calls { get; private set; }

        public int Downloads { get; private set; }

        public Task<ScryfallBulkDataset> FetchBulkDatasetAsync(string datasetType, CancellationToken cancellationToken)
        {
            Calls++;
            return Task.FromResult(new ScryfallBulkDataset(
                datasetType,
                "https://data.scryfall.io/default-cards/default-cards-20261120.json",
                UpdatedAt,
                123_456,
                default));
        }

        public Task<ScryfallFetchedDocument> FetchSetsAsync(CancellationToken cancellationToken)
        {
            Calls++;
            return Task.FromResult(new ScryfallFetchedDocument(
                "https://api.scryfall.com/sets",
                SetsBody,
                SetsDate,
                Convert.ToHexStringLower(SHA256.HashData(SetsBody))));
        }

        public Task<ScryfallFetchedDocument> FetchSymbologyAsync(CancellationToken cancellationToken) =>
            throw new NotSupportedException();

        public Task<ScryfallCachedBulkFile> EnsureBulkFileAsync(ScryfallBulkDataset dataset, CancellationToken cancellationToken)
        {
            Downloads++;
            return Task.FromResult(new ScryfallCachedBulkFile("/cache/default-cards.json", Reused: false));
        }
    }
}
