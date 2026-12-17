using System.Data.Common;
using Grimoire.Server.Features.Collection.Contracts;
using Grimoire.Server.Features.Collection.Internal.Backup;
using Grimoire.Server.Features.Collection.Internal.Persistence;
using Grimoire.Server.Features.Collection.Internal.Portability;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;

namespace Grimoire.Server.IntegrationTests.Collection.Portability;

/// <summary>
/// The provider registry and the format route constraints (design Decisions 14 and 16):
/// exactly <c>manabox-csv</c> and <c>grimoire-backup</c> are registered for import and
/// <c>grimoire-backup</c> for export,
/// with the values of the design's Import And Export Formats table; a second provider with the
/// same id in one direction fails at startup; and each constraint admits only its direction's
/// registered ids, ordinally.
/// </summary>
public sealed class CollectionFormatRegistryTests
{
    [Fact]
    public void ManaBoxCsvAndGrimoireBackupAreRegisteredForImport()
    {
        using var host = CollectionTransportTestHost.Create();

        var registry = host.Factory.Services.GetRequiredService<CollectionFormatRegistry>();

        Assert.Equal(["manabox-csv", "grimoire-backup"], registry.ImportProviders.Select(static provider => provider.FormatId));
        Assert.Equal(67_174_400, registry.LargestImportBodyLimitBytes);
    }

    [Fact]
    public void TheGrimoireBackupProviderCarriesTheFormatsTableValues()
    {
        using var host = CollectionTransportTestHost.Create();
        var registry = host.Factory.Services.GetRequiredService<CollectionFormatRegistry>();

        Assert.True(registry.TryGetImport("grimoire-backup", out var provider));
        Assert.Equal("Grimoire backup", provider.DisplayName);
        Assert.Equal(
            [".grimoirebackup", ".json", "application/json", "application/vnd.grimoire.collection-backup+json"],
            provider.AcceptedFileTypes);
        Assert.Equal(67_108_864, provider.FileLimitBytes);
        Assert.Equal(67_174_400, provider.BodyLimitBytes);
        Assert.Equal(["merge", "replace"], provider.Modes);
        Assert.Equal("merge", provider.DefaultMode);
        Assert.Equal(CollectionMutationKind.Update, provider.MutationKind);
        Assert.Equal("backup", provider.KindToken);
        Assert.Equal("Choose a Grimoire backup file.", provider.MissingFileMessage);
    }

    [Fact]
    public void TheManaBoxCsvProviderCarriesTheFormatsTableValues()
    {
        using var host = CollectionTransportTestHost.Create();
        var registry = host.Factory.Services.GetRequiredService<CollectionFormatRegistry>();

        Assert.True(registry.TryGetImport("manabox-csv", out var provider));
        Assert.Equal("ManaBox CSV", provider.DisplayName);
        Assert.Equal([".csv", "text/csv"], provider.AcceptedFileTypes);
        Assert.Equal(2_097_152, provider.FileLimitBytes);
        Assert.Equal(2_162_688, provider.BodyLimitBytes);
        Assert.Equal(["add"], provider.Modes);
        Assert.Equal("add", provider.DefaultMode);
        Assert.Equal(CollectionMutationKind.Create, provider.MutationKind);
        Assert.Equal("import", provider.KindToken);
        Assert.Equal("Choose a ManaBox CSV export file.", provider.MissingFileMessage);
    }

    [Fact]
    public void TwoProvidersWithOneIdFailWhenTheRegistryIsBuilt()
    {
        var exception = Assert.Throws<InvalidOperationException>(() =>
            new CollectionFormatRegistry([new StubImportProvider("manabox-csv"), new StubImportProvider("manabox-csv")], []));

        Assert.Contains("manabox-csv", exception.Message, StringComparison.Ordinal);
    }

    /// <summary>Both formats are registered for export, in the design's format order, each with its media type, file name, and flush unit.</summary>
    [Fact]
    public void BothFormatsAreRegisteredForExport()
    {
        using var host = CollectionTransportTestHost.Create();
        var registry = host.Factory.Services.GetRequiredService<CollectionFormatRegistry>();
        var lateEvening = new DateTime(2026, 12, 8, 23, 59, 59, DateTimeKind.Utc);

        Assert.Equal(["manabox-csv", "grimoire-backup"], registry.ExportProviders.Select(static provider => provider.FormatId));
        Assert.True(registry.TryGetExport("grimoire-backup", out var backup));
        Assert.Equal("Grimoire backup", backup.DisplayName);
        Assert.Equal("application/vnd.grimoire.collection-backup+json", backup.MediaType);
        Assert.Equal("grimoire-2026-12-08.grimoirebackup", backup.FileName(lateEvening));
        Assert.Equal(1_000, backup.ItemsPerFlush);
        Assert.True(registry.TryGetExport("manabox-csv", out var manaBox));
        Assert.Equal("ManaBox CSV", manaBox.DisplayName);
        Assert.Equal("text/csv; charset=utf-8", manaBox.MediaType);
        Assert.Equal("grimoire-manabox-2026-12-08.csv", manaBox.FileName(lateEvening));
        Assert.Equal(1_000, manaBox.ItemsPerFlush);
        Assert.False(registry.TryGetExport("zip", out _));
    }

    [Fact]
    public void TwoExportProvidersWithOneIdFailWhenTheRegistryIsBuilt()
    {
        var exception = Assert.Throws<InvalidOperationException>(() =>
            new CollectionFormatRegistry([], [new GrimoireBackupExportProvider(), new GrimoireBackupExportProvider()]));

        Assert.Contains("export", exception.Message, StringComparison.Ordinal);
        Assert.Contains("grimoire-backup", exception.Message, StringComparison.Ordinal);
    }

    /// <summary>
    /// Mapping the import routes builds the registry, so a second provider for a registered id stops
    /// the web host from starting (the process boundary reports <c>configuration_invalid</c> and
    /// disposes the host), while a second provider with its own id starts.
    /// </summary>
    [Fact]
    public void TwoProvidersWithOneIdFailAtStartup()
    {
        using var duplicate = WithExtraProvider("manabox-csv");
        using var distinct = WithExtraProvider("other-format");

        Assert.ThrowsAny<Exception>(() => duplicate.Services);
        Assert.Equal(
            ["manabox-csv", "grimoire-backup", "other-format"],
            distinct.Services.GetRequiredService<CollectionFormatRegistry>().ImportProviders.Select(static provider => provider.FormatId));
    }

    [Theory]
    [InlineData("manabox-csv", true)]
    [InlineData("ManaBox-CSV", false)]
    [InlineData("MANABOX-CSV", false)]
    [InlineData("grimoire-backup", true)]
    [InlineData("Grimoire-Backup", false)]
    [InlineData("zip", false)]
    [InlineData("", false)]
    public void TheImportFormatConstraintMatchesOnlyRegisteredIds(string formatId, bool matches)
    {
        using var host = CollectionTransportTestHost.Create();
        var constraint = new CollectionImportFormatRouteConstraint(host.Factory.Services.GetRequiredService<CollectionFormatRegistry>());

        var matched = constraint.Match(
            new DefaultHttpContext(),
            null,
            "format",
            new RouteValueDictionary { ["format"] = formatId },
            RouteDirection.IncomingRequest);

        Assert.Equal(matches, matched);
        Assert.False(constraint.Match(null, null, "format", [], RouteDirection.IncomingRequest));
    }

    [Theory]
    [InlineData("grimoire-backup", true)]
    [InlineData("Grimoire-Backup", false)]
    [InlineData("GRIMOIRE-BACKUP", false)]
    [InlineData("manabox-csv", true)]
    [InlineData("ManaBox-CSV", false)]
    [InlineData("zip", false)]
    [InlineData("", false)]
    public void TheExportFormatConstraintMatchesOnlyRegisteredIds(string formatId, bool matches)
    {
        using var host = CollectionTransportTestHost.Create();
        var constraint = new CollectionExportFormatRouteConstraint(host.Factory.Services.GetRequiredService<CollectionFormatRegistry>());

        var matched = constraint.Match(
            new DefaultHttpContext(),
            null,
            "format",
            new RouteValueDictionary { ["format"] = formatId },
            RouteDirection.IncomingRequest);

        Assert.Equal(matches, matched);
        Assert.False(constraint.Match(null, null, "format", [], RouteDirection.IncomingRequest));
    }

    private static GrimoireWebApplicationFactory WithExtraProvider(string formatId) =>
        GrimoireWebApplicationFactory.Unreachable(configure: builder =>
            builder.ConfigureTestServices(services =>
                services.AddSingleton<ICollectionImportProvider>(new StubImportProvider(formatId))));

    /// <summary>A provider that only names itself; nothing calls its plan or write.</summary>
    private sealed class StubImportProvider(string formatId) : ICollectionImportProvider
    {
        public string FormatId => formatId;

        public string DisplayName => formatId;

        public IReadOnlyList<string> AcceptedFileTypes => [];

        public int FileLimitBytes => 1;

        public int BodyLimitBytes => 1;

        public IReadOnlyList<string> Modes => ["add"];

        public string DefaultMode => "add";

        public CollectionMutationKind MutationKind => CollectionMutationKind.Create;

        public string KindToken => "stub";

        public string MissingFileMessage => "Choose a file.";

        public bool AcceptsNoAccountIds => false;

        public Task<CollectionImportPlan> PlanAsync(
            CollectionImportPlanInput input,
            CollectionDbContext context,
            DbTransaction transaction,
            CancellationToken cancellationToken) =>
            throw new NotSupportedException();

        public Task<CollectionImportApplied> WriteAsync(
            CollectionImportPlan plan,
            CollectionDbContext context,
            Guid ownerId,
            DateTime now,
            CancellationToken cancellationToken) =>
            throw new NotSupportedException();

        public void LogPreviewed(CollectionImportPlan plan, double elapsedMilliseconds) => throw new NotSupportedException();

        public void LogApplied(CollectionImportPlan plan, CollectionImportApplied applied, double elapsedMilliseconds) =>
            throw new NotSupportedException();

        public void LogRefused(CollectionImportPlan? plan, string outcome, string reason, double elapsedMilliseconds) =>
            throw new NotSupportedException();
    }
}
