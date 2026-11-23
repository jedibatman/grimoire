using Grimoire.Server.Features.Accounts.Internal.Persistence;
using Grimoire.Server.Features.Catalog.Internal.Persistence;
using Grimoire.Server.Features.Collection.Internal.Persistence;
using Grimoire.Server.Infrastructure.Persistence;
using Grimoire.Server.Infrastructure.Persistence.Schema;

namespace Grimoire.Server.IntegrationTests.Persistence;

/// <summary>Database-free checks of the shape manifests, fingerprint, and statement policy.</summary>
public sealed class ShapeManifestTests
{
    [Fact]
    public void ManifestIsV1WithADeterministicFingerprint()
    {
        var manifest = IdentityShape.Manifest;

        Assert.Equal("v1", IdentityShape.ManifestVersion);
        Assert.Matches("^[0-9a-f]{64}$", IdentityShape.ExpectedFingerprint);
        Assert.Equal(
            IdentityShape.ExpectedFingerprint,
            SchemaSnapshot.ComputeFingerprint(manifest.Shape.CanonicalLines().Reverse()));
        Assert.Equal(
            ["public.external_identities", "public.users"],
            manifest.Shape.QualifiedTableNames);
        Assert.Equal(["citext"], manifest.Shape.ExtensionNames);
        Assert.Contains(
            manifest.Shape.Columns,
            static column => column is
            {
                Table: "users",
                Name: "email",
                TypeSchema: "public",
                TypeName: "citext",
                NotNull: true
            });
        Assert.DoesNotContain(manifest.Shape.Columns, static column => column.Name == "analytics_access");
        Assert.DoesNotContain(manifest.Shape.Constraints, static constraint => constraint.Type == "u");
    }

    [Fact]
    public void EveryManifestRestartsAtV1AndNamesNoJobQueueObject()
    {
        SchemaManifest[] manifests = [IdentityShape.Manifest, CatalogShape.Manifest, CollectionShape.Manifest];
        string[] ddl =
        [
            IdentityShapeDdl.CreateSql,
            CatalogShapeDdl.ExtensionsSql,
            CatalogShapeDdl.CreateSql,
            CollectionShapeDdl.CreateSql
        ];

        Assert.All(manifests, static manifest => Assert.Equal("v1", manifest.Version));
        Assert.All(
            manifests.SelectMany(static manifest => manifest.Lines).Concat(ddl),
            static text => Assert.DoesNotContain("oban", text, StringComparison.OrdinalIgnoreCase));
        Assert.Contains(CatalogShape.Manifest.Lines, static line => line.Contains("catalog_imports_job_id_fkey", StringComparison.Ordinal));
        Assert.Contains(
            CatalogShape.Manifest.Lines,
            static line => line.Contains("catalog_refresh_signal_evaluations_snapshot_job_id_fkey", StringComparison.Ordinal));
        Assert.DoesNotContain(CollectionShape.Manifest.Lines, static line => line.Contains("items_", StringComparison.Ordinal));
    }

    [Fact]
    public void EveryProjectionStatementIsAReadUnderThePolicy()
    {
        Assert.NotEmpty(SchemaProjection.AllStatements);
        Assert.All(
            SchemaProjection.AllStatements,
            static statement => Assert.True(ReadOnlyCommandPolicy.IsRead(statement)));
    }

    [Fact]
    public void ComparisonRequiresExactSetEquality()
    {
        var manifest = IdentityShape.Manifest;
        var shape = manifest.Shape;

        var identical = manifest.Compare(shape with { });
        Assert.True(identical.Matches);
        Assert.Equal(manifest.Fingerprint, identical.ObservedFingerprint);

        AssertMismatch(
            manifest,
            shape with { Columns = [.. shape.Columns, shape.Columns[0] with { Name = "unexpected" }] },
            "column");
        AssertMismatch(manifest, shape with { Indexes = [.. shape.Indexes.Skip(1)] }, "index");
        AssertMismatch(
            manifest,
            shape with { Triggers = [new TriggerShape("public", "users", "touch", "CREATE TRIGGER touch", "O")] },
            "trigger");
        AssertMismatch(
            manifest,
            shape with { Tables = [.. shape.Tables.Select(static table => table with { ForceRowSecurity = true })] },
            "table");
        AssertMismatch(manifest, shape with { Extensions = [] }, "extension");
    }

    private static void AssertMismatch(SchemaManifest manifest, SchemaSnapshot observed, string expectedObjectClass)
    {
        var comparison = manifest.Compare(observed);

        Assert.False(comparison.Matches);
        Assert.Equal(expectedObjectClass, comparison.MismatchedObjectClass);
        Assert.NotEqual(manifest.Fingerprint, comparison.ObservedFingerprint);
    }
}
