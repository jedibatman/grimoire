using Grimoire.Server.Features.Decks.Internal.Persistence;
using Grimoire.Server.Features.Playtesting.Internal.Persistence;
using Grimoire.Server.Infrastructure.Persistence;
using Microsoft.Extensions.Logging.Abstractions;

namespace Grimoire.Server.IntegrationTests.Playtesting.Persistence;

/// <summary>
/// The rules shape step's one grant list and its facts, as data. No database is needed: the
/// statements and facts are fixed before any is run.
/// </summary>
public sealed class RulesShapeGrantsAndFactsTests
{
    private const string Role = "\"grimoire_web\"";

    private static RulesShapeStep Step => new(NullLogger<RulesShapeStep>.Instance);

    /// <summary>
    /// The step revokes only its own two tables, then grants exactly the four entries:
    /// <c>SELECT</c> and <c>INSERT</c> on both ruleset tables and <c>INSERT</c> on both banlist
    /// tables. It never revokes a banlist table, whose <c>SELECT</c> the deck step grants.
    /// </summary>
    [Fact]
    public void TheGrantStatementsAreTheRevokeAndTheFourEntryList()
    {
        Assert.Equal(
            [
                $"REVOKE ALL ON TABLE public.mtg_rule_entries, public.mtg_rulesets FROM {Role}",
                $"GRANT SELECT, INSERT ON TABLE public.mtg_rulesets TO {Role}",
                $"GRANT SELECT, INSERT ON TABLE public.mtg_rule_entries TO {Role}",
                $"GRANT INSERT ON TABLE public.mtg_banlist_snapshots TO {Role}",
                $"GRANT INSERT ON TABLE public.mtg_banlist_entries TO {Role}"
            ],
            Step.GrantStatements(Role));
        Assert.Equal(
            [
                ("public.mtg_rulesets", "SELECT,INSERT"),
                ("public.mtg_rule_entries", "SELECT,INSERT"),
                ("public.mtg_banlist_snapshots", "INSERT"),
                ("public.mtg_banlist_entries", "INSERT")
            ],
            RulesShapeStep.GrantList.Select(static entry => (entry.Table, string.Join(",", entry.Privileges))));
        Assert.Equal(DeckShape.BanlistTables.Order(StringComparer.Ordinal), RulesShape.BanlistTables);
    }

    /// <summary>
    /// The grant list is the one the deck fact check requires once a step at
    /// <see cref="MigrationStepOrder.RulesShape"/> is registered: the ruleset tables and the
    /// banlist tables the deck step names.
    /// </summary>
    [Fact]
    public void TheGrantListCoversTheTablesTheDeckFactCheckRequires()
    {
        Assert.Equal(DeckShapeStep.RulesetsTable, RulesShape.Rulesets);
        Assert.Equal(DeckShapeStep.RuleEntriesTable, RulesShape.RuleEntries);
        Assert.Equal(
            new[] { DeckShapeStep.RulesetsTable, DeckShapeStep.RuleEntriesTable }.Concat(DeckShape.BanlistTables)
                .Order(StringComparer.Ordinal),
            RulesShapeStep.FactTables.Order(StringComparer.Ordinal));
        Assert.Equal(MigrationStepOrder.RulesShape, Step.Order);
    }

    /// <summary>
    /// Twenty facts: for each of the four tables, one per forbidden privilege. <c>UPDATE</c> and
    /// <c>REFERENCES</c> also count a single column's grant; the others are table level. None
    /// names a granted privilege, so the granted list passes.
    /// </summary>
    [Fact]
    public void TheFactsForbidEveryOtherPrivilegeOnTheFourTables()
    {
        var facts = Step.PrivilegeFacts;

        Assert.Equal(20, facts.Count);
        Assert.Equal(facts.Count, facts.Select(static fact => fact.Violation).Distinct(StringComparer.Ordinal).Count());
        foreach (var table in RulesShapeStep.FactTables)
        {
            foreach (var privilege in new[] { "UPDATE", "DELETE", "TRUNCATE", "REFERENCES", "TRIGGER" })
            {
                var fact = Assert.Single(facts, fact => fact.Violation == RulesShapeStep.HoldsViolation(table, privilege));
                Assert.Contains($"has_table_privilege(@role, '{table}', '{privilege}')", fact.ViolationSql, StringComparison.Ordinal);
                Assert.Equal(
                    privilege is "UPDATE" or "REFERENCES",
                    fact.ViolationSql.Contains($"has_any_column_privilege(@role, '{table}', '{privilege}')", StringComparison.Ordinal));
            }
        }

        Assert.All(facts, static fact => Assert.DoesNotContain("'SELECT'", fact.ViolationSql, StringComparison.Ordinal));
        Assert.All(facts, static fact => Assert.DoesNotContain("'INSERT'", fact.ViolationSql, StringComparison.Ordinal));
        Assert.Equal(facts, ((IMigrationStep)Step).PrivilegeFactsFor(new HashSet<int> { MigrationStepOrder.DeckShape, MigrationStepOrder.RulesShape }));
    }

    /// <summary>The fact check owns the two ruleset tables, and never the banlist tables, which the deck shape owns.</summary>
    [Fact]
    public void TheOwnedTablesAreTheTwoRulesetTables()
    {
        Assert.Equal(
            [new OwnedTable("public", "mtg_rule_entries"), new OwnedTable("public", "mtg_rulesets")],
            RulesShape.OwnedTables);
        Assert.Equal(["public.mtg_rule_entries", "public.mtg_rulesets"], RulesShape.QualifiedTableNames);
        Assert.Equal("rules", RulesShape.ShapeName);
        Assert.Equal(1, RulesShape.ManifestVersionNumber);
    }
}
