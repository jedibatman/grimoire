using System.Diagnostics;
using System.Globalization;
using System.IO.Compression;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Text.Json;
using Grimoire.Server.Features.Catalog.Internal.Scryfall;
using Grimoire.Server.Features.Catalog.Internal.Seed;
using Microsoft.Extensions.Logging.Abstractions;
using static Grimoire.Server.IntegrationTests.Catalog.Ingestion.IngestionTestSupport;

namespace Grimoire.Server.IntegrationTests.Catalog.Ingestion;

/// <summary>
/// Task 4.3, opt-in: <c>catalog-seed-refresh</c> against Phoenix's own
/// <c>SeedBuilder.refresh_mtg_seed/1</c>, both fed the same card file and the same local
/// Scryfall stub. The test runs Phoenix itself with <c>mix run --no-start</c>, pointing
/// <c>SCRYFALL_API_BASE_URL</c> at the stub and the seed paths at a scratch directory through
/// app-env overrides, so no Phoenix file changes. Decoded card, set, and symbology rows and
/// their order must match, and so must every manifest field except <c>generated_at</c> (the
/// clock) and <c>sets_digest</c> (the target hashes the fetched bytes, design Decision 10).
/// </summary>
/// <remarks>
/// Set <c>GRIMOIRE_SEED_COMPARISON_MIX=1</c> with <c>mix</c> on the path. A checkout without
/// its own <c>deps</c> and <c>_build</c> can point <c>MIX_DEPS_PATH</c> and
/// <c>MIX_BUILD_PATH</c> at compiled ones; the test passes its environment through. A copied
/// build directory must keep each <c>lib/*/priv</c> link pointing at the deps it was built
/// from, or NIF-backed deps such as Jaxon fail to load.
/// </remarks>
public sealed class CatalogSeedRefreshPhoenixComparisonTests(ITestOutputHelper output)
{
    private const string OptInVariable = "GRIMOIRE_SEED_COMPARISON_MIX";
    private static readonly string[] UncomparedManifestKeys = ["generated_at", "sets_digest"];
    private static readonly DateTimeOffset StubDate = new(2026, 11, 19, 8, 0, 0, TimeSpan.Zero);

    private const string PhoenixScript = """
        Application.ensure_all_started(:req)
        out = System.fetch_env!("GRIMOIRE_SEED_COMPARISON_OUT")
        catalog = Application.get_env(:grimoire, Grimoire.Catalog, [])
        Application.put_env(:grimoire, Grimoire.Catalog, Keyword.merge(catalog,
          seed_file_path: Path.join(out, "default_cards_seed.json.gz"),
          sets_seed_path: Path.join(out, "sets_seed.json"),
          seed_manifest_path: Path.join(out, "default_cards_seed_manifest.json")))
        symbology = Application.get_env(:grimoire, Grimoire.Catalog.Symbology, [])
        Application.put_env(:grimoire, Grimoire.Catalog.Symbology, Keyword.merge(symbology,
          seed_path: Path.join(out, "symbology_seed.json")))
        {:ok, result} = Grimoire.Catalog.refresh_mtg_seed(from_file: System.fetch_env!("GRIMOIRE_SEED_COMPARISON_CARDS"))
        IO.puts("phoenix seed: #{result.print_count} prints, #{result.oracle_count} oracles, #{result.set_count} sets")
        """;

    public static TheoryData<string> Inputs => new() { "committed-seed", "edge-fixtures" };

    [Theory]
    [MemberData(nameof(Inputs))]
    public async Task TheTargetBundleMatchesPhoenixSeedBuilderOutput(string input)
    {
        if (Environment.GetEnvironmentVariable(OptInVariable) != "1")
        {
            Assert.Skip($"Set {OptInVariable}=1, with mix on the path, to compare with Phoenix's SeedBuilder.");
        }

        var cancellation = TestContext.Current.CancellationToken;
        using var scratch = new ScratchDirectory();
        var (cards, sets, symbology) = Sources(input, scratch);
        await using var stub = RawHttpStub.Start(new Dictionary<string, byte[]>
        {
            ["/sets"] = sets,
            ["/symbology"] = symbology
        }, StubDate);

        var phoenix = scratch.Combine("phoenix");
        Directory.CreateDirectory(phoenix);
        await RunPhoenixAsync(scratch, stub.BaseUrl, cards, phoenix, cancellation);

        var target = scratch.Combine("target");
        using var handler = new SocketsHttpHandler { AutomaticDecompression = DecompressionMethods.All };
        var source = new ScryfallHttpSource(
            new StubHttpClientFactory(handler),
            Options(cacheDirectory: scratch.Combine("cache"), apiBaseUrl: stub.BaseUrl),
            NullLogger<ScryfallHttpSource>.Instance);
        var command = new CatalogSeedRefreshCommand(
            source,
            new FixedTimeProvider(FixedNow),
            NullLogger<CatalogSeedRefreshCommand>.Instance,
            scratch.Combine("symbology-copy.json"));
        await command.RunAsync(new CatalogSeedRefreshArguments(target, cards, UpdateSymbologyCopy: false), cancellation);

        using var phoenixCards = ReadGzip(Path.Combine(phoenix, CatalogSeedBundle.CardsFileName));
        using var targetCards = ReadGzip(Path.Combine(target, CatalogSeedBundle.CardsFileName));
        output.WriteLine($"{input}: {phoenixCards.RootElement.GetArrayLength()} Phoenix cards");
        AssertRowsEqual(phoenixCards, targetCards, "card");
        foreach (var name in new[] { CatalogSeedBundle.SetsFileName, CatalogSeedBundle.SymbologyFileName })
        {
            using var expectedRows = Read(Path.Combine(phoenix, name));
            using var actualRows = Read(Path.Combine(target, name));
            AssertRowsEqual(expectedRows, actualRows, name);
        }

        using var expectedManifest = Read(Path.Combine(phoenix, CatalogSeedBundle.ManifestFileName));
        using var actualManifest = Read(Path.Combine(target, CatalogSeedBundle.ManifestFileName));
        var expected = expectedManifest.RootElement;
        var actual = actualManifest.RootElement;
        Assert.Equal(
            expected.EnumerateObject().Select(property => property.Name).Order(StringComparer.Ordinal),
            actual.EnumerateObject().Select(property => property.Name).Order(StringComparer.Ordinal));
        foreach (var property in expected.EnumerateObject().Where(property => !UncomparedManifestKeys.Contains(property.Name)))
        {
            JsonAssert.SemanticallyEqual(property.Value, actual.GetProperty(property.Name), "manifest " + property.Name);
        }
    }

    /// <summary>The card file and the <c>/sets</c> and <c>/symbology</c> bodies of one input.</summary>
    private static (string Cards, byte[] Sets, byte[] Symbology) Sources(string input, ScratchDirectory scratch)
    {
        var committed = CommittedSeedDirectory();
        var symbology = File.ReadAllBytes(Path.Combine(committed, CatalogSeedBundle.SymbologyFileName));
        if (input == "committed-seed")
        {
            var cards = scratch.Write("cards.json.gz", File.ReadAllBytes(Path.Combine(committed, CatalogSeedBundle.CardsFileName)));
            return (cards, File.ReadAllBytes(Path.Combine(committed, CatalogSeedBundle.SetsFileName)), symbology);
        }

        var fixtures = Path.Combine(RepositoryRoot(), "tests", "Grimoire.Server.IntegrationTests", "Catalog", "Ingestion", "Fixtures");
        var edge = scratch.Write("edge-cards.json", File.ReadAllBytes(Path.Combine(fixtures, "phoenix-edge-cards.json")));
        return (edge, File.ReadAllBytes(Path.Combine(fixtures, "phoenix-edge-sets.json")), symbology);
    }

    private async Task RunPhoenixAsync(ScratchDirectory scratch, string stubUrl, string cards, string outputDirectory, CancellationToken cancellationToken)
    {
        var script = scratch.Write("seed_compare.exs", Encoding.UTF8.GetBytes(PhoenixScript));
        var start = new ProcessStartInfo("mix")
        {
            WorkingDirectory = RepositoryRoot(),
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false
        };
        foreach (var argument in new[] { "run", "--no-start", script })
        {
            start.ArgumentList.Add(argument);
        }

        start.Environment["SCRYFALL_API_BASE_URL"] = stubUrl;
        start.Environment["GRIMOIRE_SEED_COMPARISON_OUT"] = outputDirectory;
        start.Environment["GRIMOIRE_SEED_COMPARISON_CARDS"] = cards;
        start.Environment["GRIMOIRE_CATALOG_CACHE_DIR"] = scratch.Combine("phoenix-cache");

        using var process = Process.Start(start) ?? throw new InvalidOperationException("mix did not start.");
        var stdout = process.StandardOutput.ReadToEndAsync(cancellationToken);
        var stderr = process.StandardError.ReadToEndAsync(cancellationToken);
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        limit.CancelAfter(TimeSpan.FromMinutes(20));
        try
        {
            await process.WaitForExitAsync(limit.Token);
        }
        catch (OperationCanceledException)
        {
            process.Kill(entireProcessTree: true);
            throw;
        }

        output.WriteLine(await stdout);
        Assert.True(process.ExitCode == 0, $"mix run exited {process.ExitCode}:\n{await stderr}");
    }

    private static void AssertRowsEqual(JsonDocument expected, JsonDocument actual, string context)
    {
        Assert.Equal(expected.RootElement.GetArrayLength(), actual.RootElement.GetArrayLength());
        var index = 0;
        foreach (var (left, right) in expected.RootElement.EnumerateArray().Zip(actual.RootElement.EnumerateArray()))
        {
            JsonAssert.SemanticallyEqual(left, right, $"{context} {index++}");
        }
    }

    private static JsonDocument Read(string path) => JsonDocument.Parse(File.ReadAllBytes(path), new JsonDocumentOptions { MaxDepth = 256 });

    private static JsonDocument ReadGzip(string path)
    {
        using var gzip = new GZipStream(File.OpenRead(path), CompressionMode.Decompress);
        return JsonDocument.Parse(gzip, new JsonDocumentOptions { MaxDepth = 256 });
    }

    /// <summary>
    /// A loopback HTTP/1.1 stub with full control of its headers, so both clients see the same
    /// <c>Date</c>: each connection gets one response and is closed.
    /// </summary>
    private sealed class RawHttpStub : IAsyncDisposable
    {
        private readonly TcpListener _listener;
        private readonly IReadOnlyDictionary<string, byte[]> _routes;
        private readonly string _date;
        private readonly CancellationTokenSource _stop = new();
        private readonly Task _loop;

        private RawHttpStub(IReadOnlyDictionary<string, byte[]> routes, DateTimeOffset date)
        {
            _routes = routes;
            _date = date.UtcDateTime.ToString("r", CultureInfo.InvariantCulture);
            _listener = new TcpListener(IPAddress.Loopback, 0);
            _listener.Start();
            BaseUrl = $"http://127.0.0.1:{((IPEndPoint)_listener.LocalEndpoint).Port}";
            _loop = Task.Run(AcceptAsync);
        }

        public string BaseUrl { get; }

        public static RawHttpStub Start(IReadOnlyDictionary<string, byte[]> routes, DateTimeOffset date) => new(routes, date);

        private async Task AcceptAsync()
        {
            while (!_stop.IsCancellationRequested)
            {
                TcpClient client;
                try
                {
                    client = await _listener.AcceptTcpClientAsync(_stop.Token);
                }
                catch (Exception exception) when (exception is OperationCanceledException or ObjectDisposedException or SocketException)
                {
                    return;
                }

                _ = Task.Run(() => RespondAsync(client));
            }
        }

        private async Task RespondAsync(TcpClient client)
        {
            using (client)
            {
                var stream = client.GetStream();
                var request = new StringBuilder();
                var buffer = new byte[4096];
                while (!request.ToString().Contains("\r\n\r\n", StringComparison.Ordinal))
                {
                    var read = await stream.ReadAsync(buffer, _stop.Token);
                    if (read == 0)
                    {
                        return;
                    }

                    request.Append(Encoding.ASCII.GetString(buffer, 0, read));
                }

                var target = request.ToString().Split(' ', 3)[1];
                var path = target.Split('?')[0];
                var found = _routes.TryGetValue(path, out var body);
                body ??= "{\"object\":\"error\"}"u8.ToArray();
                var head = $"HTTP/1.1 {(found ? "200 OK" : "404 Not Found")}\r\nContent-Type: application/json; charset=utf-8\r\n" +
                    $"Content-Length: {body.Length}\r\nDate: {_date}\r\nConnection: close\r\n\r\n";
                await stream.WriteAsync(Encoding.ASCII.GetBytes(head), _stop.Token);
                await stream.WriteAsync(body, _stop.Token);
                await stream.FlushAsync(_stop.Token);
            }
        }

        public async ValueTask DisposeAsync()
        {
            await _stop.CancelAsync();
            _listener.Stop();
            await _loop;
            _stop.Dispose();
        }
    }
}
