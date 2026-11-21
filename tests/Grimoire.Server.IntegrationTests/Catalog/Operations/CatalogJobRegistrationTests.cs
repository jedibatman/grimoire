using Grimoire.Server.Features.Catalog.Internal.Ingestion;
using Grimoire.Server.Features.Catalog.Internal.Jobs;
using Grimoire.Server.Features.Operations.Contracts;
using Grimoire.Server.Features.Operations.Internal.Jobs;
using Grimoire.Server.Infrastructure.Persistence;
using Grimoire.Server.IntegrationTests.Persistence;
using Microsoft.Extensions.DependencyInjection;

namespace Grimoire.Server.IntegrationTests.Catalog.Operations;

/// <summary>
/// The production composition declares each catalog job kind and schedule exactly once in
/// every runtime mode that builds the feature modules: Lane I's <c>AddCatalogIngestion()</c>
/// owns <c>catalog.refresh</c> and the weekly snapshot, and Lane R's
/// <c>AddCatalogRecurringWork()</c> owns pricing and signals. A second declaration would make
/// <see cref="JobKindCatalog"/> throw when the enqueuer or the worker first resolves it.
/// </summary>
public sealed class CatalogJobRegistrationTests
{
    private static readonly Dictionary<string, string?> Settings = new()
    {
        ["ConnectionStrings:Platform"] = "Host=127.0.0.1;Port=1;Database=grimoire_unreachable;Username=target_web;Password=unused",
        ["ConnectionStrings:PlatformMigrations"] = "Host=127.0.0.1;Port=1;Database=grimoire_unreachable;Username=target_migrator;Password=unused",
        ["Target:Platform:WebRole"] = PostgreSqlFixture.TargetWeb
    };

    [Theory]
    [InlineData(TargetRuntimeMode.Web)]
    [InlineData(TargetRuntimeMode.Worker)]
    [InlineData(TargetRuntimeMode.CatalogBootstrap)]
    [InlineData(TargetRuntimeMode.CatalogSync)]
    [InlineData(TargetRuntimeMode.Jobs)]
    public async Task EachCatalogKindAndScheduleIsDeclaredOnce(TargetRuntimeMode mode)
    {
        await using var services = TargetServices.Create(mode, Settings);

        var kinds = services.GetServices<JobKindRegistration>().Select(static registration => registration.Kind.Kind).ToList();
        foreach (var kind in new[] { CatalogJobKinds.RefreshKind, CatalogJobKinds.PricingRefreshKind, CatalogJobKinds.SignalKind })
        {
            Assert.Single(kinds, declared => declared == kind);
        }

        var schedules = services.GetServices<JobSchedule>().Select(static schedule => schedule.Name).ToList();
        Assert.Equal(schedules.Count, schedules.Distinct(StringComparer.Ordinal).Count());

        var catalog = services.GetRequiredService<JobKindCatalog>();
        Assert.Equal(typeof(CatalogRefreshJobHandler), catalog.Require(CatalogJobKinds.RefreshKind).Registration.HandlerType);
    }
}
