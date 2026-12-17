using Grimoire.Server.Features.Collection.Internal.Backup;
using Grimoire.Server.Features.Collection.Internal.Portability;
using Grimoire.Server.IntegrationTests.Persistence;
using static Grimoire.Server.Features.Collection.Internal.Backup.CollectionBackupFormat;

namespace Grimoire.Server.IntegrationTests.Collection.Backup;

/// <summary>
/// Every <c>cases.json</c> case marked for the web, through the import pipeline and the
/// <c>grimoire-backup</c> provider against PostgreSQL: the catalog seeded from
/// <c>catalog.json</c> as a seed bundle, <c>before</c> for the owner and
/// <c>otherOwnerBefore</c> for the other owner, then a preview checked against <c>expect</c>
/// and an apply whose stored copies, every member, equal <c>after</c> (compared as
/// <c>expect.freshIds</c> says) and <c>otherOwnerAfter</c>. A case that cannot apply leaves both
/// owners' copies as they were. Phone-only cases are not run.
/// </summary>
[Collection(CollectionDomainPostgreSqlTestGroup.Name)]
public sealed class CollectionBackupCasesPostgreSqlTests(PostgreSqlFixture fixture)
{
    private static CancellationToken Cancellation => TestContext.Current.CancellationToken;

    public static TheoryData<string> WebCases => [.. CollectionBackupContractFixtures.CasesFor(CollectionBackupContractFixtures.Web).Select(static item => item.Name)];

    [Theory]
    [MemberData(nameof(WebCases))]
    public async Task EveryWebCasePreviewsAndAppliesItsExpectedOutcome(string name)
    {
        var item = CollectionBackupContractFixtures.Cases.Single(entry => entry.Name == name);
        var expect = item.ExpectationFor(CollectionBackupContractFixtures.Web);
        await using var database = await CollectionBackupDatabase.CreateAsync(
            fixture, Cancellation, seedCatalog: item.Catalog != CollectionBackupContractFixtures.NoCatalog);
        var owner = CollectionBackupDatabase.Owner;
        var other = CollectionBackupDatabase.OtherOwner;
        var before = CollectionBackupStates.Copies(item.Before);
        var otherBefore = item.OtherOwnerBefore is null ? [] : CollectionBackupStates.Copies(item.OtherOwnerBefore);
        await database.InsertAsync(other, otherBefore, Cancellation);
        await database.InsertAsync(owner, before, Cancellation);
        var (pipeline, provider) = database.Imports();
        var file = item.FileBytes();
        var noAccountIds = item.NoAccountIds ?? CollectionImportPlanInput.UseIds;

        var preview = Assert.IsType<GrimoireBackupImportPlan>(
            await pipeline.PreviewAsync(provider, file, item.Mode, noAccountIds, owner, Cancellation));

        var plan = preview.Backup;
        Assert.Equal(expect.Complete, preview.Complete);
        Assert.Equal(expect.Complete, plan.Complete);
        Assert.Equal(expect.FileIssue, plan.FileIssue?.Code);
        Assert.Equal(
            Sorted(expect.FileIssueDetails ?? CollectionBackupIssue.NoDetails),
            Sorted(plan.FileIssue?.Details ?? CollectionBackupIssue.NoDetails));
        Assert.Equal(expect.Totals, new CollectionBackupExpectedTotals(
            plan.Totals.CopiesRead, plan.Totals.CopiesToCreate, plan.Totals.CopiesToUpdate, plan.Totals.CopiesUnchanged,
            plan.Totals.CopiesKeptNewer, plan.Totals.CopiesSkipped, plan.Totals.CopiesToDelete));
        Assert.Equal(expect.Rows.Count, plan.Rows.Count);
        foreach (var (want, row) in expect.Rows.Zip(plan.Rows))
        {
            Assert.Equal(want.Index, row.Index);
            Assert.Equal(want.Action, row.Action);
            Assert.Equal(want.RestoredCopyId, row.RestoredCopyId is { } restored ? IdText(restored) : null);
            var issues = plan.Issues.Where(issue => issue.Index == row.Index).ToList();
            Assert.Equal(want.Issues, issues.Select(static issue => issue.Code));
            foreach (var issue in issues)
            {
                var details = want.Details is not null && want.Details.TryGetValue(issue.Code, out var expected)
                    ? expected
                    : CollectionBackupIssue.NoDetails;
                Assert.Equal(Sorted(details), Sorted(issue.Details));
            }
        }

        // The preview changed nothing.
        Assert.Equal(before.OrderBy(static copy => copy.Id, IdOrder), await database.CopiesAsync(owner, Cancellation));

        var outcome = await pipeline.ApplyAsync(
            provider, file, item.Mode, noAccountIds, preview.PreviewFingerprint, owner, "app_api", Cancellation);

        if (expect.Complete)
        {
            Assert.IsType<CollectionImportApplyOutcome.Applied>(outcome);
            CollectionBackupStates.AssertAfter(
                expect,
                before,
                CollectionBackupReader.Read(file).Rows.Select(static row => row.CopyId).OfType<Guid>(),
                await database.CopiesAsync(owner, Cancellation));
            Assert.Equal(
                (expect.OtherOwnerAfter is null ? [] : CollectionBackupStates.Copies(expect.OtherOwnerAfter)).OrderBy(static copy => copy.Id, IdOrder),
                await database.CopiesAsync(other, Cancellation));
        }
        else
        {
            var incomplete = Assert.IsType<CollectionImportApplyOutcome.Incomplete>(outcome);
            Assert.Equal(preview.PreviewFingerprint, incomplete.Plan.PreviewFingerprint);
            Assert.Equal(before.OrderBy(static copy => copy.Id, IdOrder), await database.CopiesAsync(owner, Cancellation));
            Assert.Equal(otherBefore.OrderBy(static copy => copy.Id, IdOrder), await database.CopiesAsync(other, Cancellation));
        }
    }

    private static List<KeyValuePair<string, string>> Sorted(IReadOnlyDictionary<string, string> details) =>
        [.. details.OrderBy(static entry => entry.Key, StringComparer.Ordinal)];
}
