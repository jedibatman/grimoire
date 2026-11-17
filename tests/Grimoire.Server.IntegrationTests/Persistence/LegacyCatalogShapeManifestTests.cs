using Grimoire.Server.Features.Catalog.Internal.Persistence;
using Grimoire.Server.Infrastructure.Persistence.LegacyCatalog;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Metadata;

namespace Grimoire.Server.IntegrationTests.Persistence;

/// <summary>Database-free checks of the v2 legacy catalog manifest and its EF mapping.</summary>
public sealed class LegacyCatalogShapeManifestTests
{
    [Fact]
    public void ManifestVersionComesFromTheEmbeddedV2Resource()
    {
        var resources = typeof(LegacyCatalogShape).Assembly
            .GetManifestResourceNames()
            .Where(static name => name.Contains(".LegacyCatalogShape.", StringComparison.Ordinal))
            .ToArray();

        var resource = Assert.Single(resources);
        Assert.EndsWith(".LegacyCatalogShape.v2.json", resource, StringComparison.Ordinal);
        Assert.Equal("v2", LegacyCatalogShape.ManifestVersion);
        Assert.Equal("v2", LegacyCatalogShape.Manifest.Version);
    }

    [Fact]
    public void FingerprintIsDeterministicAndOrderIndependent()
    {
        var first = LegacyCatalogShapeManifest.Load();
        var second = LegacyCatalogShapeManifest.Load();

        Assert.Matches("^[0-9a-f]{64}$", first.Fingerprint);
        Assert.Equal(first.Fingerprint, second.Fingerprint);
        Assert.Equal(LegacyCatalogShape.ExpectedFingerprint, first.Fingerprint);
        Assert.Equal(
            LegacyCatalogShapeManifest.ComputeFingerprint(["b", "a", "c"]),
            LegacyCatalogShapeManifest.ComputeFingerprint(["c", "b", "a"]));
    }

    [Fact]
    public void CatalogSetsContributesExactlyItsFourReadColumns()
    {
        var manifest = LegacyCatalogShape.Manifest;

        Assert.Equal(
            ["catalog_imports", "catalog_oracle_cards", "catalog_prints", "catalog_sets"],
            manifest.TableNames.Order(StringComparer.Ordinal));
        Assert.Equal(
            ["code|character varying(255)|False", "icon_svg_uri|character varying(255)|True",
             "name|character varying(255)|False", "released_at|date|True"],
            manifest.Columns
                .Where(static column => column.Table == "catalog_sets")
                .Select(static column => $"{column.Name}|{column.StoreType}|{column.Nullable}")
                .Order(StringComparer.Ordinal));
        Assert.Contains(
            manifest.PrimaryKeys,
            static key => key.Table == "catalog_sets" && key.Columns.SequenceEqual(["code"]));
    }

    [Fact]
    public void ExtensionsAndFunctionsArePinnedToPublicWithExactSignatures()
    {
        var manifest = LegacyCatalogShape.Manifest;

        Assert.Equal(
            ["fuzzystrmatch|public", "pg_trgm|public"],
            manifest.Extensions
                .Select(static extension => $"{extension.Name}|{extension.Schema}")
                .Order(StringComparer.Ordinal));
        Assert.Equal(
            [
                "public.levenshtein_less_equal(text,text,integer)",
                "public.similarity(text,text)",
                "public.word_similarity(text,text)"
            ],
            manifest.Functions
                .Select(static function => function.Signature)
                .Order(StringComparer.Ordinal));
        Assert.Equal(
            "extension|pg_trgm|public",
            LegacyCatalogShapeManifest.ExtensionLine("pg_trgm", "public"));
    }

    [Fact]
    public void LegacyContextMapsExactlyTheManifestColumns()
    {
        var options = new DbContextOptionsBuilder<LegacyCatalogDbContext>()
            .UseNpgsql("Host=mapping.invalid;Database=mapping;Username=mapping")
            .Options;
        using var context = new LegacyCatalogDbContext(options);
        var model = context.GetService<IDesignTimeModel>().Model;

        var mapped = model.GetEntityTypes()
            .SelectMany(static entity => entity.GetProperties().Select(property =>
                $"{entity.GetSchema()}.{entity.GetTableName()}.{property.GetColumnName()}"))
            .Order(StringComparer.Ordinal)
            .ToArray();
        var manifest = LegacyCatalogShape.Manifest.Columns
            .Select(static column => $"{column.Schema}.{column.Table}.{column.Name}")
            .Order(StringComparer.Ordinal)
            .ToArray();

        Assert.Equal(manifest, mapped);
        Assert.All(
            model.GetEntityTypes(),
            static entity => Assert.True(entity.IsTableExcludedFromMigrations()));
    }
}
