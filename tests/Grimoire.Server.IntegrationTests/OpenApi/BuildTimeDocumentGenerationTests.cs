using System.Diagnostics;
using System.Net;
using System.Net.Sockets;
using System.Text.Json;

namespace Grimoire.Server.IntegrationTests.OpenApi;

/// <summary>
/// Runs the same build-time generator the server build runs
/// (<c>dotnet-getdocument</c> from <c>Microsoft.Extensions.ApiDescription.Server</c>)
/// with every platform connection pointed at a local listener, and proves the run
/// opens no connection: generation starts the host, so any hosted database work would
/// reach the developer's database on every build.
/// </summary>
public sealed class BuildTimeDocumentGenerationTests
{
    private const string GeneratorPackage = "Microsoft.Extensions.ApiDescription.Server";

    [Fact]
    public async Task GeneratingTheDocumentOpensNoDatabaseConnection()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        using var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        var port = ((IPEndPoint)listener.LocalEndpoint).Port;
        var accepted = 0;
        using var stopListening = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        var acceptLoop = Task.Run(async () =>
        {
            try
            {
                while (true)
                {
                    using var client = await listener.AcceptTcpClientAsync(stopListening.Token);
                    Interlocked.Increment(ref accepted);
                }
            }
            catch (Exception exception) when (
                exception is OperationCanceledException or SocketException or ObjectDisposedException)
            {
            }
        }, CancellationToken.None);

        var output = Directory.CreateTempSubdirectory("grimoire-getdocument-");
        try
        {
            var connection =
                $"Host=127.0.0.1;Port={port};Database=grimoire_target;Username=generator;Password=generator-not-a-secret;Timeout=3";
            var result = await RunGeneratorAsync(
                output.FullName,
                new Dictionary<string, string?>
                {
                    ["ConnectionStrings__Platform"] = connection,
                    ["ConnectionStrings__PlatformMigrations"] = connection,
                    ["ConnectionStrings__LegacyCatalog"] = connection
                },
                cancellationToken);

            Assert.True(result.ExitCode == 0, $"getdocument exited {result.ExitCode}:\n{result.Output}");

            var generated = Path.Combine(output.FullName, "grimoire-target.json");
            Assert.True(File.Exists(generated), $"No document was generated:\n{result.Output}");
            using var document = JsonDocument.Parse(await File.ReadAllTextAsync(generated, cancellationToken));
            Assert.StartsWith(
                "3.1.",
                document.RootElement.GetProperty("openapi").GetString(),
                StringComparison.Ordinal);
            Assert.Equal(
                TargetOpenApiDocument.ReadText(),
                await File.ReadAllTextAsync(generated, cancellationToken));

            // The public document is the same run's second document.
            var generatedPublic = Path.Combine(output.FullName, "grimoire-target_public.json");
            Assert.True(File.Exists(generatedPublic), $"No public document was generated:\n{result.Output}");
            Assert.Equal(
                PublicOpenApiDocument.ReadText(),
                await File.ReadAllTextAsync(generatedPublic, cancellationToken));
            Assert.Equal(
                ["grimoire-target.json", "grimoire-target_public.json"],
                Directory.GetFiles(output.FullName, "*.json").Select(Path.GetFileName).Order(StringComparer.Ordinal));
        }
        finally
        {
            await stopListening.CancelAsync();
            listener.Stop();
            await acceptLoop;
            output.Delete(recursive: true);
        }

        Assert.Equal(0, Volatile.Read(ref accepted));
    }

    private static async Task<(int ExitCode, string Output)> RunGeneratorAsync(
        string outputDirectory,
        IReadOnlyDictionary<string, string?> environment,
        CancellationToken cancellationToken)
    {
        var serverAssembly = typeof(Program).Assembly.Location;
        var serverDirectory = Path.GetDirectoryName(serverAssembly)
            ?? throw new InvalidOperationException("Server assembly directory is unavailable.");
        var assetsFile = FindServerAssetsFile();

        var startInfo = new ProcessStartInfo
        {
            FileName = Environment.GetEnvironmentVariable("DOTNET_HOST_PATH") ?? "dotnet",
            WorkingDirectory = serverDirectory,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false
        };
        foreach (var argument in new[]
        {
            FindGenerator(assetsFile),
            "--assembly", serverAssembly,
            "--file-list", Path.Combine(outputDirectory, "files.txt"),
            "--framework", ".NETCoreApp,Version=v11.0",
            "--output", outputDirectory,
            "--project", "Grimoire.Server",
            "--assets-file", assetsFile,
            "--platform", "AnyCPU",
            "--environment", "Production",
            "--file-name", "grimoire-target",
            "--openapi-version", "OpenApi3_1"
        })
        {
            startInfo.ArgumentList.Add(argument);
        }

        foreach (var (key, value) in environment)
        {
            startInfo.Environment[key] = value;
        }

        using var process = Process.Start(startInfo)
            ?? throw new InvalidOperationException("getdocument could not be started.");
        var stdout = process.StandardOutput.ReadToEndAsync(cancellationToken);
        var stderr = process.StandardError.ReadToEndAsync(cancellationToken);

        using var limit = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        limit.CancelAfter(TimeSpan.FromSeconds(120));
        try
        {
            await process.WaitForExitAsync(limit.Token);
        }
        catch (OperationCanceledException)
        {
            process.Kill(entireProcessTree: true);
            throw;
        }

        return (process.ExitCode, $"{await stdout}\n{await stderr}");
    }

    /// <summary>The server project's restore output, found from the test output directory.</summary>
    private static string FindServerAssetsFile()
    {
        for (var directory = new DirectoryInfo(AppContext.BaseDirectory);
            directory is not null;
            directory = directory.Parent)
        {
            var candidate = Path.Combine(
                directory.FullName, "src", "backend", "Grimoire.Server", "obj", "project.assets.json");
            if (File.Exists(candidate))
            {
                return candidate;
            }
        }

        throw new InvalidOperationException("The Grimoire.Server restore output was not found.");
    }

    /// <summary>The generator tool, resolved the way NuGet restored it for the server.</summary>
    private static string FindGenerator(string assetsFile)
    {
        using var assets = JsonDocument.Parse(File.ReadAllText(assetsFile));
        var library = assets.RootElement
            .GetProperty("libraries")
            .EnumerateObject()
            .Single(static entry => entry.Name.StartsWith($"{GeneratorPackage}/", StringComparison.OrdinalIgnoreCase));
        var packagePath = library.Value.GetProperty("path").GetString()
            ?? throw new InvalidOperationException("The generator package path is missing.");

        foreach (var folder in assets.RootElement.GetProperty("packageFolders").EnumerateObject())
        {
            var candidate = Path.Combine(folder.Name, packagePath, "tools", "dotnet-getdocument.dll");
            if (File.Exists(candidate))
            {
                return candidate;
            }
        }

        throw new InvalidOperationException("dotnet-getdocument.dll was not found in any restored package folder.");
    }
}
