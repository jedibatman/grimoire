using Grimoire.GameRules.Snapshots;
using Microsoft.EntityFrameworkCore;

namespace Grimoire.Server.Features.Playtesting.Internal.Persistence;

/// <summary>
/// Reads the latest completed ruleset as the rules library's <see cref="RulesetManifest"/>.
/// It probes the <c>rules</c> state first and reads nothing unless it is available. Started
/// and failed rulesets are never returned. The latest is the one with the newest
/// <c>ingested_at</c>, then the newest <c>inserted_at</c>; the identifier breaks a remaining
/// tie so the answer is stable. It logs nothing.
/// </summary>
internal sealed class PlaytestRulesetReader(
    IPlaytestingAvailabilityProbe probe,
    IDbContextFactory<PlaytestingDbContext> contexts) : IPlaytestRulesetReader
{
    public const string CompletedStatus = "completed";

    /// <summary>
    /// The completed rulesets, latest first: the newest <c>ingested_at</c>, then the newest
    /// <c>inserted_at</c>, then the identifier. Readiness and the mechanic glossary both take
    /// their latest ruleset from this one ordering.
    /// </summary>
    public static IOrderedQueryable<RulesetRow> LatestCompletedFirst(IQueryable<RulesetRow> rulesets) =>
        rulesets
            .Where(static ruleset => ruleset.Status == CompletedStatus)
            .OrderByDescending(static ruleset => ruleset.IngestedAt)
            .ThenByDescending(static ruleset => ruleset.InsertedAt)
            .ThenByDescending(static ruleset => ruleset.Id);

    public async Task<PlaytestRulesetRead> ReadLatestCompletedAsync(CancellationToken cancellationToken)
    {
        var availability = await probe.ProbeAsync(cancellationToken);
        if (!availability.RulesAvailable)
        {
            return new PlaytestRulesetRead.Unavailable(availability.Rules);
        }

        await using var context = await contexts.CreateDbContextAsync(cancellationToken);
        var latest = await LatestCompletedFirst(context.Rulesets.AsNoTracking())
            .Select(static ruleset => new RulesetManifest
            {
                RulesVersion = ruleset.RulesVersion,
                EffectiveDate = ruleset.EffectiveDate,
                SourceKind = ruleset.SourceKind,
                SourceUri = ruleset.SourceUri,
                SourceSha256 = ruleset.SourceSha256,
                ParserVersion = ruleset.ParserVersion,
                Status = ruleset.Status,
                RuleCount = ruleset.RuleCount,
                HeadingCount = ruleset.HeadingCount
            })
            .FirstOrDefaultAsync(cancellationToken);

        return new PlaytestRulesetRead.Available(latest);
    }
}
