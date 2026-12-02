using System.Diagnostics;
using System.Globalization;
using System.Runtime;
using System.Text.Json.Nodes;
using Grimoire.GameRules.Capabilities;
using Grimoire.GameRules.Compilation;
using Grimoire.Server.Features.Catalog.Internal.DeckSupport;
using Grimoire.Server.Features.Catalog.Internal.RulesSupport;
using Grimoire.Server.IntegrationTests.Persistence;
using Microsoft.Extensions.DependencyInjection;

namespace Grimoire.Server.IntegrationTests.Catalog.RulesSupport;

/// <summary>
/// The format snapshot's budgets (report-engine-coverage design Decision 5, task 4.7), measured
/// over the full committed catalog: a database the committed seed bundle was imported into
/// (<c>pnpm catalog:bootstrap --profile validate</c>), named by the web role's connection string
/// in <see cref="ConnectionVariable"/>. Explicit, so the default run and the gate skip it; it
/// only reads. Record the figures, with machine load, in the design's Implementation Evidence.
/// </summary>
public sealed class RulesSupportSnapshotBudgetTests
{
    /// <summary>The environment variable that holds the web role's connection string.</summary>
    public const string ConnectionVariable = "GRIMOIRE_RULES_SUPPORT_BUDGET_DATABASE";

    private const int Builds = 7;
    private const int PageSize = 50;
    private const double BuildBudgetMilliseconds = 15_000;
    private const double ReadBudgetMilliseconds = 50;
    private const double CardBudgetMilliseconds = 100;
    private const double SnapshotBudgetMegabytes = 128;

    private static CancellationToken Cancellation => TestContext.Current.CancellationToken;

    [Fact(Explicit = true)]
    public async Task TheFullCatalogSnapshotIsWithinItsBudgets()
    {
        await using var services = await ServicesAsync();
        var source = services.GetRequiredService<IRulesSupportCardSource>();
        var manifest = SupportManifest.Parse(File.ReadLines(RulesSupportSeed.ManifestPath)).Manifest;
        Assert.True(manifest.IsAvailable);
        var taxonomy = CapabilityTaxonomy.Embedded;

        // One build to warm the compiler, the connection pool, and the query plans.
        await BuildAsync(source, manifest, taxonomy);

        var streams = new double[Builds];
        var builds = new double[Builds];
        RulesSupportSnapshot? snapshot = null;
        for (var round = 0; round < Builds; round++)
        {
            snapshot = null;
            Collect();
            var start = Stopwatch.GetTimestamp();
            var builder = new RulesSupportSnapshotBuilder(manifest, taxonomy);
            Completed(await source.ReadAsync(builder, Cancellation));
            streams[round] = Stopwatch.GetElapsedTime(start).TotalMilliseconds;
            snapshot = builder.Build();
            builds[round] = Stopwatch.GetElapsedTime(start).TotalMilliseconds;
        }

        Report("snapshot build", builds, BuildBudgetMilliseconds);
        Write($"of which the facts stream and decisions: p50 {At(streams, 0.50):F0} ms, max {streams.Max():F0} ms");

        // Memory: the managed size three snapshots held at once retain, per snapshot, with the
        // manifest already loaded; several, so one measurement's noise is divided down.
        snapshot = null;
        var before = Collect();
        var held = new List<RulesSupportSnapshot>();
        for (var copy = 0; copy < 3; copy++)
        {
            held.Add(await BuildAsync(source, manifest, taxonomy));
        }

        var after = Collect();
        var retained = held[^1];
        var megabytes = (after - before) / 3d / 1024d / 1024d;
        Write($"snapshot: {retained.CardCount} cards, retained {megabytes:F1} MB each ({GCSettings.IsServerGC switch { true => "server", false => "workstation" }} GC)");
        Assert.True(megabytes <= SnapshotBudgetMegabytes, $"the snapshot retains {megabytes:F1} MB, over {SnapshotBudgetMegabytes} MB.");

        foreach (var format in retained.Formats)
        {
            var counts = format.Counts;
            Write($"{counts.Key}: legal {counts.LegalCards}, covered {counts.CoveredCards}, verified {counts.VerifiedCards}, not supported {counts.NotSupportedCards}, stale {counts.StaleCards}, not assessed {counts.NotAssessedCards}");
        }

        Report("aggregate read", AggregateReads(retained), ReadBudgetMilliseconds);
        Report("list read", ListReads(retained), ReadBudgetMilliseconds);
        GC.KeepAlive(held);
    }

    [Fact(Explicit = true)]
    public async Task TheFullCatalogOneCardReadIsWithinItsBudget()
    {
        await using var services = await ServicesAsync();
        var cards = services.GetRequiredService<CatalogDeckCards>();
        var manifest = SupportManifest.Parse(File.ReadLines(RulesSupportSeed.ManifestPath)).Manifest;
        var taxonomy = CapabilityTaxonomy.Embedded;
        var snapshot = await BuildAsync(services.GetRequiredService<IRulesSupportCardSource>(), manifest, taxonomy);

        // Every 20th card of the snapshot, in Oracle id order, after a short warm-up.
        var ids = snapshot.Cards.Keys.Order(StringComparer.Ordinal).Where(static (_, index) => index % 20 == 0).Select(Guid.Parse).ToArray();
        foreach (var id in ids.Take(50))
        {
            await cards.GetRulesSupportCardAsync(id, Cancellation);
        }

        var timings = new double[ids.Length];
        for (var index = 0; index < ids.Length; index++)
        {
            var start = Stopwatch.GetTimestamp();
            var found = Assert.IsType<CatalogRulesSupportCard.Found>(await cards.GetRulesSupportCardAsync(ids[index], Cancellation));
            var facts = RulesSupportFacts.From(found.Facts);
            CardRulesSupport.From(facts, CapabilityBundle.Decide(facts, manifest), found.StoredCommanderLegality, taxonomy);
            timings[index] = Stopwatch.GetElapsedTime(start).TotalMilliseconds;
        }

        Report("one-card read", timings, CardBudgetMilliseconds);
    }

    [Fact(Explicit = true)]
    public void TheParsedManifestGrowthFromFaceReasonsIsRecorded()
    {
        var lines = File.ReadAllLines(RulesSupportSeed.ManifestPath);
        var withoutReasons = lines.Select(static (line, index) => index == 0 ? line : WithoutReasons(line)).ToArray();
        var reasons = SupportManifest.Parse(lines).Manifest.Rows.Values.Sum(static row => row.Faces.Sum(static face => face.Reasons.Length));

        var without = Retained(withoutReasons);
        var with = Retained(lines);
        Write($"parsed manifest: {without / 1024d / 1024d:F1} MB without face reasons, {with / 1024d / 1024d:F1} MB with them ({reasons} reasons), growth {(with - without) / 1024d / 1024d:F1} MB");
    }

    private static string WithoutReasons(string line)
    {
        var row = JsonNode.Parse(line)!.AsObject();
        row["reasons"] = new JsonArray();
        return row.ToJsonString();
    }

    private static long Retained(string[] lines)
    {
        var before = Collect();
        var manifest = SupportManifest.Parse(lines).Manifest;
        var after = Collect();
        Assert.True(manifest.IsAvailable);
        GC.KeepAlive(manifest);
        return after - before;
    }

    private static double[] AggregateReads(RulesSupportSnapshot snapshot)
    {
        // The overview reads every format's counts; a format page reads one format's counts and
        // both ranked blocker groups.
        var timings = new List<double>();
        for (var round = 0; round < 200; round++)
        {
            var start = Stopwatch.GetTimestamp();
            var overview = snapshot.Formats.Select(static format => format.Counts).ToArray();
            timings.Add(Stopwatch.GetElapsedTime(start).TotalMilliseconds);
            GC.KeepAlive(overview);
            foreach (var format in snapshot.Formats)
            {
                start = Stopwatch.GetTimestamp();
                var page = (snapshot.Format(format.Key)!.Counts, format.CapabilityBlockers.ToArray(), format.OtherBlockers.ToArray());
                timings.Add(Stopwatch.GetElapsedTime(start).TotalMilliseconds);
                GC.KeepAlive(page);
            }
        }

        return [.. timings];
    }

    private static double[] ListReads(RulesSupportSnapshot snapshot)
    {
        // Each format, status, and its top blocker (or none), at the first, a middle, and the
        // last page: the filter and the skip a list request pays.
        var timings = new List<double>();
        foreach (var format in snapshot.Formats)
        {
            var blockers = format.CapabilityBlockers.Concat(format.OtherBlockers).Take(3).Select(static entry => entry.Blocker.Key).Prepend(null);
            foreach (var status in RulesSupportListStatuses.All)
            {
                foreach (var blocker in blockers)
                {
                    var filtered = Filter(format, status, blocker).Count();
                    var last = Math.Max(0, (filtered - 1) / PageSize);
                    foreach (var page in new[] { 0, last / 2, last })
                    {
                        for (var round = 0; round < 5; round++)
                        {
                            var start = Stopwatch.GetTimestamp();
                            var entries = Filter(format, status, blocker).Skip(page * PageSize).Take(PageSize).ToArray();
                            var total = blocker is null ? format.List(status).Length : Filter(format, status, blocker).Count();
                            timings.Add(Stopwatch.GetElapsedTime(start).TotalMilliseconds);
                            GC.KeepAlive(entries);
                            GC.KeepAlive(total);
                        }
                    }
                }
            }
        }

        return [.. timings];
    }

    private static IEnumerable<RulesSupportSnapshotCard> Filter(RulesSupportFormat format, string status, string? blocker) =>
        blocker is null ? format.List(status) : format.List(status).Where(card => card.BlockerKeys.Contains(blocker, StringComparer.Ordinal));

    private static async Task<RulesSupportSnapshot> BuildAsync(IRulesSupportCardSource source, SupportManifest manifest, CapabilityTaxonomy taxonomy)
    {
        var builder = new RulesSupportSnapshotBuilder(manifest, taxonomy);
        Completed(await source.ReadAsync(builder, Cancellation));
        return builder.Build();
    }

    private static void Completed(RulesSupportCardsRead read) =>
        Assert.True(read is RulesSupportCardsRead.Completed, $"the facts stream answered {read}.");

    /// <summary>A guarded one-shot provider, so the database guard verifies the marker before any catalog read.</summary>
    private static Task<ServiceProvider> ServicesAsync()
    {
        var connection = Environment.GetEnvironmentVariable(ConnectionVariable);
        Assert.False(string.IsNullOrWhiteSpace(connection), $"set {ConnectionVariable} to the web role's connection string.");
        return ServerServices.CreateGuardedAsync(
            new Dictionary<string, string?>
            {
                ["ConnectionStrings:Platform"] = connection,
                ["Platform:WebRole"] = PostgreSqlFixture.WebRole
            },
            Cancellation);
    }

    private static long Collect()
    {
        GC.Collect(GC.MaxGeneration, GCCollectionMode.Forced, blocking: true, compacting: true);
        GC.WaitForPendingFinalizers();
        GC.Collect(GC.MaxGeneration, GCCollectionMode.Forced, blocking: true, compacting: true);
        return GC.GetTotalMemory(forceFullCollection: true);
    }

    private static double At(double[] sorted, double share)
    {
        var copy = sorted.Order().ToArray();
        return copy[Math.Min(copy.Length - 1, (int)Math.Ceiling(share * copy.Length) - 1)];
    }

    private static void Report(string part, double[] timings, double budget)
    {
        Write($"{part}: {timings.Length} reads, p50 {At(timings, 0.50):F3} ms, p95 {At(timings, 0.95):F3} ms, p99 {At(timings, 0.99):F3} ms, max {timings.Max():F3} ms");
        Assert.True(At(timings, 0.95) <= budget, $"{part} p95 {At(timings, 0.95):F3} ms exceeds {budget} ms.");
    }

    private static void Write(FormattableString line) =>
        TestContext.Current.TestOutputHelper?.WriteLine(line.ToString(CultureInfo.InvariantCulture));
}
