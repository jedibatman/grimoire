using System.IO.Compression;
using System.Net;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Grimoire.Server.Features.Catalog.Internal.Ingestion;
using Grimoire.Server.Features.Catalog.Internal.Scryfall;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

namespace Grimoire.Server.IntegrationTests.Catalog.Ingestion;

/// <summary>Fixture builders, fakes, and paths shared by the ingestion tests.</summary>
internal static class IngestionTestSupport
{
    public static readonly DateTimeOffset FixedNow = new(2026, 11, 20, 12, 34, 56, 789, TimeSpan.Zero);

    /// <summary>The nearest ancestor of the test output that holds the backend solution.</summary>
    public static string RepositoryRoot()
    {
        for (var directory = new DirectoryInfo(AppContext.BaseDirectory); directory is not null; directory = directory.Parent)
        {
            if (File.Exists(Path.Combine(directory.FullName, "src", "backend", "Grimoire.slnx")))
            {
                return directory.FullName;
            }
        }

        throw new InvalidOperationException("No ancestor of the test output holds src/backend/Grimoire.slnx.");
    }

    public static string CommittedSeedDirectory() =>
        Path.Combine(RepositoryRoot(), "src", "catalog-seed", "mtg");

    /// <summary>
    /// Three real Scryfall payloads, unchanged from <c>default-cards-20261127100622.jsonl.gz</c>:
    /// the reversible Overgrown Tomb ECL 350 and Estrid, the Masked SLD 1327, and the ordinary
    /// Estrid, the Masked C18 40. Reversible prints carry <c>oracle_id</c> only on their faces.
    /// </summary>
    public static JsonObject[] ReversibleCards() =>
        [.. JsonNode.Parse(File.ReadAllText(Path.Combine(RepositoryRoot(), "tests", "Fixtures", "catalog", "reversible-cards", "payloads.json")))!
            .AsArray()
            .Select(static card => card!.AsObject())];

    /// <summary>The ids of <see cref="ReversibleCards"/>, in fixture order, and their Oracle IDs.</summary>
    public static class ReversibleIds
    {
        public const string OvergrownTombEcl350 = "307fdde3-43f6-4d80-884a-4a85314ab8e4";
        public const string OvergrownTombOracle = "975ec9a3-6f20-4177-8211-82526e092538";
        public const string EstridSld1327 = "a724ebbc-0f77-42e9-95e0-b3e7cb130148";
        public const string EstridC18 = "3340b83e-72dc-42e2-9f93-92f732c047df";
        public const string EstridOracle = "7cf1fa2e-1572-4d9d-8e93-e49016b34458";
    }

    /// <summary>A minimal valid card; <paramref name="extra"/> adds or replaces fields (a null value removes one).</summary>
    public static JsonObject Card(
        string id,
        string oracleId,
        string name = "Card",
        string set = "ldg",
        string collectorNumber = "1",
        IDictionary<string, JsonNode?>? extra = null)
    {
        var card = new JsonObject
        {
            ["object"] = "card",
            ["id"] = id,
            ["oracle_id"] = oracleId,
            ["name"] = name,
            ["set"] = set,
            ["collector_number"] = collectorNumber
        };
        foreach (var (key, value) in extra ?? new Dictionary<string, JsonNode?>())
        {
            if (value is null)
            {
                card.Remove(key);
            }
            else
            {
                card[key] = value;
            }
        }

        return card;
    }

    public static JsonObject Set(string code, string setType = "expansion", string? parent = null, string? name = null)
    {
        var set = new JsonObject
        {
            ["object"] = "set",
            ["id"] = Guid.NewGuid().ToString(),
            ["code"] = code,
            ["name"] = name ?? code.ToUpperInvariant() + " Set",
            ["set_type"] = setType,
            ["released_at"] = "2025-01-01",
            ["icon_svg_uri"] = $"https://svgs.example.test/sets/{code}.svg",
            ["search_uri"] = $"https://api.example.test/cards/search?q=e:{code}",
            ["card_count"] = 10,
            ["digital"] = false
        };
        if (parent is not null)
        {
            set["parent_set_code"] = parent;
        }

        return set;
    }

    public static byte[] JsonArray(IEnumerable<JsonNode> items)
    {
        return Encoding.UTF8.GetBytes(new JsonArray([.. items.Select(static item => item.DeepClone())]).ToJsonString());
    }

    /// <summary>JSON Lines: each item compact on its own line, as Scryfall's bulk files are.</summary>
    public static byte[] JsonLines(IEnumerable<JsonNode> items) =>
        Encoding.UTF8.GetBytes(string.Concat(items.Select(static item => item.ToJsonString() + "\n")));

    public static byte[] Gzip(byte[] bytes)
    {
        using var output = new MemoryStream();
        using (var gzip = new GZipStream(output, CompressionLevel.Fastest, leaveOpen: true))
        {
            gzip.Write(bytes);
        }

        return output.ToArray();
    }

    public static CatalogResolvedSets Sets(params JsonObject[] sets) => CatalogSetResolver.Load(JsonArray(sets));

    public static async Task<(CatalogStreamResult Result, List<NormalizedCatalogPrint> Rows)> StreamAsync(
        byte[] cards,
        CatalogResolvedSets sets,
        CatalogCardFileFormat format = CatalogCardFileFormat.JsonArray)
    {
        var sink = new RecordingSink();
        var result = await CatalogCardStreamProcessor.ProcessAsync(
            new MemoryStream(cards),
            format,
            sets,
            sink,
            NullLogger.Instance,
            TestContext.Current.CancellationToken);
        return (result, sink.Rows);
    }

    public static IOptions<CatalogIngestionOptions> Options(
        string? importDirectory = null,
        string? cacheDirectory = null,
        string apiBaseUrl = ScryfallClientOptions.DefaultApiBaseUrl)
    {
        return Microsoft.Extensions.Options.Options.Create(new CatalogIngestionOptions
        {
            ImportDirectory = importDirectory,
            CacheDirectory = cacheDirectory,
            Scryfall = new ScryfallClientOptions { ApiBaseUrl = apiBaseUrl }
        });
    }

    /// <summary>A sink that records each row with its payload copied, since the lent bytes are reused.</summary>
    public sealed class RecordingSink : ICatalogPrintSink
    {
        public List<NormalizedCatalogPrint> Rows { get; } = [];

        public List<int> Ordinals { get; } = [];

        public ValueTask WriteAsync(NormalizedCatalogPrint row, int sourceOrdinal, CancellationToken cancellationToken)
        {
            Rows.Add(row with { Payload = row.Payload.ToArray() });
            Ordinals.Add(sourceOrdinal);
            return ValueTask.CompletedTask;
        }
    }
}

/// <summary>A clock fixed at one instant.</summary>
internal sealed class FixedTimeProvider(DateTimeOffset now) : TimeProvider
{
    public override DateTimeOffset GetUtcNow() => now;
}

/// <summary>A stream that returns at most a few bytes per read, to split tokens across buffer fills.</summary>
internal sealed class TricklingStream(byte[] bytes, int chunk) : Stream
{
    private int _position;

    public override bool CanRead => true;

    public override bool CanSeek => false;

    public override bool CanWrite => false;

    public override long Length => bytes.Length;

    public override long Position
    {
        get => _position;
        set => throw new NotSupportedException();
    }

    public override int Read(byte[] buffer, int offset, int count)
    {
        var length = Math.Min(Math.Min(count, chunk), bytes.Length - _position);
        Array.Copy(bytes, _position, buffer, offset, length);
        _position += length;
        return length;
    }

    public override ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default)
    {
        var length = Math.Min(Math.Min(buffer.Length, chunk), bytes.Length - _position);
        bytes.AsMemory(_position, length).CopyTo(buffer);
        _position += length;
        return ValueTask.FromResult(length);
    }

    public override void Flush()
    {
    }

    public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();

    public override void SetLength(long value) => throw new NotSupportedException();

    public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
}

/// <summary>An in-memory Scryfall: fixed responses by path, recording every request.</summary>
internal sealed class StubScryfallHandler : HttpMessageHandler
{
    private readonly Dictionary<string, Func<HttpRequestMessage, HttpResponseMessage>> _routes = new(StringComparer.Ordinal);

    public List<HttpRequestMessage> Requests { get; } = [];

    public StubScryfallHandler Json(string pathAndQuery, byte[] body, DateTimeOffset? date = null, HttpStatusCode status = HttpStatusCode.OK)
    {
        _routes[pathAndQuery] = _ =>
        {
            var response = new HttpResponseMessage(status) { Content = new ByteArrayContent(body) };
            response.Content.Headers.ContentType = new System.Net.Http.Headers.MediaTypeHeaderValue("application/json");
            response.Headers.Date = date;
            return response;
        };
        return this;
    }

    public StubScryfallHandler Route(string pathAndQuery, Func<HttpRequestMessage, HttpResponseMessage> respond)
    {
        _routes[pathAndQuery] = respond;
        return this;
    }

    protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        Requests.Add(request);
        return Task.FromResult(_routes.TryGetValue(request.RequestUri!.AbsolutePath, out var respond)
            ? respond(request)
            : new HttpResponseMessage(HttpStatusCode.NotFound));
    }
}

/// <summary>An <see cref="IHttpClientFactory"/> over one handler.</summary>
internal sealed class StubHttpClientFactory(HttpMessageHandler handler) : IHttpClientFactory
{
    public HttpClient CreateClient(string name) => new(handler, disposeHandler: false);
}

/// <summary>A scratch directory removed after the test.</summary>
internal sealed class ScratchDirectory : IDisposable
{
    public ScratchDirectory()
    {
        // Resolve /tmp-style links up front so canonical paths compare equal.
        var root = CatalogImportPathConfinement.Canonicalize(Path.GetTempPath())!;
        Root = Path.Combine(root, "grimoire-ingestion-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(Root);
    }

    public string Root { get; }

    public string Combine(params string[] parts) => Path.Combine([Root, .. parts]);

    public string Write(string relativePath, byte[] bytes)
    {
        var path = Combine(relativePath);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllBytes(path, bytes);
        return path;
    }

    public void Dispose()
    {
        try
        {
            Directory.Delete(Root, recursive: true);
        }
        catch (IOException)
        {
        }
    }
}

/// <summary>Reads JSON values for assertions.</summary>
internal static class JsonAssert
{
    public static void SemanticallyEqual(JsonElement expected, JsonElement actual, string context)
    {
        Assert.True(JsonElement.DeepEquals(expected, actual), $"{context}: decoded JSON differs.");
    }
}
