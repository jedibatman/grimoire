using Grimoire.Server.Features.Catalog.Internal.Ingestion;

namespace Grimoire.Server.IntegrationTests.Catalog.Ingestion;

/// <summary>
/// Server-local path confinement under <c>Catalog:ImportDirectory</c> (design Decisions
/// 10 and 11).
/// </summary>
public sealed class CatalogImportPathConfinementTests : IDisposable
{
    private readonly ScratchDirectory _scratch = new();
    private readonly string _imports;

    public CatalogImportPathConfinementTests()
    {
        _imports = _scratch.Combine("imports");
        Directory.CreateDirectory(_imports);
        _scratch.Write(Path.Combine("imports", "cards.json"), "[]"u8.ToArray());
        _scratch.Write(Path.Combine("imports", "nested", "sets.json"), "[]"u8.ToArray());
        _scratch.Write("outside.json", "[]"u8.ToArray());
    }

    public void Dispose() => _scratch.Dispose();

    [Fact]
    public void AnAbsoluteRegularFileInsideTheDirectoryIsAccepted()
    {
        Assert.Equal(Path.Combine(_imports, "cards.json"), Confine(Path.Combine(_imports, "cards.json")).CanonicalPath);
        Assert.Equal(Path.Combine(_imports, "nested", "sets.json"), Confine(Path.Combine(_imports, "nested", "sets.json")).CanonicalPath);
    }

    [Fact]
    public void AnUnsetImportDirectoryRefusesEveryPath()
    {
        Assert.Equal(CatalogImportPathRefusal.NotConfigured, CatalogImportPathConfinement.Confine(null, Path.Combine(_imports, "cards.json")).Refusal);
        Assert.Equal(CatalogImportPathRefusal.NotConfigured, CatalogImportPathConfinement.Confine("  ", Path.Combine(_imports, "cards.json")).Refusal);
    }

    [Fact]
    public void AMissingImportDirectoryRefusesEveryPath()
    {
        Assert.Equal(
            CatalogImportPathRefusal.DirectoryMissing,
            CatalogImportPathConfinement.Confine(_scratch.Combine("absent"), Path.Combine(_imports, "cards.json")).Refusal);
        Assert.Equal(
            CatalogImportPathRefusal.DirectoryMissing,
            CatalogImportPathConfinement.Confine("relative/imports", Path.Combine(_imports, "cards.json")).Refusal);
    }

    [Theory]
    [InlineData("cards.json")]
    [InlineData("./cards.json")]
    [InlineData("imports/cards.json")]
    public void ARelativePathIsRefused(string path)
    {
        Assert.Equal(CatalogImportPathRefusal.NotAbsolute, Confine(path).Refusal);
    }

    [Fact]
    public void DotDotSegmentsAreResolvedBeforeTheContainmentCheck()
    {
        Assert.Equal(CatalogImportPathRefusal.OutsideDirectory, Confine(Path.Combine(_imports, "..", "outside.json")).Refusal);
        Assert.Equal(
            Path.Combine(_imports, "cards.json"),
            Confine(Path.Combine(_imports, "nested", "..", "cards.json")).CanonicalPath);
    }

    [Fact]
    public void ASymbolicLinkThatEscapesTheDirectoryIsRefused()
    {
        File.CreateSymbolicLink(Path.Combine(_imports, "escape.json"), _scratch.Combine("outside.json"));
        Directory.CreateSymbolicLink(Path.Combine(_imports, "up"), _scratch.Root);

        Assert.Equal(CatalogImportPathRefusal.OutsideDirectory, Confine(Path.Combine(_imports, "escape.json")).Refusal);
        Assert.Equal(CatalogImportPathRefusal.OutsideDirectory, Confine(Path.Combine(_imports, "up", "outside.json")).Refusal);
    }

    [Fact]
    public void ASymbolicLinkThatStaysInsideResolvesToItsDestination()
    {
        File.CreateSymbolicLink(Path.Combine(_imports, "alias.json"), Path.Combine("nested", "sets.json"));

        Assert.Equal(Path.Combine(_imports, "nested", "sets.json"), Confine(Path.Combine(_imports, "alias.json")).CanonicalPath);
    }

    [Fact]
    public void AnImportDirectoryReachedThroughALinkIsCanonicalized()
    {
        var link = _scratch.Combine("imports-link");
        Directory.CreateSymbolicLink(link, _imports);

        Assert.Equal(
            Path.Combine(_imports, "cards.json"),
            CatalogImportPathConfinement.Confine(link, Path.Combine(_imports, "cards.json")).CanonicalPath);
        Assert.Equal(
            Path.Combine(_imports, "cards.json"),
            CatalogImportPathConfinement.Confine(_imports, Path.Combine(link, "cards.json")).CanonicalPath);
    }

    [Fact]
    public void DirectoriesMissingFilesAndTheDirectoryItselfAreRefused()
    {
        Assert.Equal(CatalogImportPathRefusal.NotRegularFile, Confine(Path.Combine(_imports, "nested")).Refusal);
        Assert.Equal(CatalogImportPathRefusal.NotRegularFile, Confine(Path.Combine(_imports, "absent.json")).Refusal);
        Assert.Equal(CatalogImportPathRefusal.OutsideDirectory, Confine(_imports).Refusal);
        Assert.Equal(CatalogImportPathRefusal.OutsideDirectory, Confine(_imports + "-sibling/cards.json").Refusal);
    }

    [Fact]
    public void ALinkLoopIsRefused()
    {
        File.CreateSymbolicLink(Path.Combine(_imports, "loop-a"), Path.Combine(_imports, "loop-b"));
        File.CreateSymbolicLink(Path.Combine(_imports, "loop-b"), Path.Combine(_imports, "loop-a"));

        Assert.Equal(CatalogImportPathRefusal.NotRegularFile, Confine(Path.Combine(_imports, "loop-a")).Refusal);
    }

    [Fact]
    public void RefusalMessagesNeverEchoThePath()
    {
        var result = Confine(Path.Combine(_imports, "..", "outside.json"));

        Assert.Equal("must be inside the import directory", result.Message);
    }

    private CatalogImportPathResult Confine(string path) => CatalogImportPathConfinement.Confine(_imports, path);
}
