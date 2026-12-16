using System.Data.Common;
using Grimoire.Server.Features.Collection.Contracts;
using Grimoire.Server.Features.Collection.Internal.Persistence;
using Grimoire.Server.Features.Collection.Internal.Portability;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;

namespace Grimoire.Server.IntegrationTests.Collection.Portability;

/// <summary>
/// The provider registry and the import format route constraint (design Decisions 14 and 16):
/// this group registers exactly <c>manabox-csv</c> for import, with the values of the design's
/// Import And Export Formats table; a second provider with the same id fails at startup; and the
/// constraint admits only registered ids, ordinally.
/// </summary>
public sealed class CollectionFormatRegistryTests
{
    [Fact]
    public void OnlyManaBoxCsvIsRegisteredForImport()
    {
        using var host = CollectionTransportTestHost.Create();

        var registry = host.Factory.Services.GetRequiredService<CollectionFormatRegistry>();

        Assert.Equal(["manabox-csv"], registry.ImportProviders.Select(static provider => provider.FormatId));
        Assert.Equal(2_162_688, registry.LargestImportBodyLimitBytes);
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
            ["manabox-csv", "other-format"],
            distinct.Services.GetRequiredService<CollectionFormatRegistry>().ImportProviders.Select(static provider => provider.FormatId));
    }

    [Theory]
    [InlineData("manabox-csv", true)]
    [InlineData("ManaBox-CSV", false)]
    [InlineData("MANABOX-CSV", false)]
    [InlineData("grimoire-backup", false)]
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

        public Task<CollectionImportPlan> PlanAsync(CollectionImportPlanInput input, DbTransaction transaction, CancellationToken cancellationToken) =>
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
