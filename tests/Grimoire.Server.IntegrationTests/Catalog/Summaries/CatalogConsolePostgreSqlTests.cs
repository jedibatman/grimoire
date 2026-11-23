using System.Globalization;
using Grimoire.Server.Features.Catalog.Internal.Jobs;
using Grimoire.Server.Features.Catalog.Internal.Persistence;
using Grimoire.Server.Features.Catalog.Internal.Summaries;
using Grimoire.Server.Features.Operations.Contracts;
using Grimoire.Server.IntegrationTests.Catalog.Operations;
using Grimoire.Server.IntegrationTests.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using static Grimoire.Server.IntegrationTests.Catalog.Summaries.RecurringWorkSeed;

namespace Grimoire.Server.IntegrationTests.Catalog.Summaries;

/// <summary>
/// The console read model against a migrated database: the three catalog sections, each
/// degraded independently; the 250 ms smart-signal evidence budget; the best-effort stale
/// scan; and the job summaries and signal evidence the sections show.
/// </summary>
[Collection(CatalogOperationsPostgreSqlTestGroup.Name)]
public sealed class CatalogConsolePostgreSqlTests(PostgreSqlFixture fixture)
{
    private const string StaleError = "stale: executing past the administrator stale threshold";
    private const string SnapshotArgs = """{"source_kind":"snapshot","force":false}""";
    private const string SeedArgs = """{"source_kind":"seed","force":false}""";

    private static readonly DateTimeOffset Start = RecurringWorkTestHost.Start;

    private static CancellationToken Cancellation => TestContext.Current.CancellationToken;

    /// <summary>
    /// Baseline "Administrator opens the console": refresh health with both domains, card data
    /// with recent jobs and the latest snapshot attempt, and pricing with its readiness gate,
    /// freshness, latest attempt, and recent jobs. Product access and usage are absent.
    /// </summary>
    [Fact]
    public async Task TheOpenConsoleShowsRefreshHealthCardDataAndPricing()
    {
        await using var host = await RecurringWorkTestHost.CreateAsync(fixture);
        var snapshot = Guid.NewGuid();
        var completed = Guid.NewGuid();
        var failed = Guid.NewGuid();
        await host.SeedAsync(
            Import(snapshot, finishedAt: Start.AddDays(-1)) + Oracle() +
            PricingRefresh(completed, "completed", Start.AddHours(-2), Start.AddHours(-2)) +
            PricingRefresh(failed, "failed", Start.AddHours(-1), Start.AddHours(-1), errorSummary: "fetch failed"));
        var seedJob = await InsertJobAsync(host, CatalogJobKinds.RefreshKind, JobStates.Completed, SeedArgs, Start.AddHours(-5));
        var retryable = await InsertJobAsync(host, CatalogJobKinds.RefreshKind, JobStates.Retryable, SnapshotArgs, Start.AddHours(-4), error: "boom");
        var queued = await InsertJobAsync(host, CatalogJobKinds.RefreshKind, JobStates.Available, SnapshotArgs, Start.AddHours(-3));
        var running = await InsertJobAsync(host, CatalogJobKinds.PricingRefreshKind, JobStates.Executing, "{}", Start.AddMinutes(-20), attemptedAt: Start.AddMinutes(-10));
        var discarded = await InsertJobAsync(host, CatalogJobKinds.PricingRefreshKind, JobStates.Discarded, "{}", Start.AddHours(-6), error: "gone");

        var console = await host.Get<CatalogConsoleReadModel>().LoadAsync(Cancellation);

        Assert.Equal(
            ["RefreshHealth", "CardData", "Pricing"],
            typeof(CatalogConsoleState).GetProperties().Select(static property => property.Name).Where(static name => name != "EqualityContract"));
        Assert.False(console.RefreshHealth.Degraded || console.CardData.Degraded || console.Pricing.Degraded);

        var domains = console.RefreshHealth.Value!.Domains;
        Assert.Equal(["card_data", "pricing"], domains.Select(static domain => domain.Domain));
        var cardHealth = domains[0];
        Assert.Equal(("Card Data", "Snapshot refresh", "fresh", "completed"), (cardHealth.DomainLabel, cardHealth.RefreshLabel, cardHealth.FreshnessStatus, cardHealth.LatestSuccessRecordStatus));
        Assert.Equal(Start.AddDays(-1), cardHealth.LatestSuccessAt);
        Assert.Equal(new CatalogRefreshQueueState(1, 0, 0, 1), cardHealth.QueueState);
        Assert.Equal(1, cardHealth.OpenFailureCount);
        Assert.Equal([retryable], cardHealth.OpenFailures.Select(static job => job.Id));
        Assert.Equal("boom", cardHealth.OpenFailures[0].LastError);
        var pricingHealth = domains[1];
        Assert.Equal(("Pricing", "Pricing refresh", "fresh", "completed"), (pricingHealth.DomainLabel, pricingHealth.RefreshLabel, pricingHealth.FreshnessStatus, pricingHealth.LatestSuccessRecordStatus));
        Assert.Equal(new CatalogRefreshQueueState(0, 0, 1, 1), pricingHealth.QueueState);
        Assert.Equal([discarded], pricingHealth.OpenFailures.Select(static job => job.Id));

        var cardData = console.CardData.Value!;
        Assert.Equal((CatalogFreshnessStatuses.Fresh, snapshot), (cardData.SnapshotFreshness.Status, cardData.SnapshotFreshness.ImportId!.Value));
        Assert.Equal([queued, retryable, seedJob], cardData.RecentJobs.Select(static job => job.Id));
        Assert.Equal(queued, cardData.LatestSnapshotAttempt!.Id);
        Assert.Equal(("Queued", "Snapshot refresh"), (cardData.LatestSnapshotAttempt.StateLabel, cardData.LatestSnapshotAttempt.OperationLabel));
        Assert.Equal((CatalogJobKinds.WeeklySnapshotCron, CatalogJobKinds.DailySignalCron), (cardData.SnapshotScheduleCron, cardData.SignalScheduleCron));
        Assert.False(cardData.SignalEvidence.Degraded);
        Assert.Empty(cardData.SignalEvidence.RecentEvaluations);

        var pricing = console.Pricing.Value!;
        Assert.True(pricing.CatalogReady);
        Assert.Equal((completed, "completed"), (pricing.Freshness.RefreshId!.Value, pricing.Freshness.RefreshStatus));
        Assert.Equal((failed, "failed", "fetch failed"), (pricing.LatestAttempt!.Id, pricing.LatestAttempt.Status, pricing.LatestAttempt.ErrorSummary));
        Assert.Equal(CatalogJobKinds.DailyPricingCron, pricing.ScheduleCron);
        Assert.Equal([running, discarded], pricing.RecentJobs.Select(static job => job.Id));
        Assert.Empty(host.Events(1584));
        Assert.Empty(host.Events(1585));
    }

    /// <summary>
    /// Baselines "No successful catalog import exists", "Only seed, failed, started, or skipped
    /// snapshot rows exist", and "Later failed pricing attempt": only a completed snapshot
    /// import makes card data fresh (a newer seed, failed, started, or skipped one leaves it
    /// missing), and pricing freshness stays on the
    /// latest successful refresh (a skipped check counts) while the latest attempt shows the
    /// failure.
    /// </summary>
    [Fact]
    public async Task FreshnessReadsOnlySuccessfulAudits()
    {
        await using var host = await RecurringWorkTestHost.CreateAsync(fixture);
        var completed = Guid.NewGuid();
        var skipped = Guid.NewGuid();
        var failed = Guid.NewGuid();
        await host.SeedAsync(
            Import(Guid.NewGuid(), sourceKind: "seed", finishedAt: Start.AddHours(-1)) +
            Import(Guid.NewGuid(), status: "failed", finishedAt: Start.AddHours(-1)) +
            Import(Guid.NewGuid(), status: "started", insertedAt: Start.AddMinutes(-30)) +
            Import(Guid.NewGuid(), status: CatalogAuditStatuses.Skipped, finishedAt: Start.AddMinutes(-10)) +
            PricingRefresh(completed, "completed", Start.AddHours(-3), Start.AddHours(-3)) +
            PricingRefresh(skipped, "skipped", Start.AddHours(-2), Start.AddHours(-2)) +
            PricingRefresh(failed, "failed", Start.AddHours(-1), Start.AddHours(-1), errorSummary: "later"));
        var reader = host.Get<CatalogFreshnessReader>();

        var snapshot = await reader.SnapshotAsync(Cancellation);
        var pricing = await reader.PricingAsync(Cancellation);
        var latest = await reader.LatestPricingAttemptAsync(Cancellation);

        Assert.Equal(CatalogFreshnessStatuses.Missing, snapshot.Status);
        Assert.Null(snapshot.ImportId);
        Assert.Equal((CatalogFreshnessStatuses.Fresh, skipped, "skipped"), (pricing.Status, pricing.RefreshId!.Value, pricing.RefreshStatus));
        Assert.Equal((failed, "failed"), (latest!.Id, latest.Status));

        var old = Guid.NewGuid();
        await host.SeedAsync(Import(old, finishedAt: Start.AddDays(-8)));
        var stale = await reader.SnapshotAsync(Cancellation);
        Assert.Equal((CatalogFreshnessStatuses.Stale, old), (stale.Status, stale.ImportId!.Value));
    }

    /// <summary>
    /// Baseline "Slow signal evidence": evidence still loading after 250 ms degrades only the
    /// evidence, the slow load is abandoned, and the rest of card data renders.
    /// </summary>
    [Fact]
    public async Task SlowSignalEvidenceDegradesOnlyTheEvidence()
    {
        var slow = new BlockingEvidenceReader();
        await using var host = await RecurringWorkTestHost.CreateAsync(
            fixture,
            services => services.AddSingleton<ICatalogSignalEvidenceReader>(slow));
        await host.SeedAsync(Import(Guid.NewGuid(), finishedAt: Start.AddDays(-1)) + Oracle());

        var load = host.Get<CatalogConsoleReadModel>().LoadAsync(Cancellation);
        await slow.Started.Task.WaitAsync(TimeSpan.FromSeconds(30), Cancellation);
        Assert.False(load.IsCompleted);
        for (var advance = 0; advance < 200 && !load.IsCompleted; advance++)
        {
            host.Clock.Advance(TimeSpan.FromMilliseconds(50));
            await Task.Delay(10, Cancellation);
        }

        var console = await load.WaitAsync(TimeSpan.FromSeconds(30), Cancellation);

        Assert.False(console.CardData.Degraded);
        Assert.True(console.CardData.Value!.SignalEvidence.Degraded);
        Assert.Empty(console.CardData.Value.SignalEvidence.RecentEvaluations);
        Assert.Equal(CatalogFreshnessStatuses.Fresh, console.CardData.Value.SnapshotFreshness.Status);
        Assert.False(console.RefreshHealth.Degraded || console.Pricing.Degraded);
        Assert.True(await slow.Abandoned.Task.WaitAsync(TimeSpan.FromSeconds(30), Cancellation));
        Assert.Contains("section=signal_evidence reason=timeout", Assert.Single(host.Events(1584)).Message, StringComparison.Ordinal);
    }

    /// <summary>Baseline "Signal evidence fails": only the evidence is degraded.</summary>
    [Fact]
    public async Task FailingSignalEvidenceDegradesOnlyTheEvidence()
    {
        await using var host = await RecurringWorkTestHost.CreateAsync(
            fixture,
            services => services.AddSingleton<ICatalogSignalEvidenceReader>(new FailingEvidenceReader()));

        var console = await host.Get<CatalogConsoleReadModel>().LoadAsync(Cancellation);

        Assert.False(console.CardData.Degraded);
        Assert.True(console.CardData.Value!.SignalEvidence.Degraded);
        Assert.False(console.RefreshHealth.Degraded || console.Pricing.Degraded);
        Assert.Contains("section=signal_evidence reason=InvalidOperationException", Assert.Single(host.Events(1584)).Message, StringComparison.Ordinal);
    }

    /// <summary>Baseline "A section source fails": a failing pricing source degrades only pricing.</summary>
    [Fact]
    public async Task AFailingPricingSourceDegradesOnlyPricing()
    {
        await using var host = await RecurringWorkTestHost.CreateAsync(fixture);
        await host.SeedAsync(Import(Guid.NewGuid(), finishedAt: Start.AddDays(-1)) + Oracle());
        var console = ActivatorUtilities.CreateInstance<CatalogConsoleReadModel>(host.Services, new FailingProbe());

        var state = await console.LoadAsync(Cancellation);

        Assert.True(state.Pricing.Degraded);
        Assert.Null(state.Pricing.Value);
        Assert.False(state.RefreshHealth.Degraded || state.CardData.Degraded);
        Assert.Equal(2, state.RefreshHealth.Value!.Domains.Count);
        Assert.Contains("section=pricing reason=TimeoutException", Assert.Single(host.Events(1584)).Message, StringComparison.Ordinal);
    }

    /// <summary>
    /// Baseline "Diagnostic source fails", for the job source of refresh health: when the job
    /// counts cannot be read, only refresh health is degraded, card data and pricing still
    /// render, and event 1584 names the section.
    /// </summary>
    [Fact]
    public async Task AFailingJobCountSourceDegradesOnlyRefreshHealth()
    {
        await using var host = await RecurringWorkTestHost.CreateAsync(fixture);
        await host.SeedAsync(Import(Guid.NewGuid(), finishedAt: Start.AddDays(-1)) + Oracle());
        var queued = await InsertJobAsync(host, CatalogJobKinds.RefreshKind, JobStates.Available, SnapshotArgs, Start.AddHours(-1));
        var summaries = ActivatorUtilities.CreateInstance<CatalogRefreshJobSummaries>(
            host.Services,
            new FailingJobReader(host.Get<IJobReader>(), failCounts: true));
        var console = ActivatorUtilities.CreateInstance<CatalogConsoleReadModel>(host.Services, summaries);

        var state = await console.LoadAsync(Cancellation);

        Assert.True(state.RefreshHealth.Degraded);
        Assert.Null(state.RefreshHealth.Value);
        Assert.False(state.CardData.Degraded || state.Pricing.Degraded);
        Assert.Equal([queued], state.CardData.Value!.RecentJobs.Select(static job => job.Id));
        Assert.Equal(CatalogFreshnessStatuses.Fresh, state.CardData.Value.SnapshotFreshness.Status);
        Assert.True(state.Pricing.Value!.CatalogReady);
        Assert.Contains("section=refresh_health reason=InvalidOperationException", Assert.Single(host.Events(1584)).Message, StringComparison.Ordinal);
    }

    /// <summary>
    /// Baseline "Diagnostic source fails", for the job source of card data: when the recent
    /// catalog refresh jobs cannot be read, only card data is degraded, refresh health and
    /// pricing still render, and event 1584 names the section.
    /// </summary>
    [Fact]
    public async Task AFailingRecentJobSourceDegradesOnlyCardData()
    {
        await using var host = await RecurringWorkTestHost.CreateAsync(fixture);
        await host.SeedAsync(Import(Guid.NewGuid(), finishedAt: Start.AddDays(-1)) + Oracle());
        await InsertJobAsync(host, CatalogJobKinds.RefreshKind, JobStates.Available, SnapshotArgs, Start.AddHours(-1));
        var pricingJob = await InsertJobAsync(host, CatalogJobKinds.PricingRefreshKind, JobStates.Available, "{}", Start.AddHours(-1));
        var summaries = ActivatorUtilities.CreateInstance<CatalogRefreshJobSummaries>(
            host.Services,
            new FailingJobReader(host.Get<IJobReader>(), failCounts: false));
        var console = ActivatorUtilities.CreateInstance<CatalogConsoleReadModel>(host.Services, summaries);

        var state = await console.LoadAsync(Cancellation);

        Assert.True(state.CardData.Degraded);
        Assert.Null(state.CardData.Value);
        Assert.False(state.RefreshHealth.Degraded || state.Pricing.Degraded);
        Assert.Equal(1, state.RefreshHealth.Value!.Domains[0].QueueState.QueuedCount);
        Assert.Equal([pricingJob], state.Pricing.Value!.RecentJobs.Select(static job => job.Id));
        Assert.Contains("section=card_data reason=InvalidOperationException", Assert.Single(host.Events(1584)).Message, StringComparison.Ordinal);
    }

    /// <summary>
    /// Baseline "Stale refresh jobs": opening the console discards catalog and pricing refresh
    /// jobs executing past two hours, then fails exactly their linked <c>started</c> audits with
    /// the stale error; fresher jobs, other kinds, and finished audits are untouched, and the
    /// discarded jobs show as open failures.
    /// </summary>
    [Fact]
    public async Task OpeningTheConsoleDiscardsStaleRefreshJobsAndFailsTheirStartedAudits()
    {
        await using var host = await RecurringWorkTestHost.CreateAsync(fixture);
        var staleRefresh = await InsertJobAsync(host, CatalogJobKinds.RefreshKind, JobStates.Executing, SnapshotArgs, Start.AddHours(-4), attemptedAt: Start.AddHours(-3));
        var stalePricing = await InsertJobAsync(host, CatalogJobKinds.PricingRefreshKind, JobStates.Executing, "{}", Start.AddHours(-4), attemptedAt: Start.AddHours(-3));
        var freshRefresh = await InsertJobAsync(host, CatalogJobKinds.RefreshKind, JobStates.Executing, SeedArgs, Start.AddHours(-2), attemptedAt: Start.AddHours(-1));
        var signal = await InsertJobAsync(host, CatalogJobKinds.SignalKind, JobStates.Executing, "{}", Start.AddHours(-4), attemptedAt: Start.AddHours(-3));
        var staleImport = Guid.NewGuid();
        var finishedImport = Guid.NewGuid();
        var freshImport = Guid.NewGuid();
        var staleAudit = Guid.NewGuid();
        await host.SeedAsync(
            Import(finishedImport, finishedAt: Start.AddDays(-2), targetJobId: staleRefresh) + Oracle() +
            Import(staleImport, status: "started", insertedAt: Start.AddHours(-3), targetJobId: staleRefresh) +
            Import(freshImport, status: "started", sourceKind: "seed", insertedAt: Start.AddHours(-1), targetJobId: freshRefresh) +
            PricingRefresh(staleAudit, "started", Start.AddHours(-3), null, targetJobId: stalePricing));

        var console = await host.Get<CatalogConsoleReadModel>().LoadAsync(Cancellation);

        Assert.Empty(host.Events(1586).Select(static entry => entry.Message + entry.Exception));
        var reader = host.Get<IJobReader>();
        foreach (var id in new[] { staleRefresh, stalePricing })
        {
            var job = (await reader.GetAsync(id, Cancellation))!;
            Assert.Equal(JobStates.Discarded, job.State);
            Assert.Equal(StaleError, job.Errors[^1].Error);
        }

        Assert.Equal(JobStates.Executing, (await reader.GetAsync(freshRefresh, Cancellation))!.State);
        Assert.Equal(JobStates.Executing, (await reader.GetAsync(signal, Cancellation))!.State);

        await using (var context = await host.ContextAsync())
        {
            var imports = await context.Imports.AsNoTracking().ToDictionaryAsync(static row => row.Id, Cancellation);
            Assert.Equal(("failed", StaleError), (imports[staleImport].Status, imports[staleImport].ErrorSummary));
            Assert.Equal(Start, CatalogFreshness.Utc(imports[staleImport].FinishedAt));
            Assert.Equal(("completed", (string?)null), (imports[finishedImport].Status, imports[finishedImport].ErrorSummary));
            Assert.Equal("started", imports[freshImport].Status);
            var audit = await context.PricingRefreshes.AsNoTracking().SingleAsync(row => row.Id == staleAudit, Cancellation);
            Assert.Equal(("failed", StaleError), (audit.Status, audit.ErrorSummary));
            Assert.Equal(Start, CatalogFreshness.Utc(audit.FinishedAt));
        }

        var (cardHealth, pricingHealth) = (console.RefreshHealth.Value!.Domains[0], console.RefreshHealth.Value.Domains[1]);
        Assert.Equal((1, 1), (cardHealth.OpenFailureCount, cardHealth.QueueState.RunningCount));
        var failure = Assert.Single(cardHealth.OpenFailures);
        Assert.Equal((staleRefresh, "Discarded", StaleError, staleImport), (failure.Id, failure.StateLabel, failure.LastError, failure.ImportId!.Value));
        Assert.Equal((1, 0), (pricingHealth.OpenFailureCount, pricingHealth.QueueState.RunningCount));
        Assert.Equal(stalePricing, Assert.Single(pricingHealth.OpenFailures).Id);
        Assert.Contains("jobs=2 imports=1 pricingRefreshes=1", Assert.Single(host.Events(1585)).Message, StringComparison.Ordinal);

        var again = await host.Get<CatalogStaleRefreshScan>().RunAsync(Cancellation);
        Assert.Equal((0, 0, 0), (again.DiscardedJobs.Count, again.FailedImports, again.FailedPricingRefreshes));
    }

    /// <summary>
    /// A scan that discarded stale jobs but stopped before failing their audits leaves them
    /// <c>started</c>; the next scan, with nothing new to discard, fails exactly the
    /// <c>started</c> audits whose jobs are still discarded with the stale error.
    /// </summary>
    [Fact]
    public async Task ALaterScanFailsStartedAuditsAnEarlierScanStranded()
    {
        await using var host = await RecurringWorkTestHost.CreateAsync(fixture);
        var strandedRefresh = await InsertJobAsync(host, CatalogJobKinds.RefreshKind, JobStates.Discarded, SnapshotArgs, Start.AddHours(-5), error: StaleError);
        var strandedPricing = await InsertJobAsync(host, CatalogJobKinds.PricingRefreshKind, JobStates.Discarded, "{}", Start.AddHours(-5), error: StaleError);
        var otherDiscard = await InsertJobAsync(host, CatalogJobKinds.RefreshKind, JobStates.Discarded, SeedArgs, Start.AddHours(-5), error: "boom");
        var retryable = await InsertJobAsync(host, CatalogJobKinds.PricingRefreshKind, JobStates.Retryable, """{"force":true}""", Start.AddHours(-5), error: StaleError);
        var strandedImport = Guid.NewGuid();
        var otherImport = Guid.NewGuid();
        var strandedAudit = Guid.NewGuid();
        var retryableAudit = Guid.NewGuid();
        await host.SeedAsync(
            Import(strandedImport, status: "started", insertedAt: Start.AddHours(-4), targetJobId: strandedRefresh) +
            Import(otherImport, status: "started", sourceKind: "seed", insertedAt: Start.AddHours(-4), targetJobId: otherDiscard) +
            PricingRefresh(strandedAudit, "started", Start.AddHours(-4), null, targetJobId: strandedPricing) +
            PricingRefresh(retryableAudit, "started", Start.AddHours(-4), null, targetJobId: retryable));

        var scan = await host.Get<CatalogStaleRefreshScan>().RunAsync(Cancellation);

        Assert.Equal((0, 1, 1), (scan.DiscardedJobs.Count, scan.FailedImports, scan.FailedPricingRefreshes));
        await using (var context = await host.ContextAsync())
        {
            var imports = await context.Imports.AsNoTracking().ToDictionaryAsync(static row => row.Id, Cancellation);
            Assert.Equal(("failed", StaleError), (imports[strandedImport].Status, imports[strandedImport].ErrorSummary));
            Assert.Equal(Start, CatalogFreshness.Utc(imports[strandedImport].FinishedAt));
            Assert.Equal("started", imports[otherImport].Status);
            var audits = await context.PricingRefreshes.AsNoTracking().ToDictionaryAsync(static row => row.Id, Cancellation);
            Assert.Equal(("failed", StaleError), (audits[strandedAudit].Status, audits[strandedAudit].ErrorSummary));
            Assert.Equal("started", audits[retryableAudit].Status);
        }

        Assert.Contains("jobs=0 imports=1 pricingRefreshes=1", Assert.Single(host.Events(1585)).Message, StringComparison.Ordinal);
        var again = await host.Get<CatalogStaleRefreshScan>().RunAsync(Cancellation);
        Assert.Equal((0, 0, 0), (again.DiscardedJobs.Count, again.FailedImports, again.FailedPricingRefreshes));
    }

    /// <summary>Baseline "Stale scan fails": the console still loads every section.</summary>
    [Fact]
    public async Task AFailingStaleScanStillLoadsTheConsole()
    {
        await using var host = await RecurringWorkTestHost.CreateAsync(fixture);
        var scan = ActivatorUtilities.CreateInstance<CatalogStaleRefreshScan>(host.Services, new FailingRecovery());
        var console = ActivatorUtilities.CreateInstance<CatalogConsoleReadModel>(host.Services, scan);

        var state = await console.LoadAsync(Cancellation);

        Assert.False(state.RefreshHealth.Degraded || state.CardData.Degraded || state.Pricing.Degraded);
        Assert.Contains("error=InvalidOperationException", Assert.Single(host.Events(1586)).Message, StringComparison.Ordinal);
    }

    /// <summary>
    /// Phoenix <c>get_job_summary/1</c>: only refresh kinds are summarized, and linked fields
    /// come from the latest audit by insertion.
    /// </summary>
    [Fact]
    public async Task JobSummariesLinkTheLatestAuditAndRejectOtherKinds()
    {
        await using var host = await RecurringWorkTestHost.CreateAsync(fixture);
        var pricingJob = await InsertJobAsync(host, CatalogJobKinds.PricingRefreshKind, JobStates.Completed, """{"force":true}""", Start.AddHours(-4));
        var refreshJob = await InsertJobAsync(host, CatalogJobKinds.RefreshKind, JobStates.Completed, SeedArgs, Start.AddHours(-4));
        var signalJob = await InsertJobAsync(host, CatalogJobKinds.SignalKind, JobStates.Completed, "{}", Start.AddHours(-4));
        var older = Guid.NewGuid();
        var newer = Guid.NewGuid();
        var import = Guid.NewGuid();
        await host.SeedAsync(
            PricingRefresh(older, "failed", Start.AddHours(-3), Start.AddHours(-3), targetJobId: pricingJob, errorSummary: "first try") +
            PricingRefresh(newer, "completed", Start.AddHours(-2), Start.AddHours(-2), targetJobId: pricingJob) +
            Import(import, sourceKind: "seed", finishedAt: Start.AddHours(-3), targetJobId: refreshJob));
        var summaries = host.Get<CatalogRefreshJobSummaries>();

        var pricing = (await summaries.GetAsync(pricingJob, Cancellation))!;
        var refresh = (await summaries.GetAsync(refreshJob, Cancellation))!;

        Assert.Equal((newer, "completed", (string?)null), (pricing.PricingRefreshId!.Value, pricing.PricingRefreshStatus, pricing.LastError));
        Assert.Null(pricing.ImportId);
        Assert.Equal((import, "completed", "seed", "Seed refresh"), (refresh.ImportId!.Value, refresh.ImportStatus, refresh.SourceKind, refresh.OperationLabel));
        Assert.Null(await summaries.GetAsync(signalJob, Cancellation));
        Assert.Null(await summaries.GetAsync(long.MaxValue, Cancellation));
    }

    /// <summary>
    /// Phoenix <c>list_recent_catalog_signal_evaluation_summaries/1</c>: newest by evaluation
    /// then insertion, capped, with a summary only for a <c>catalog.refresh</c> snapshot job.
    /// </summary>
    [Fact]
    public async Task SignalEvidenceIsNewestFirstCappedAndLinksOnlySnapshotJobs()
    {
        await using var host = await RecurringWorkTestHost.CreateAsync(fixture);
        var snapshotJob = await InsertJobAsync(host, CatalogJobKinds.RefreshKind, JobStates.Available, SnapshotArgs, Start.AddHours(-1));
        var signalJob = await InsertJobAsync(host, CatalogJobKinds.SignalKind, JobStates.Completed, "{}", Start.AddHours(-1));
        var import = Guid.NewGuid();
        await host.SeedAsync(Import(import, status: "started", insertedAt: Start.AddMinutes(-30), targetJobId: snapshotJob));
        var ids = Enumerable.Range(0, 10).Select(static _ => Guid.NewGuid()).ToArray();
        await using (var context = await host.ContextAsync())
        {
            for (var index = 0; index < ids.Length; index++)
            {
                // Rows 3 and 4 share an evaluation time; the later insertion sorts first.
                var evaluated = Start.UtcDateTime.AddMinutes(-(index == 4 ? 3 : index));
                context.RefreshSignalEvaluations.Add(new CatalogRefreshSignalEvaluationRow
                {
                    Id = ids[index],
                    Decision = index == 0 ? "queue" : index == 1 ? "reuse" : "skip",
                    SignalKeys = index == 0 ? ["bulk_data_changed"] : [],
                    ReasonSummary = "reason " + index.ToString(CultureInfo.InvariantCulture),
                    ObservedSetCodes = [],
                    TargetSnapshotJobId = index == 0 ? snapshotJob : index == 1 ? signalJob : null,
                    EvaluatedAt = DateTime.SpecifyKind(evaluated, DateTimeKind.Unspecified),
                    InsertedAt = DateTime.SpecifyKind(Start.UtcDateTime.AddSeconds(index), DateTimeKind.Unspecified),
                    UpdatedAt = DateTime.SpecifyKind(Start.UtcDateTime, DateTimeKind.Unspecified)
                });
            }

            await context.SaveChangesAsync(Cancellation);
        }

        var evidence = await host.Get<ICatalogSignalEvidenceReader>().ListRecentAsync(CatalogConsoleReadModel.RecentLimit, Cancellation);

        Assert.Equal([ids[0], ids[1], ids[2], ids[4], ids[3], ids[5], ids[6], ids[7]], evidence.Select(static row => row.Id));
        Assert.Equal((snapshotJob, import), (evidence[0].SnapshotJob!.Id, evidence[0].SnapshotJob!.ImportId!.Value));
        Assert.Equal(["bulk_data_changed"], evidence[0].SignalKeys);
        Assert.Equal(signalJob, evidence[1].SnapshotJobId);
        Assert.Null(evidence[1].SnapshotJob);
        Assert.Equal(Start, evidence[0].EvaluatedAt);
    }

    /// <summary>
    /// Refresh-health counts are a <c>COUNT</c> over the jobs table, not a page of
    /// <see cref="IJobReader.ListAsync"/>, so they are not capped at
    /// <see cref="JobListQuery.MaxLimit"/>.
    /// </summary>
    [Fact]
    public async Task RefreshHealthCountsJobsBeyondTheListLimit()
    {
        await using var host = await RecurringWorkTestHost.CreateAsync(fixture);
        const int Discarded = JobListQuery.MaxLimit + 7;
        await host.SeedAsync(Import(Guid.NewGuid(), finishedAt: Start.AddDays(-1)) + Oracle());
        await host.Fixture.ExecuteTargetAdminAsync(
            $"""
            INSERT INTO grimoire_operations.jobs
                (kind, queue, args, args_version, state, attempt, max_attempts, errors, inserted_at, scheduled_at,
                 attempted_at, discarded_at)
            SELECT {Text(CatalogJobKinds.RefreshKind)}, {Text(CatalogJobKinds.RefreshQueue)}, {Text(SnapshotArgs)}::jsonb, 1,
                   'discarded', 1, 1, '[]'::jsonb, {Tz(Start.AddHours(-2))} + make_interval(secs => n),
                   {Tz(Start.AddHours(-2))}, {Tz(Start.AddHours(-1))}, {Tz(Start.AddHours(-1))}
            FROM generate_series(1, {Discarded}) AS n;
            """,
            Cancellation);
        await InsertJobAsync(host, CatalogJobKinds.RefreshKind, JobStates.Available, SnapshotArgs, Start.AddMinutes(-5));
        await InsertJobAsync(host, CatalogJobKinds.PricingRefreshKind, JobStates.Discarded, "{}", Start.AddHours(-3), error: "gone");

        var reader = host.Get<IJobReader>();
        Assert.Equal(Discarded, await reader.CountAsync(CatalogJobKinds.RefreshKind, JobStates.Discarded, Cancellation));
        Assert.Equal(1, await reader.CountAsync(CatalogJobKinds.RefreshKind, JobStates.Available, Cancellation));
        Assert.Equal(0, await reader.CountAsync(CatalogJobKinds.RefreshKind, JobStates.Retryable, Cancellation));
        Assert.Equal(JobListQuery.MaxLimit, (await reader.ListAsync(new JobListQuery(State: JobStates.Discarded, Kinds: [CatalogJobKinds.RefreshKind]), Cancellation)).Count);

        var console = await host.Get<CatalogConsoleReadModel>().LoadAsync(Cancellation);

        var (cardHealth, pricingHealth) = (console.RefreshHealth.Value!.Domains[0], console.RefreshHealth.Value.Domains[1]);
        Assert.Equal(Discarded, cardHealth.OpenFailureCount);
        Assert.Equal((1, 1), (cardHealth.QueueState.QueuedCount, cardHealth.QueueState.ActiveCount));
        Assert.Equal(1, pricingHealth.OpenFailureCount);
    }

    private static async Task<long> InsertJobAsync(
        RecurringWorkTestHost host,
        string kind,
        string state,
        string args,
        DateTimeOffset insertedAt,
        DateTimeOffset? attemptedAt = null,
        string? error = null)
    {
        var queue = kind switch
        {
            CatalogJobKinds.RefreshKind => CatalogJobKinds.RefreshQueue,
            CatalogJobKinds.PricingRefreshKind => CatalogJobKinds.PricingRefreshQueue,
            _ => CatalogJobKinds.SignalQueue
        };
        var attempted = attemptedAt ?? (state == JobStates.Available ? null : insertedAt.AddMinutes(1));
        var errors = error is null
            ? "[]"
            : $$"""[{"attempt":1,"at":"{{insertedAt.AddMinutes(2).ToString("yyyy-MM-ddTHH:mm:ssZ", CultureInfo.InvariantCulture)}}","error":{{System.Text.Json.JsonSerializer.Serialize(error)}}}]""";
        return await host.Fixture.ScalarTargetAdminAsync<long>(
            $"""
            INSERT INTO grimoire_operations.jobs
                (kind, queue, args, args_version, state, attempt, max_attempts, errors, inserted_at, scheduled_at,
                 attempted_at, completed_at, discarded_at)
            VALUES ({Text(kind)}, {Text(queue)}, {Text(args)}::jsonb, 1, {Text(state)}, {(attempted is null ? 0 : 1)}, 3,
                    {Text(errors)}::jsonb, {Tz(insertedAt)}, {Tz(insertedAt)}, {Tz(attempted)},
                    {Tz(state == JobStates.Completed ? insertedAt.AddMinutes(2) : null)},
                    {Tz(state == JobStates.Discarded ? insertedAt.AddMinutes(2) : null)})
            RETURNING id;
            """,
            Cancellation);
    }

    private static string Tz(DateTimeOffset? value) =>
        value is { } instant
            ? "TIMESTAMPTZ '" + instant.UtcDateTime.ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture) + "+00'"
            : "NULL";

    private sealed class BlockingEvidenceReader : ICatalogSignalEvidenceReader
    {
        public TaskCompletionSource Started { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public TaskCompletionSource<bool> Abandoned { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public async Task<IReadOnlyList<CatalogSignalEvidence>> ListRecentAsync(int limit, CancellationToken cancellationToken)
        {
            Started.TrySetResult();
            try
            {
                await Task.Delay(Timeout.Infinite, cancellationToken);
            }
            catch (OperationCanceledException)
            {
                Abandoned.TrySetResult(true);
                throw;
            }

            return [];
        }
    }

    private sealed class FailingEvidenceReader : ICatalogSignalEvidenceReader
    {
        public Task<IReadOnlyList<CatalogSignalEvidence>> ListRecentAsync(int limit, CancellationToken cancellationToken) =>
            throw new InvalidOperationException("evidence unavailable");
    }

    private sealed class FailingProbe : ICatalogObservationProbe
    {
        public Task<CatalogObservation> ObserveAsync(CancellationToken cancellationToken) =>
            throw new TimeoutException("pricing source timed out");
    }

    /// <summary>
    /// The real job reader, except that either every count fails or the unfiltered recent list
    /// of catalog refresh jobs (card data's source, and no other section's) fails.
    /// </summary>
    private sealed class FailingJobReader(IJobReader inner, bool failCounts) : IJobReader
    {
        public Task<JobSummary?> GetAsync(long jobId, CancellationToken cancellationToken) =>
            inner.GetAsync(jobId, cancellationToken);

        public Task<IReadOnlyList<JobSummary>> ListAsync(JobListQuery query, CancellationToken cancellationToken) =>
            !failCounts && query.State is null && query.Kinds is { } kinds && kinds.Contains(CatalogJobKinds.RefreshKind)
                ? throw new InvalidOperationException("recent jobs unavailable")
                : inner.ListAsync(query, cancellationToken);

        public Task<int> CountAsync(string kind, string state, CancellationToken cancellationToken) =>
            failCounts
                ? throw new InvalidOperationException("job counts unavailable")
                : inner.CountAsync(kind, state, cancellationToken);
    }

    private sealed class FailingRecovery : IJobRecovery
    {
        public Task<JobRecoveryResult> RetryAsync(long jobId, string actor, CancellationToken cancellationToken) =>
            throw new NotSupportedException();

        public Task<JobRecoveryResult> CancelAsync(long jobId, string actor, CancellationToken cancellationToken) =>
            throw new NotSupportedException();

        public Task<IReadOnlyList<JobSummary>> DiscardStaleAsync(TimeSpan executingLongerThan, CancellationToken cancellationToken) =>
            throw new InvalidOperationException("operations store unavailable");
    }
}
