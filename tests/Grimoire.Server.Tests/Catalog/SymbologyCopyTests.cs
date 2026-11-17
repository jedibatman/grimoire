using System.Reflection;
using System.Runtime.InteropServices;

namespace Grimoire.Server.Tests.Catalog;

/// <summary>
/// The target-owned symbology copy stays byte-equal to the Phoenix seed until cutover
/// (design Decision 5). Refreshing it means copying the seed again, never editing the copy.
/// </summary>
public sealed class SymbologyCopyTests
{
    private const string SeedPath = "src/priv/catalog/mtg/symbology_seed.json";
    private const string CopyPath = "src/backend/Grimoire.Server/Features/Catalog/Internal/Symbology/symbology.v1.json";
    private const string AccessorType = "Grimoire.Server.Features.Catalog.Internal.Symbology.SymbologyDocument";
    private const string ResourceName = "Grimoire.Server.Features.Catalog.Internal.Symbology.symbology.v1.json";

    private static readonly Assembly ServerAssembly = typeof(Program).Assembly;

    [Fact]
    public void CommittedCopyIsByteEqualToThePhoenixSeed()
    {
        var seed = ReadRepositoryFile(SeedPath);

        Assert.NotEmpty(seed);
        Assert.Equal(seed, ReadRepositoryFile(CopyPath));
    }

    [Fact]
    public void EmbeddedCopyIsByteEqualToThePhoenixSeed()
    {
        using var stream = ServerAssembly.GetManifestResourceStream(ResourceName);
        Assert.NotNull(stream);
        using var embedded = new MemoryStream();
        stream.CopyTo(embedded);

        Assert.Equal(ReadRepositoryFile(SeedPath), embedded.ToArray());
    }

    [Fact]
    public void AccessorReturnsTheEmbeddedBytesAndLoadsThemOnce()
    {
        var property = ServerAssembly
            .GetType(AccessorType, throwOnError: true)!
            .GetProperty("Utf8Json", BindingFlags.Public | BindingFlags.Static);
        Assert.NotNull(property);

        var first = (ReadOnlyMemory<byte>)property.GetValue(null)!;
        var second = (ReadOnlyMemory<byte>)property.GetValue(null)!;

        Assert.Equal(ReadRepositoryFile(SeedPath), first.ToArray());
        Assert.True(MemoryMarshal.TryGetArray(first, out var firstArray));
        Assert.True(MemoryMarshal.TryGetArray(second, out var secondArray));
        Assert.Same(firstArray.Array, secondArray.Array);
    }

    private static byte[] ReadRepositoryFile(string repositoryRelativePath)
    {
        return File.ReadAllBytes(Path.Combine(RepositoryRoot(), repositoryRelativePath));
    }

    /// <summary>The nearest ancestor of the test output that holds the backend solution.</summary>
    private static string RepositoryRoot()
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
}
