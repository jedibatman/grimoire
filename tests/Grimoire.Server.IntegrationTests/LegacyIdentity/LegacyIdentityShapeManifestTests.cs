using Grimoire.Server.Infrastructure.Persistence;
using Grimoire.Server.Infrastructure.Persistence.LegacyIdentity;

namespace Grimoire.Server.IntegrationTests.LegacyIdentity;

/// <summary>Database-free checks of the manifest, fingerprint, and statement policy.</summary>
public sealed class LegacyIdentityShapeManifestTests
{
    [Fact]
    public void ManifestIsV1WithADeterministicFingerprint()
    {
        var manifest = LegacyIdentityShape.Manifest;

        Assert.Equal("v1", LegacyIdentityShape.ManifestVersion);
        Assert.Matches("^[0-9a-f]{64}$", LegacyIdentityShape.ExpectedFingerprint);
        Assert.Equal(
            LegacyIdentityShape.ExpectedFingerprint,
            LegacyIdentityShapeSnapshot.ComputeFingerprint(
                manifest.Shape.CanonicalLines().Reverse()));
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
        Assert.Contains(
            manifest.Shape.Columns,
            static column => column is
            {
                Table: "users",
                Name: "hashed_password",
                TypeSchema: "pg_catalog",
                TypeName: "varchar",
                TypeModifier: 259
            });
        Assert.DoesNotContain(
            manifest.Shape.Constraints,
            static constraint => constraint.Type == "u");
    }

    [Fact]
    public void EveryInspectionStatementIsAReadUnderThePolicy()
    {
        var statements = LegacyIdentityShapeProjection.AllStatements
            .Concat(LegacyIdentityInventory.AllStatements)
            .Append("SHOW transaction_read_only")
            .ToArray();

        Assert.Equal(11, statements.Length);
        Assert.All(statements, static statement => Assert.True(ReadOnlyCommandPolicy.IsRead(statement)));
    }

    [Fact]
    public void ComparisonRequiresExactSetEquality()
    {
        var manifest = LegacyIdentityShape.Manifest;
        var shape = manifest.Shape;

        var identical = LegacyIdentityShape.Compare(manifest, shape with { });
        Assert.True(identical.Matches);
        Assert.Null(identical.MismatchedObjectClass);
        Assert.Equal(manifest.Fingerprint, identical.ObservedFingerprint);

        var extraColumn = shape with
        {
            Columns = [.. shape.Columns, shape.Columns[0] with { Name = "unexpected" }]
        };
        AssertMismatch(manifest, extraColumn, "column");

        var missingIndex = shape with { Indexes = shape.Indexes.Skip(1).ToArray() };
        AssertMismatch(manifest, missingIndex, "index");

        var extraTrigger = shape with
        {
            Triggers = [new TriggerShape("public", "users", "touch", "CREATE TRIGGER touch", "O")]
        };
        AssertMismatch(manifest, extraTrigger, "trigger");

        var forcedRowSecurity = shape with
        {
            Tables = [.. shape.Tables.Select(static table => table with { ForceRowSecurity = true })]
        };
        AssertMismatch(manifest, forcedRowSecurity, "table");

        var missingExtension = shape with { Extensions = [] };
        AssertMismatch(manifest, missingExtension, "extension");
    }

    private static void AssertMismatch(
        LegacyIdentityShapeManifest manifest,
        LegacyIdentityShapeSnapshot observed,
        string expectedObjectClass)
    {
        var comparison = LegacyIdentityShape.Compare(manifest, observed);

        Assert.False(comparison.Matches);
        Assert.Equal(expectedObjectClass, comparison.MismatchedObjectClass);
        Assert.NotEqual(manifest.Fingerprint, comparison.ObservedFingerprint);
    }
}
