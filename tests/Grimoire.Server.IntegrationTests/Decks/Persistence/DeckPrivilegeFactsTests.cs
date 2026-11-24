using Grimoire.Server.Features.Decks.Internal.Persistence;
using Grimoire.Server.Infrastructure.Persistence;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging.Abstractions;

namespace Grimoire.Server.IntegrationTests.Decks.Persistence;

/// <summary>
/// The deck step chooses its facts from the registered step orders the runner passes it,
/// without resolving any step: no database is needed, because the facts are chosen before
/// any is evaluated.
/// </summary>
public sealed class DeckPrivilegeFactsTests
{
    private static readonly DeckShapeStep Step = new(NullLogger<DeckShapeStep>.Instance);

    [Fact]
    public void WithoutTheRulesStepNoRulesetFactIsEvaluated()
    {
        var facts = CreateRunner(Step, new OtherStep(MigrationStepOrder.CollectionShape)).StepPrivilegeFacts([Step]);

        Assert.DoesNotContain(facts, static fact => fact.ViolationSql.Contains("mtg_rule", StringComparison.Ordinal));
        Assert.Equal(2, facts.Count(static fact => fact.Violation == DeckShapeStep.BanlistInsertViolation));
        Assert.DoesNotContain(facts, static fact => fact.Violation is
            DeckShapeStep.LacksRulesetGrantViolation or
            DeckShapeStep.LacksBanlistInsertViolation or
            DeckShapeStep.RulesetTableExtraViolation);
        Assert.Equal(Step.PrivilegeFacts, facts);
    }

    [Fact]
    public void WithTheRulesStepTheFourEntryListIsRequired()
    {
        var facts = CreateRunner(
                Step,
                new OtherStep(MigrationStepOrder.CollectionShape),
                new OtherStep(MigrationStepOrder.RulesShape))
            .StepPrivilegeFacts([Step]);

        Assert.DoesNotContain(facts, static fact => fact.Violation == DeckShapeStep.BanlistInsertViolation);
        Assert.Equal(
            [
                $"NOT (has_table_privilege(@role, '{DeckShapeStep.RulesetsTable}', 'SELECT') AND has_table_privilege(@role, '{DeckShapeStep.RulesetsTable}', 'INSERT'))",
                $"NOT (has_table_privilege(@role, '{DeckShapeStep.RuleEntriesTable}', 'SELECT') AND has_table_privilege(@role, '{DeckShapeStep.RuleEntriesTable}', 'INSERT'))",
                $"NOT has_table_privilege(@role, '{DeckShape.BanlistSnapshots}', 'INSERT')",
                $"NOT has_table_privilege(@role, '{DeckShape.BanlistEntries}', 'INSERT')"
            ],
            facts
                .Where(static fact => fact.Violation is DeckShapeStep.LacksRulesetGrantViolation or DeckShapeStep.LacksBanlistInsertViolation)
                .Select(static fact => fact.ViolationSql));
        Assert.Equal(2, facts.Count(static fact => fact.Violation == DeckShapeStep.RulesetTableExtraViolation));

        // Every fact that holds without the rules step still holds with it, except the banlist INSERT ban.
        Assert.All(
            Step.PrivilegeFacts.Where(static fact => fact.Violation != DeckShapeStep.BanlistInsertViolation),
            fact => Assert.Contains(fact, facts));
    }

    [Fact]
    public void TheGrantListGivesTheBanlistTablesSelectOnly()
    {
        var statements = Step.GrantStatements("\"grimoire_web\"");

        Assert.Equal(
            [
                "REVOKE ALL ON TABLE public.deck_commanders, public.deck_entries, public.decks, public.mtg_banlist_entries, public.mtg_banlist_snapshots FROM \"grimoire_web\"",
                "GRANT SELECT, INSERT, UPDATE, DELETE ON TABLE public.decks, public.deck_entries, public.deck_commanders TO \"grimoire_web\"",
                "GRANT SELECT ON TABLE public.mtg_banlist_snapshots, public.mtg_banlist_entries TO \"grimoire_web\""
            ],
            statements);
    }

    private static PlatformMigrationRunner CreateRunner(params IMigrationStep[] steps)
    {
        // Choosing facts reads only the registered steps; the other collaborators are unused.
        return new PlatformMigrationRunner(
            new ConfigurationBuilder().Build(),
            [],
            null!,
            null!,
            null!,
            steps,
            NullLogger<PlatformMigrationRunner>.Instance);
    }

    private sealed class OtherStep(int order) : IMigrationStep
    {
        public int Order => order;

        public IReadOnlyList<PrivilegeFact> PrivilegeFacts { get; } = [];

        public Task PreflightAsync(MigrationRun run, CancellationToken cancellationToken) => Task.CompletedTask;

        public Task RunAsync(MigrationRun run, CancellationToken cancellationToken) => Task.CompletedTask;

        public IReadOnlyList<string> GrantStatements(string quotedWebRole) => [];
    }
}
