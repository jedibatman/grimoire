using System.Net;
using System.Security.Cryptography;
using System.Text;
using Grimoire.Server.Features.Catalog.Internal.Ingestion;
using Grimoire.Server.Features.Catalog.Internal.Scryfall;
using Microsoft.Extensions.Logging.Abstractions;
using static Grimoire.Server.IntegrationTests.Catalog.Ingestion.IngestionTestSupport;

namespace Grimoire.Server.IntegrationTests.Catalog.Ingestion;

/// <summary>
/// The Scryfall source over a stubbed handler: Phoenix's headers, base URL, and error
/// semantics; the set digest over the fetched bytes (design Decision 10); and the cache
/// download through a <c>.part</c> file with unvalidated reuse (design Decision 7).
/// </summary>
public sealed class ScryfallHttpSourceTests : IDisposable
{
    private static readonly DateTimeOffset ResponseDate = new(2026, 11, 19, 8, 0, 0, TimeSpan.Zero);
    private static readonly byte[] SetsBody = Encoding.UTF8.GetBytes("{\"object\":\"list\",\"data\":[{\"code\":\"ldg\"}],  \"has_more\":false}");

    private readonly ScratchDirectory _scratch = new();
    private readonly StubScryfallHandler _handler = new();

    public void Dispose() => _scratch.Dispose();

    [Fact]
    public async Task RequestsCarryPhoenixHeadersAgainstTheConfiguredBaseUrl()
    {
        _handler.Json("/sets", SetsBody, ResponseDate);
        var source = Source(apiBaseUrl: "http://127.0.0.1:9/api/v1");

        var document = await source.FetchSetsAsync(TestContext.Current.CancellationToken);

        var request = Assert.Single(_handler.Requests);
        // URI.merge/2 semantics: the absolute path replaces the base path.
        Assert.Equal("http://127.0.0.1:9/sets", request.RequestUri!.AbsoluteUri);
        Assert.Equal("http://127.0.0.1:9/sets", document.SourceUri);
        Assert.Equal(ScryfallClientOptions.DefaultUserAgent, request.Headers.NonValidated["user-agent"].ToString());
        Assert.Equal(ScryfallHttpSource.AcceptHeader, request.Headers.NonValidated["accept"].ToString());
    }

    [Fact]
    public async Task TheSetDigestIsTheSha256OfTheFetchedBytes()
    {
        _handler.Json("/sets", SetsBody, ResponseDate.AddMilliseconds(0));

        var document = await Source().FetchSetsAsync(TestContext.Current.CancellationToken);

        Assert.Equal(SetsBody, document.Body.ToArray());
        Assert.Equal(Convert.ToHexStringLower(SHA256.HashData(SetsBody)), document.Sha256);
        Assert.Equal(SetsBody.Length, document.Size);
        Assert.Equal(ResponseDate, document.ResponseDate);
    }

    [Fact]
    public async Task AMissingDateHeaderIsReportedAsMissing()
    {
        _handler.Json("/symbology", "[]"u8.ToArray());

        var document = await Source().FetchSymbologyAsync(TestContext.Current.CancellationToken);

        Assert.Null(document.ResponseDate);
    }

    [Theory]
    [InlineData("/sets", "{\"object\":\"error\"}")]
    [InlineData("/sets", "not json")]
    [InlineData("/symbology", "{\"data\":{}}")]
    public async Task AnUnexpectedRowsShapeFails(string path, string body)
    {
        _handler.Json(path, Encoding.UTF8.GetBytes(body));
        var source = Source();

        await Assert.ThrowsAsync<ScryfallSourceException>(() => path == "/sets"
            ? source.FetchSetsAsync(TestContext.Current.CancellationToken)
            : source.FetchSymbologyAsync(TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task BulkMetadataSelectsTheRequestedDatasetType()
    {
        _handler.Json("/bulk-data", Encoding.UTF8.GetBytes("""
            {"object":"list","data":[
              {"type":"oracle_cards","download_uri":"https://data.example.test/oracle.json"},
              {"type":"default_cards","download_uri":"https://data.example.test/default-cards-1.json","updated_at":"2026-06-01T21:36:01.654+00:00","size":512}
            ]}
            """));

        var dataset = await Source().FetchBulkDatasetAsync("default_cards", TestContext.Current.CancellationToken);

        Assert.Equal("https://data.example.test/default-cards-1.json", dataset.DownloadUri);
        Assert.Equal("2026-06-01T21:36:01.654+00:00", dataset.UpdatedAt);
        Assert.Equal(512, dataset.Size);
        Assert.Contains("\"size\":512", Encoding.UTF8.GetString(dataset.MetadataJson.Span), StringComparison.Ordinal);
    }

    /// <summary>Design Decision 10, "Scryfall bulk format": the URI and size are read as one pair.</summary>
    [Theory]
    [InlineData("""{"type":"default_cards","jsonl_download_uri":"https://data.example.test/d.jsonl.gz","compressed_size":81,"updated_at":"u"}""", "https://data.example.test/d.jsonl.gz", 81L)]
    [InlineData("""{"type":"default_cards","download_uri":"https://data.example.test/d.json","size":512,"jsonl_download_uri":"https://data.example.test/d.jsonl.gz","compressed_size":81}""", "https://data.example.test/d.json", 512L)]
    [InlineData("""{"type":"default_cards","download_uri":" ","size":512,"jsonl_download_uri":"https://data.example.test/d.jsonl.gz","compressed_size":81}""", "https://data.example.test/d.jsonl.gz", 81L)]
    [InlineData("""{"type":"default_cards","jsonl_download_uri":"https://data.example.test/d.jsonl.gz","size":512}""", "https://data.example.test/d.jsonl.gz", null)]
    [InlineData("""{"type":"default_cards","compressed_size":81}""", null, null)]
    public async Task BulkMetadataPairsTheDownloadUriWithItsSize(string row, string? uri, long? size)
    {
        _handler.Json("/bulk-data", Encoding.UTF8.GetBytes($"{{\"object\":\"list\",\"data\":[{row}]}}"));

        var dataset = await Source().FetchBulkDatasetAsync("default_cards", TestContext.Current.CancellationToken);

        Assert.Equal((uri, size), (dataset.DownloadUri, dataset.Size));
    }

    [Fact]
    public async Task AMissingDatasetTypeFailsWithPhoenixMessage()
    {
        _handler.Json("/bulk-data", "{\"data\":[{\"type\":\"oracle_cards\"}]}"u8.ToArray());

        var error = await Assert.ThrowsAsync<ScryfallSourceException>(() =>
            Source().FetchBulkDatasetAsync("default_cards", TestContext.Current.CancellationToken));

        Assert.Equal("Scryfall bulk dataset \"default_cards\" was not found", error.Message);
    }

    [Fact]
    public async Task ANonSuccessStatusFails()
    {
        _handler.Json("/bulk-data", "{\"object\":\"error\"}"u8.ToArray(), status: HttpStatusCode.ServiceUnavailable);

        var error = await Assert.ThrowsAsync<ScryfallSourceException>(() =>
            Source().FetchBulkDatasetAsync("default_cards", TestContext.Current.CancellationToken));

        Assert.Contains("503", error.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task TheBulkFileDownloadsThroughAPartFileAndIsThenReusedUnvalidated()
    {
        var body = Encoding.UTF8.GetBytes("[{\"id\":\"x\"}]");
        string? partSeenDuringDownload = null;
        var cache = _scratch.Combine("cache");
        _handler.Route("/default-cards/default-cards-20260601.json", _ => new HttpResponseMessage(HttpStatusCode.OK)
        {
            Content = new StreamContent(new ObservingStream(body, () =>
                partSeenDuringDownload ??= Directory.GetFiles(cache).Select(Path.GetFileName).SingleOrDefault()))
        });
        var dataset = new ScryfallBulkDataset("default_cards", "https://data.example.test/default-cards/default-cards-20260601.json", null, null, default);
        var source = Source(cacheDirectory: cache);

        var first = await source.EnsureBulkFileAsync(dataset, TestContext.Current.CancellationToken);
        File.WriteAllText(first.Path, "corrupt");
        var second = await source.EnsureBulkFileAsync(dataset, TestContext.Current.CancellationToken);

        Assert.False(first.Reused);
        Assert.Equal(Path.Combine(cache, "default-cards-20260601.json"), first.Path);
        Assert.Equal("default-cards-20260601.json.part", partSeenDuringDownload);
        Assert.True(second.Reused);
        Assert.Equal("corrupt", File.ReadAllText(second.Path));
        Assert.Single(_handler.Requests);
        Assert.Equal(["default-cards-20260601.json"], Directory.GetFiles(cache).Select(Path.GetFileName));
    }

    [Fact]
    public async Task AJsonLinesBulkFileIsCachedUnderItsOwnName()
    {
        var body = IngestionTestSupport.Gzip("{\"id\":\"x\"}\n"u8.ToArray());
        var cache = _scratch.Combine("cache");
        _handler.Route("/default-cards/default-cards-20261121100620.jsonl.gz", _ => new HttpResponseMessage(HttpStatusCode.OK)
        {
            Content = new ByteArrayContent(body)
        });
        var dataset = new ScryfallBulkDataset("default_cards", "https://data.example.test/default-cards/default-cards-20261121100620.jsonl.gz", null, null, default);

        var file = await Source(cacheDirectory: cache).EnsureBulkFileAsync(dataset, TestContext.Current.CancellationToken);

        Assert.Equal(Path.Combine(cache, "default-cards-20261121100620.jsonl.gz"), file.Path);
        Assert.Equal(body, File.ReadAllBytes(file.Path));
        Assert.Equal(CatalogCardFileFormat.JsonLines, CatalogCardFileReader.FormatOf(file.Path));
    }

    [Fact]
    public async Task AFailedDownloadLeavesNoCacheFile()
    {
        var cache = _scratch.Combine("cache");
        _handler.Route("/broken.json", _ => new HttpResponseMessage(HttpStatusCode.NotFound) { Content = new StringContent("<html>") });

        await Assert.ThrowsAsync<ScryfallSourceException>(() => Source(cacheDirectory: cache).EnsureBulkFileAsync(
            new ScryfallBulkDataset("default_cards", "https://data.example.test/broken.json", null, null, default),
            TestContext.Current.CancellationToken));

        Assert.Empty(Directory.GetFiles(cache));
    }

    [Theory]
    [InlineData("http://data.example.test/default-cards.json")]
    [InlineData("not a url")]
    [InlineData(null)]
    public async Task TheDownloadUriMustUseHttps(string? uri)
    {
        var error = await Assert.ThrowsAsync<ScryfallSourceException>(() => Source(cacheDirectory: _scratch.Combine("cache")).EnsureBulkFileAsync(
            new ScryfallBulkDataset("default_cards", uri, null, null, default),
            TestContext.Current.CancellationToken));

        Assert.Equal("Scryfall URLs must use HTTPS.", error.Message);
        Assert.Empty(_handler.Requests);
    }

    private ScryfallHttpSource Source(string apiBaseUrl = ScryfallClientOptions.DefaultApiBaseUrl, string? cacheDirectory = null)
    {
        return new ScryfallHttpSource(
            new StubHttpClientFactory(_handler),
            Options(cacheDirectory: cacheDirectory ?? _scratch.Combine("cache"), apiBaseUrl: apiBaseUrl),
            NullLogger<ScryfallHttpSource>.Instance);
    }
}

/// <summary>A body stream that runs a callback before each read.</summary>
internal sealed class ObservingStream(byte[] bytes, Action beforeRead) : MemoryStream(bytes)
{
    public override int Read(byte[] buffer, int offset, int count)
    {
        beforeRead();
        return base.Read(buffer, offset, count);
    }

    public override ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default)
    {
        beforeRead();
        return base.ReadAsync(buffer, cancellationToken);
    }

    public override Task<int> ReadAsync(byte[] buffer, int offset, int count, CancellationToken cancellationToken)
    {
        beforeRead();
        return base.ReadAsync(buffer, offset, count, cancellationToken);
    }
}
