using Grimoire.GameRules.Snapshots;
using Grimoire.Server.Features.Playtesting.Internal.Persistence;
using Grimoire.Server.Infrastructure.Persistence;
using Grimoire.Server.IntegrationTests.Persistence;
using Microsoft.Extensions.DependencyInjection;
using static Grimoire.Server.IntegrationTests.Playtesting.Persistence.PlaytestingPersistenceTestSupport;

namespace Grimoire.Server.IntegrationTests.Playtesting.Persistence;

/// <summary>
/// The latest-ruleset reader through the web role behind a verified marker: the latest
/// completed ruleset by <c>ingested_at</c> and then <c>inserted_at</c>, mapped onto the rules
/// library's manifest; never a started or failed one; null when none is completed; and
/// unavailable, reading nothing, while the <c>rules</c> shape is absent or incompatible.
/// </summary>
[Collection(PlaytestingPersistencePostgreSqlTestGroup.Name)]
public sealed class PlaytestRulesetReaderPostgreSqlTests(PostgreSqlFixture fixture)
{
    private static CancellationToken Cancellation => TestContext.Current.CancellationToken;

    /// <summary>
    /// The failed ruleset ingested last is skipped; the latest completed one comes back with
    /// every manifest field from its row.
    /// </summary>
    [Fact]
    public async Task TheLatestCompletedRulesetIsReadAsTheManifest()
    {
        await fixture.ResetAsync(Cancellation);
        await MigrateAsync(fixture, Cancellation);
        await InsertRulesetRowsAsync(fixture, Cancellation);
        await using var guarded = await CreateGuardedAsync(fixture, Cancellation);

        var read = await guarded.GetRequiredService<IPlaytestRulesetReader>().ReadLatestCompletedAsync(Cancellation);

        var available = Assert.IsType<PlaytestRulesetRead.Available>(read);
        Assert.Equal(
            new RulesetManifest
            {
                RulesVersion = "rules-latest",
                EffectiveDate = new DateOnly(2026, 11, 14),
                SourceKind = "url",
                SourceUri = SentinelSourceUri,
                SourceSha256 = new string('b', 64),
                ParserVersion = "structural-v1",
                Status = "completed",
                RuleCount = 5,
                HeadingCount = 2
            },
            available.Latest);
    }

    public static TheoryData<string, string> Orderings() => new()
    {
        // A later ingestion wins even when it was inserted earlier.
        { "UPDATE public.mtg_rulesets SET ingested_at = '2026-11-21 00:00:00', inserted_at = '2026-10-01 00:00:00' WHERE rules_version = 'rules-older'", "rules-older" },

        // On equal ingestion times the later insertion wins.
        { "UPDATE public.mtg_rulesets SET ingested_at = '2026-11-20 10:00:00', inserted_at = '2026-11-20 10:00:02' WHERE rules_version = 'rules-older'", "rules-older" },
        { "UPDATE public.mtg_rulesets SET ingested_at = '2026-11-20 10:00:00', inserted_at = '2026-11-20 10:00:00' WHERE rules_version = 'rules-older'", "rules-latest" },

        // A started ruleset ingested after every other one is never read.
        { "UPDATE public.mtg_rulesets SET status = 'started' WHERE rules_version = 'rules-latest'", "rules-older" },

        // Completing the failed ruleset, ingested last, makes it the latest.
        { "UPDATE public.mtg_rulesets SET status = 'completed', error_summary = NULL WHERE rules_version = 'rules-failed'", "rules-failed" }
    };

    /// <summary>The order is <c>ingested_at</c> descending, then <c>inserted_at</c> descending, over completed rulesets only.</summary>
    [Theory]
    [MemberData(nameof(Orderings))]
    public async Task TheOrderIsIngestedThenInsertedOverCompletedRulesets(string arrangeSql, string expected)
    {
        await fixture.ResetAsync(Cancellation);
        await MigrateAsync(fixture, Cancellation);
        await InsertRulesetRowsAsync(fixture, Cancellation);
        await fixture.ExecuteMigratorAsync(arrangeSql, Cancellation);
        await using var guarded = await CreateGuardedAsync(fixture, Cancellation);

        var read = await guarded.GetRequiredService<IPlaytestRulesetReader>().ReadLatestCompletedAsync(Cancellation);

        Assert.Equal(expected, Assert.IsType<PlaytestRulesetRead.Available>(read).Latest?.RulesVersion);
    }

    /// <summary>With no ruleset, or only started and failed ones, the shape is available and there is no latest.</summary>
    [Theory]
    [InlineData(null)]
    [InlineData("UPDATE public.mtg_rulesets SET status = 'failed' WHERE status = 'completed'")]
    [InlineData("UPDATE public.mtg_rulesets SET status = 'started'")]
    public async Task NoCompletedRulesetReadsAsNone(string? arrangeSql)
    {
        await fixture.ResetAsync(Cancellation);
        await MigrateAsync(fixture, Cancellation);
        if (arrangeSql is not null)
        {
            await InsertRulesetRowsAsync(fixture, Cancellation);
            await fixture.ExecuteMigratorAsync(arrangeSql, Cancellation);
        }

        await using var guarded = await CreateGuardedAsync(fixture, Cancellation);

        var read = await guarded.GetRequiredService<IPlaytestRulesetReader>().ReadLatestCompletedAsync(Cancellation);

        Assert.Equal(new PlaytestRulesetRead.Available(null), read);
    }

    /// <summary>
    /// A missing or other-version <c>rules</c> row answers unavailable with that state and
    /// reads no ruleset table: here the tables are gone, so any read would fail.
    /// </summary>
    [Theory]
    [InlineData(null, nameof(PlaytestingState.Absent))]
    [InlineData("v2", nameof(PlaytestingState.Incompatible))]
    public async Task AnUnavailableRulesShapeReadsNothing(string? version, string state)
    {
        await fixture.ResetAsync(Cancellation);
        await MigrateAsync(fixture, Cancellation);
        await fixture.ExecuteMigratorAsync(
            "DROP TABLE public.mtg_rule_texts, public.mtg_rule_entries, public.mtg_rulesets;",
            Cancellation);
        await SetShapeRowAsync(fixture, RulesShape.ShapeName, version, Cancellation);
        await using var guarded = await CreateGuardedAsync(fixture, Cancellation);

        var read = await guarded.GetRequiredService<IPlaytestRulesetReader>().ReadLatestCompletedAsync(Cancellation);

        Assert.Equal(new PlaytestRulesetRead.Unavailable(Enum.Parse<PlaytestingState>(state)), read);
    }

    /// <summary>
    /// Banlist availability does not gate ruleset reads: without the <c>decks</c> or
    /// <c>catalog</c> row the latest ruleset is still read.
    /// </summary>
    [Theory]
    [InlineData("decks")]
    [InlineData("catalog")]
    public async Task OnlyTheRulesRowGatesTheRead(string shape)
    {
        await fixture.ResetAsync(Cancellation);
        await MigrateAsync(fixture, Cancellation);
        await InsertRulesetRowsAsync(fixture, Cancellation);
        await SetShapeRowAsync(fixture, shape, null, Cancellation);
        await using var guarded = await CreateGuardedAsync(fixture, Cancellation);

        var read = await guarded.GetRequiredService<IPlaytestRulesetReader>().ReadLatestCompletedAsync(Cancellation);

        Assert.Equal("rules-latest", Assert.IsType<PlaytestRulesetRead.Available>(read).Latest?.RulesVersion);
    }

    /// <summary>A provider whose marker is unverified answers unavailable as absent.</summary>
    [Fact]
    public async Task AnUnverifiedMarkerIsUnavailable()
    {
        await fixture.ResetAsync(Cancellation);
        await MigrateAsync(fixture, Cancellation);
        await InsertRulesetRowsAsync(fixture, Cancellation);
        await using var unguarded = CreateServices(fixture, RuntimeMode.PromoteAdmin);

        var read = await unguarded.GetRequiredService<IPlaytestRulesetReader>().ReadLatestCompletedAsync(Cancellation);

        Assert.Equal(new PlaytestRulesetRead.Unavailable(PlaytestingState.Absent), read);
    }
}
