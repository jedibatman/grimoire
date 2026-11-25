using Grimoire.Server.Features.Analytics.Internal.Persistence;
using Grimoire.Server.Infrastructure.Persistence;
using Microsoft.Extensions.Logging.Abstractions;

namespace Grimoire.Server.IntegrationTests.Analytics.Persistence;

/// <summary>
/// The analytics step's grant list and facts, without a database: least privilege per
/// table, and one fact per forbidden privilege per table, each naming the table and the
/// privilege.
/// </summary>
public sealed class AnalyticsPrivilegeFactsTests
{
    private static readonly AnalyticsShapeStep Step = new(NullLogger<AnalyticsShapeStep>.Instance);

    [Fact]
    public void TheGrantListGivesEachTableItsLeastPrivilege()
    {
        Assert.Equal(
            [
                "REVOKE ALL ON TABLE public.collection_value_snapshot_positions, public.collection_value_snapshots, public.product_events FROM \"grimoire_web\"",
                "GRANT SELECT, INSERT, UPDATE ON TABLE public.collection_value_snapshots TO \"grimoire_web\"",
                "GRANT SELECT, INSERT, DELETE ON TABLE public.collection_value_snapshot_positions TO \"grimoire_web\"",
                "GRANT SELECT, INSERT ON TABLE public.product_events TO \"grimoire_web\""
            ],
            Step.GrantStatements("\"grimoire_web\""));
    }

    [Fact]
    public void EachTableHasOneFactPerForbiddenPrivilegeAndOneForOwnership()
    {
        Assert.Equal(
            [
                "it lacks SELECT, INSERT, or UPDATE on public.collection_value_snapshots",
                "it holds DELETE on public.collection_value_snapshots",
                "it holds TRUNCATE on public.collection_value_snapshots",
                "it holds REFERENCES on public.collection_value_snapshots",
                "it holds TRIGGER on public.collection_value_snapshots",
                "it owns public.collection_value_snapshots",
                "it lacks SELECT, INSERT, or DELETE on public.collection_value_snapshot_positions",
                "it holds UPDATE on public.collection_value_snapshot_positions",
                "it holds TRUNCATE on public.collection_value_snapshot_positions",
                "it holds REFERENCES on public.collection_value_snapshot_positions",
                "it holds TRIGGER on public.collection_value_snapshot_positions",
                "it owns public.collection_value_snapshot_positions",
                "it lacks SELECT or INSERT on public.product_events",
                "it holds UPDATE on public.product_events",
                "it holds DELETE on public.product_events",
                "it holds TRUNCATE on public.product_events",
                "it holds REFERENCES on public.product_events",
                "it holds TRIGGER on public.product_events",
                "it owns public.product_events"
            ],
            Step.PrivilegeFacts.Select(static fact => fact.Violation));
        Assert.Equal(Step.PrivilegeFacts, ((IMigrationStep)Step).PrivilegeFactsFor(new HashSet<int> { MigrationStepOrder.AnalyticsShape }));
    }

    /// <summary>
    /// <c>UPDATE</c> and <c>REFERENCES</c> are checked on any single column as well; the
    /// table-only privileges are checked at table level.
    /// </summary>
    [Fact]
    public void ColumnGrantablePrivilegesAreCheckedOnEveryColumn()
    {
        var facts = Step.PrivilegeFacts.ToDictionary(static fact => fact.Violation, static fact => fact.ViolationSql, StringComparer.Ordinal);

        Assert.Equal(
            "(has_table_privilege(@role, 'public.product_events', 'UPDATE') OR has_any_column_privilege(@role, 'public.product_events', 'UPDATE'))",
            facts[AnalyticsShapeStep.HoldsViolation(AnalyticsShape.ProductEvents, "UPDATE")]);
        Assert.Equal(
            "(has_table_privilege(@role, 'public.collection_value_snapshots', 'REFERENCES') OR has_any_column_privilege(@role, 'public.collection_value_snapshots', 'REFERENCES'))",
            facts[AnalyticsShapeStep.HoldsViolation(AnalyticsShape.Snapshots, "REFERENCES")]);
        Assert.Equal(
            "has_table_privilege(@role, 'public.product_events', 'DELETE')",
            facts[AnalyticsShapeStep.HoldsViolation(AnalyticsShape.ProductEvents, "DELETE")]);
        Assert.Equal(
            "NOT (has_table_privilege(@role, 'public.product_events', 'SELECT') AND has_table_privilege(@role, 'public.product_events', 'INSERT'))",
            facts[AnalyticsShapeStep.LacksViolation(AnalyticsShape.ProductEvents)]);
    }
}
