using Grimoire.Server.Features.Catalog.Contracts;
using Grimoire.Server.Features.Collection.Internal.Backup;
using Grimoire.Server.Features.Collection.Internal.Portability;
using Grimoire.Server.Features.Collection.Internal.Rules;
using static Grimoire.Server.Features.Collection.Internal.Backup.CollectionBackupFormat;
using static Grimoire.Server.IntegrationTests.Collection.Backup.CollectionBackupTestFiles;

namespace Grimoire.Server.IntegrationTests.Collection.Backup;

/// <summary>
/// <c>CollectionBackupPlanner</c>, in memory: every <c>cases.json</c> case marked for the web,
/// seeded from <c>catalog.json</c> and the case's state files as plain records, then focused
/// cases for ties, replace, deletions, change groups, caps, and warnings.
/// </summary>
public sealed class CollectionBackupPlannerTests
{
    private const string BoltPrint = "b14fae63-2e82-49c1-8e62-d84a65f27479";

    private const string CounterspellPrint = "3a8c2e5d-9f41-4b7a-a2c6-5e0d1f7b8c93";

    private static readonly Guid Owner = Guid.Parse(CollectionBackupContractFixtures.CasesJson.GetProperty("owner").GetString()!);

    private static readonly DateTime Now = CollectionBackupStates.Instant(CollectionBackupContractFixtures.CasesJson.GetProperty("now").GetString()!);

    private static readonly DateTime Time = CollectionBackupStates.Instant(Timestamp);

    private static readonly string OwnerMarker = CollectionBackupContractFixtures.AccountMarkers.Owner;

    private static readonly string OtherMarker = CollectionBackupContractFixtures.AccountMarkers.OtherOwner;

    public static TheoryData<string> WebCases => [.. CollectionBackupContractFixtures.CasesFor(CollectionBackupContractFixtures.Web).Select(static item => item.Name)];

    // cases.json

    [Theory]
    [MemberData(nameof(WebCases))]
    public void EveryWebCasePlansItsExpectedOutcome(string name)
    {
        var item = CollectionBackupContractFixtures.Cases.Single(entry => entry.Name == name);
        var expect = item.ExpectationFor(CollectionBackupContractFixtures.Web);
        var catalogReady = item.Catalog != CollectionBackupContractFixtures.NoCatalog;
        var before = CollectionBackupStates.Copies(item.Before);

        var plan = CollectionBackupPlanner.Plan(
            CollectionBackupReader.Read(item.FileBytes()),
            item.Mode == MergeMode ? CollectionBackupMode.Merge : CollectionBackupMode.Replace,
            item.NoAccountIds == CollectionImportPlanInput.NewIds ? CollectionBackupNoAccountIds.New : CollectionBackupNoAccountIds.Use,
            catalogReady,
            catalogReady ? CollectionBackupStates.Prints() : new Dictionary<Guid, CatalogPrintReference>(),
            before,
            Owner,
            Now);

        Assert.Equal(expect.Complete, plan.Complete);
        Assert.Equal(expect.FileIssue, plan.FileIssue?.Code);
        if (plan.FileIssue is { } fileIssue)
        {
            // The file-level issue is listed first, with its details, and an incomplete plan
            // deletes nothing and lists no delete group.
            Assert.Equal(expect.FileIssue, plan.Issues[0].Code);
            Assert.Same(fileIssue, Assert.Single(plan.Issues, static issue => issue.Index is null));
            Assert.Equal(SortedDetails(expect.FileIssueDetails ?? CollectionBackupIssue.NoDetails), SortedDetails(fileIssue.Details));
            Assert.Empty(plan.Deletions);
            Assert.DoesNotContain(plan.Changes, static group => group.Action == CollectionBackupTokens.Delete);
        }
        else
        {
            Assert.Null(expect.FileIssueDetails);
        }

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
                Assert.Equal(SortedDetails(details), SortedDetails(issue.Details));
            }
        }

        if (expect.After is not null)
        {
            var others = item.OtherOwnerBefore is null ? [] : CollectionBackupStates.Copies(item.OtherOwnerBefore);
            var fileIds = CollectionBackupReader.Read(item.FileBytes()).Rows.Select(static row => row.CopyId).OfType<Guid>();
            CollectionBackupStates.AssertAfter(expect, before, fileIds, Apply(plan, before, others));
        }
    }

    // Merge and replace actions

    [Fact]
    public void ATieWithEqualFieldsIsUnchangedWithNoWarning()
    {
        var plan = Plan(File(Copy()), CollectionBackupMode.Merge, [Stored(1)]);

        var row = Assert.Single(plan.Rows);
        Assert.Equal(CollectionBackupTokens.Unchanged, row.Action);
        Assert.Empty(plan.Issues);
        Assert.Empty(plan.Changes);
    }

    [Theory]
    [InlineData("notes", "\"different\"")]
    [InlineData("inserted_at", "\"2026-05-01T10:00:00Z\"")]
    [InlineData("condition", "\"mint\"")]
    public void ATieWithAnotherMemberDifferentKeepsTheStoredCopyAndWarns(string member, string raw)
    {
        var plan = Plan(File(Copy((member, raw))), CollectionBackupMode.Merge, [Stored(1)]);

        Assert.Equal(CollectionBackupTokens.Unchanged, Assert.Single(plan.Rows).Action);
        Assert.Equal([Codes.SameTimeDiffers], plan.Issues.Select(static issue => issue.Code));
    }

    [Fact]
    public void MergeKeepsANewerStoredCopy()
    {
        var plan = Plan(File(Copy(("notes", "\"older\""))), CollectionBackupMode.Merge, [Stored(1) with { UpdatedAt = Time.AddSeconds(1) }]);

        Assert.Equal(CollectionBackupTokens.KeptNewer, Assert.Single(plan.Rows).Action);
        Assert.Empty(plan.Issues);
    }

    [Theory]
    [InlineData(0, -1)]
    [InlineData(-1, 0)]
    [InlineData(0, 1)]
    public void ReplaceComparesTimestamps(int insertedShift, int updatedShift)
    {
        var stored = Stored(1) with { InsertedAt = Time.AddDays(insertedShift - 1), UpdatedAt = Time.AddSeconds(updatedShift) };
        var file = File(Copy(("inserted_at", Quoted(Stamp(Time.AddDays(-1))))));

        var plan = Plan(file, CollectionBackupMode.Replace, [stored]);

        Assert.Equal(CollectionBackupTokens.Update, Assert.Single(plan.Rows).Action);
        Assert.Empty(plan.Issues);
    }

    [Fact]
    public void ReplaceLeavesAnEqualCopyUnchanged()
    {
        var plan = Plan(File(Copy()), CollectionBackupMode.Replace, [Stored(1)]);

        Assert.Equal(CollectionBackupTokens.Unchanged, Assert.Single(plan.Rows).Action);
        Assert.Empty(plan.Deletions);
    }

    [Fact]
    public void DeletionsAreExactlyTheOwnersCopiesOutsideTheRestoredIds()
    {
        CollectionBackupCopy[] stored = [Stored(4), Stored(1), Stored(3), Stored(2)];
        var file = File(Copy(("id", Quoted(Id(1)))), Copy(("id", Quoted(Id(3)))), Copy(("id", Quoted(Id(5)))));

        var replace = Plan(file, CollectionBackupMode.Replace, stored);
        var merge = Plan(file, CollectionBackupMode.Merge, stored);

        Assert.Equal([Guid.Parse(Id(2)), Guid.Parse(Id(4))], replace.Deletions.Select(static copy => copy.Id));
        Assert.Equal(2, replace.Totals.CopiesToDelete);
        Assert.Equal(Guid.Parse(Id(3)), replace.Rows[1].RestoredCopyId);
        Assert.Empty(merge.Deletions);
        Assert.Equal(0, merge.Totals.CopiesToDelete);
    }

    [Fact]
    public void AnIncompleteReplaceCountsActionsButDeletesNothing()
    {
        var file = File(Copy(("id", Quoted(Id(5)))), Copy(("id", Quoted(Id(6))), ("game", "\"chess\"")));

        var plan = Plan(file, CollectionBackupMode.Replace, [Stored(1), Stored(2)]);

        Assert.False(plan.Complete);
        Assert.Equal(Codes.RowErrorsBlockReplace, plan.FileIssue?.Code);
        Assert.Equal(new CollectionBackupTotals(2, 1, 0, 0, 0, 1, 0), plan.Totals);
        Assert.Empty(plan.Deletions);
        Assert.Equal([CollectionBackupTokens.Create], plan.Changes.Select(static group => group.Action));
    }

    [Fact]
    public void MergeWithOnlyRowErrorsHasNothingToImport()
    {
        var plan = Plan(File(Copy(("game", "\"chess\""))), CollectionBackupMode.Merge, []);

        Assert.False(plan.Complete);
        Assert.Equal([Codes.NoImportableCopies, Codes.InvalidGame], plan.Issues.Select(static issue => issue.Code));
        Assert.Equal(new CollectionBackupTotals(1, 0, 0, 0, 0, 1, 0), plan.Totals);
    }

    [Fact]
    public void AnUnreadyCatalogEvaluatesNoRow()
    {
        var plan = Plan(File(Copy(("game", "\"chess\"")), Copy(("id", Quoted(Id(2))))), CollectionBackupMode.Replace, [Stored(9)], catalogReady: false);

        Assert.False(plan.Complete);
        Assert.Equal([Codes.CatalogNotSynced], plan.Issues.Select(static issue => issue.Code));
        Assert.Empty(plan.Rows);
        Assert.Empty(plan.Deletions);
        Assert.Empty(plan.Changes);
        Assert.Equal(new CollectionBackupTotals(2, 0, 0, 0, 0, 0, 0), plan.Totals);
    }

    [Fact]
    public void AReadersFileIssueStopsThePlanWithItsHeader()
    {
        var plan = Plan(CollectionBackupContractFixtures.Bytes("invalid/version-2.grimoirebackup"), CollectionBackupMode.Merge, [Stored(1)]);

        Assert.False(plan.Complete);
        Assert.Equal([Codes.NewerVersion], plan.Issues.Select(static issue => issue.Code));
        Assert.Equal("2", plan.Header!.Version);
        Assert.Equal(new CollectionBackupTotals(1, 0, 0, 0, 0, 0, 0), plan.Totals);
    }

    [Fact]
    public void ALocalClockIsRefused() =>
        Assert.Throws<ArgumentException>(() => CollectionBackupPlanner.Plan(
            CollectionBackupReader.Read(File(Copy())), CollectionBackupMode.Merge, CollectionBackupNoAccountIds.Use, true, CollectionBackupStates.Prints(), [], Owner,
            DateTime.SpecifyKind(Now, DateTimeKind.Local)));

    // The account match

    [Fact]
    public void ASameAndANoneFilePlanTheSameRows()
    {
        var newer = Quoted(Stamp(Time.AddHours(1)));
        string[] copies = [Copy(("id", Quoted(Id(1))), ("updated_at", newer)), Copy(("id", Quoted(Id(2)))), Copy(("id", Quoted(Id(5))))];
        CollectionBackupCopy[] stored = [Stored(1), Stored(2), Stored(3)];

        foreach (var mode in new[] { CollectionBackupMode.Merge, CollectionBackupMode.Replace })
        {
            var same = Plan(FileWithAccount(Quoted(OwnerMarker), "1", copies), mode, stored);
            var none = Plan(File(copies), mode, stored);

            Assert.Equal(CollectionBackupAccountMatch.Same, same.Account);
            Assert.Equal(CollectionBackupAccountMatch.None, none.Account);
            Assert.Equal(none.Rows, same.Rows);
            Assert.Equal(none.Deletions, same.Deletions);
            Assert.Equal(none.Totals, same.Totals);
            Assert.Equal(
                [CollectionBackupTokens.Update, CollectionBackupTokens.Unchanged, CollectionBackupTokens.Create],
                same.Rows.Select(static row => row.Action));
            Assert.Equal([Guid.Parse(Id(1)), Guid.Parse(Id(2)), Guid.Parse(Id(5))], same.Rows.Select(static row => row.RestoredCopyId));
        }
    }

    [Fact]
    public void AnOtherMergeCreatesEveryValidRowWithNoRestoredIdAndKeepsTheRowWarnings()
    {
        var file = FileWithAccount(
            Quoted(OtherMarker),
            "1",
            // The owner holds this id with a print and another note at the same time: no
            // same_time_differs, no print_link_removed.
            Copy(("id", Quoted(Id(1))), ("game", "\"mtg\""), ("name", "\"Lightning Bolt\""), ("notes", "\"theirs\"")),
            Copy(("id", Quoted(Id(2))), ("game", "\"mtg\""), ("name", "\"Mystery\""), ("catalog_print_id", Quoted(Guid.NewGuid().ToString()))),
            Copy(("id", Quoted(Id(3))), ("game", "\"mtg\""), ("name", "\"Counterspell\""), ("catalog_print_id", Quoted(CounterspellPrint)),
                ("finish", "\"foil\""), ("updated_at", Quoted(Stamp(Now.AddDays(2))))),
            Copy(("id", Quoted(Id(4))), ("game", "\"chess\"")));
        CollectionBackupCopy[] stored = [Linked(1), Stored(3)];

        var plan = Plan(file, CollectionBackupMode.Merge, stored);

        Assert.True(plan.Complete);
        Assert.Equal(CollectionBackupAccountMatch.Other, plan.Account);
        Assert.Equal(
            [CollectionBackupTokens.Create, CollectionBackupTokens.Create, CollectionBackupTokens.Create, CollectionBackupTokens.Skipped],
            plan.Rows.Select(static row => row.Action));
        Assert.All(plan.Rows, static row => Assert.Null(row.RestoredCopyId));
        Assert.All(plan.Rows, static row => Assert.Null(row.Stored));
        Assert.Equal(
            [Codes.PrintNotInCatalog, Codes.IdentityFromCatalog, Codes.FinishNotOffered, Codes.FutureTimestamp, Codes.InvalidGame],
            plan.Issues.Select(static issue => issue.Code));
        Assert.Equal(new CollectionBackupTotals(4, 3, 0, 0, 0, 1, 0), plan.Totals);
        Assert.Empty(plan.Deletions);
    }

    [Fact]
    public void AnOtherReplaceDeletesEveryCopyOfTheOwner()
    {
        var file = FileWithAccount(Quoted(OtherMarker), "1", Copy(("id", Quoted(Id(1)))), Copy(("id", Quoted(Id(5))), ("name", "\"Other Card\"")));
        CollectionBackupCopy[] stored = [Stored(2), Stored(1)];

        var plan = Plan(file, CollectionBackupMode.Replace, stored);

        Assert.True(plan.Complete);
        Assert.Equal([CollectionBackupTokens.Create, CollectionBackupTokens.Create], plan.Rows.Select(static row => row.Action));
        Assert.All(plan.Rows, static row => Assert.Null(row.RestoredCopyId));
        Assert.Equal([Guid.Parse(Id(1)), Guid.Parse(Id(2))], plan.Deletions.Select(static copy => copy.Id));
        Assert.Equal(new CollectionBackupTotals(2, 2, 0, 0, 0, 0, 2), plan.Totals);
        Assert.Equal(
            [(CollectionBackupTokens.Create, "Other Card", 1), (CollectionBackupTokens.Create, "Test Card", 1), (CollectionBackupTokens.Delete, "Test Card", 2)],
            plan.Changes.Select(static group => (group.Action, group.Name, group.Copies)));
    }

    [Fact]
    public void AnOtherFileWithIdsEqualIgnoringCaseIsStillADuplicate()
    {
        var plan = Plan(
            FileWithAccount(Quoted(OtherMarker), "1", Copy(("id", Quoted(Id(10)))), Copy(("id", Quoted(Id(10).ToUpperInvariant())))),
            CollectionBackupMode.Merge,
            []);

        Assert.Equal(Codes.DuplicateCopyId, plan.FileIssue?.Code);
        Assert.Equal(CollectionBackupAccountMatch.Other, plan.Account);
    }

    [Fact]
    public void RowsWhoseIdsWereInEachOthersDerivedChainsPlanAsTwoRows()
    {
        // 50e1f4f7-… was the first derived id of the row id for the cases' owner.
        var plan = Plan(
            File(Copy(("id", "\"11111111-1111-4111-8111-111111111111\"")), Copy(("id", "\"50e1f4f7-8b08-5442-86a5-dcf9b8917fcc\""))),
            CollectionBackupMode.Merge,
            []);

        Assert.Null(plan.FileIssue);
        Assert.Equal([CollectionBackupTokens.Create, CollectionBackupTokens.Create], plan.Rows.Select(static row => row.Action));
    }

    // The no-account choice

    /// <summary>
    /// With <c>new</c>, a <c>none</c> file plans exactly as an <c>other</c> file: every valid row
    /// <c>create</c> with no restored copy id, and replace deletes every copy of the owner; its
    /// account match stays <c>none</c>. A <c>same</c> and an <c>other</c> file plan the same with
    /// <c>use</c> and <c>new</c>.
    /// </summary>
    [Fact]
    public void NewIdsPlanAFileWithNoAccountAsAnotherAccountsAndChangeNothingElse()
    {
        var newer = Quoted(Stamp(Time.AddHours(1)));
        string[] copies = [Copy(("id", Quoted(Id(1))), ("updated_at", newer)), Copy(("id", Quoted(Id(2)))), Copy(("id", Quoted(Id(5))))];
        CollectionBackupCopy[] stored = [Stored(1), Stored(2), Stored(3)];

        foreach (var mode in new[] { CollectionBackupMode.Merge, CollectionBackupMode.Replace })
        {
            var noneNew = Plan(File(copies), mode, stored, noAccountIds: CollectionBackupNoAccountIds.New);
            var otherUse = Plan(FileWithAccount(Quoted(OtherMarker), "1", copies), mode, stored);
            var otherNew = Plan(FileWithAccount(Quoted(OtherMarker), "1", copies), mode, stored, noAccountIds: CollectionBackupNoAccountIds.New);
            var sameUse = Plan(FileWithAccount(Quoted(OwnerMarker), "1", copies), mode, stored);
            var sameNew = Plan(FileWithAccount(Quoted(OwnerMarker), "1", copies), mode, stored, noAccountIds: CollectionBackupNoAccountIds.New);

            Assert.Equal(CollectionBackupAccountMatch.None, noneNew.Account);
            Assert.Equal(
                [CollectionBackupTokens.Create, CollectionBackupTokens.Create, CollectionBackupTokens.Create],
                noneNew.Rows.Select(static row => row.Action));
            Assert.All(noneNew.Rows, static row => Assert.Null(row.RestoredCopyId));
            Assert.True(noneNew.Complete);
            Assert.Equal(otherUse.Rows, noneNew.Rows);
            Assert.Equal(otherUse.Totals, noneNew.Totals);
            Assert.Equal(otherUse.Deletions, noneNew.Deletions);
            Assert.Equal(
                mode == CollectionBackupMode.Replace ? [Guid.Parse(Id(1)), Guid.Parse(Id(2)), Guid.Parse(Id(3))] : [],
                noneNew.Deletions.Select(static copy => copy.Id));
            Assert.Equal(otherUse.Rows, otherNew.Rows);
            Assert.Equal(otherUse.Deletions, otherNew.Deletions);
            Assert.Equal(sameUse.Rows, sameNew.Rows);
            Assert.Equal(sameUse.Deletions, sameNew.Deletions);
            Assert.Equal(CollectionBackupNoAccountIds.New, noneNew.NoAccountIds);
            Assert.Equal(CollectionBackupNoAccountIds.Use, otherUse.NoAccountIds);
        }
    }

    [Fact]
    public void AStoppedPlanCarriesTheAccountMatchItsHeaderAllows()
    {
        var newer = Plan(FileWithAccount(Quoted(OwnerMarker), "2", Copy()), CollectionBackupMode.Merge, []);
        var invalid = Plan(FileWithAccount("1", "1", Copy()), CollectionBackupMode.Merge, []);
        var unready = Plan(FileWithAccount(Quoted(OtherMarker), "1", Copy()), CollectionBackupMode.Merge, [], catalogReady: false);

        Assert.Null(newer.Account);
        Assert.Null(invalid.Account);
        Assert.Equal(CollectionBackupAccountMatch.Other, unready.Account);
    }

    // Warnings

    [Theory]
    [InlineData(0, false)]
    [InlineData(1, true)]
    public void FutureTimestampIsMoreThan24HoursAfterNow(int extraSeconds, bool warns)
    {
        var updated = Now.AddHours(24).AddSeconds(extraSeconds);

        var plan = Plan(File(Copy(("updated_at", Quoted(Stamp(updated))))), CollectionBackupMode.Merge, []);

        string[] expected = warns ? [Codes.FutureTimestamp] : [];
        Assert.Equal(expected, plan.Issues.Select(static issue => issue.Code));
    }

    [Fact]
    public void AnUpdateThatClearsAStoredPrintWarnsWithTheStoredPrint()
    {
        var linked = Linked(1);
        var newer = Quoted(Stamp(Time.AddHours(1)));

        var merge = Plan(File(Copy(("game", "\"mtg\""), ("name", "\"Lightning Bolt\""), ("updated_at", newer))), CollectionBackupMode.Merge, [linked]);
        var replace = Plan(File(Copy(("game", "\"mtg\""), ("name", "\"Lightning Bolt\""))), CollectionBackupMode.Replace, [linked]);

        foreach (var plan in new[] { merge, replace })
        {
            Assert.Equal(CollectionBackupTokens.Update, plan.Rows.Single().Action);
            var issue = Assert.Single(plan.Issues);
            Assert.Equal(Codes.PrintLinkRemoved, issue.Code);
            Assert.Equal(CollectionBackupTokens.Warning, issue.Severity);
            Assert.Equal(BoltPrint, issue.Details[CollectionBackupTokens.StoredPrintIdDetail]);
            Assert.Null(plan.Rows.Single().Written!.CatalogPrintId);
        }
    }

    [Fact]
    public void NoPrintLinkWarningOnACreateAKeptPrintAChangedPrintOrAKeptNewerCopy()
    {
        var newer = Quoted(Stamp(Time.AddHours(1)));
        var older = Quoted(Stamp(Time.AddHours(-1)));
        var bolt = Copy(("game", "\"mtg\""), ("name", "\"Lightning Bolt\""), ("set_code", "\"STA\""), ("collector_number", "\"105\""),
            ("catalog_print_id", Quoted(BoltPrint)), ("condition", "\"mint\""), ("updated_at", newer));
        var counterspell = Copy(("game", "\"mtg\""), ("name", "\"Counterspell\""), ("set_code", "\"MH2\""), ("collector_number", "\"267\""),
            ("catalog_print_id", Quoted(CounterspellPrint)), ("updated_at", newer));
        var unlinkedOlder = Copy(("game", "\"mtg\""), ("name", "\"Lightning Bolt\""), ("inserted_at", older), ("updated_at", older));

        var create = Plan(File(Copy(("game", "\"mtg\""))), CollectionBackupMode.Merge, []);
        var kept = Plan(File(bolt), CollectionBackupMode.Merge, [Linked(1)]);
        var changed = Plan(File(counterspell), CollectionBackupMode.Merge, [Linked(1)]);
        var keptNewer = Plan(File(unlinkedOlder), CollectionBackupMode.Merge, [Linked(1)]);

        Assert.Equal(CollectionBackupTokens.Create, create.Rows.Single().Action);
        Assert.Equal(CollectionBackupTokens.Update, kept.Rows.Single().Action);
        Assert.Equal(CollectionBackupTokens.Update, changed.Rows.Single().Action);
        Assert.Equal(CollectionBackupTokens.KeptNewer, keptNewer.Rows.Single().Action);
        Assert.All(new[] { create, kept, changed, keptNewer }, static plan => Assert.Empty(plan.Issues));
    }

    [Fact]
    public void AResolvedPrintWritesItsCanonicalIdentity()
    {
        var plan = Plan(File(Copy(("game", "\"mtg\""), ("name", "\"bolt\""), ("set_code", "\"sta\""), ("collector_number", "\"105\""),
            ("catalog_print_id", Quoted(BoltPrint.ToUpperInvariant())))), CollectionBackupMode.Merge, []);

        var written = plan.Rows.Single().Written!;
        Assert.Equal(("Lightning Bolt", "STA", "105", Guid.Parse(BoltPrint)), (written.Name, written.SetCode, written.CollectorNumber, written.CatalogPrintId));
        var issue = Assert.Single(plan.Issues);
        Assert.Equal(Codes.IdentityFromCatalog, issue.Code);
        Assert.Equal("name", issue.Details[FieldsDetail]);
    }

    [Fact]
    public void WarningsComeInTheirOrder()
    {
        var plan = Plan(File(Copy(("game", "\"mtg\""), ("name", "\"Counterspell\""), ("catalog_print_id", Quoted(CounterspellPrint)),
            ("finish", "\"foil\""), ("updated_at", Quoted(Stamp(Now.AddDays(2)))))), CollectionBackupMode.Merge, [Linked(1) with { CatalogPrintId = Guid.NewGuid() }]);

        Assert.Equal([Codes.IdentityFromCatalog, Codes.FinishNotOffered, Codes.FutureTimestamp], plan.Issues.Select(static issue => issue.Code));
        Assert.Equal("set_code,collector_number", plan.Issues[0].Details[FieldsDetail]);
    }

    [Fact]
    public void EveryIssueCarriesItsTableMessage()
    {
        var plan = Plan(CollectionBackupContractFixtures.Bytes("valid/row-errors.grimoirebackup"), CollectionBackupMode.Replace, []);
        var warnings = Plan(CollectionBackupContractFixtures.Bytes("valid/identity-from-catalog.grimoirebackup"), CollectionBackupMode.Merge, []);

        Assert.All(plan.Issues.Concat(warnings.Issues), static issue => Assert.Equal(MessageFor(issue.Code), issue.Message));
        Assert.All(plan.Issues, static issue => Assert.Equal(CollectionBackupTokens.Error, issue.Severity));
        Assert.All(warnings.Issues, static issue => Assert.Equal(CollectionBackupTokens.Warning, issue.Severity));
        Assert.All(plan.Issues.Skip(1), static issue => Assert.NotNull(issue.Index));
    }

    // Caps and order

    [Fact]
    public void IssuesAreListedUpTo1000WithEveryIssueCounted()
    {
        var copies = Enumerable.Range(1, 1_001).Select(static number => Copy(("id", Quoted(Id(number))), ("game", "\"chess\""))).ToList();
        copies.Add(Copy(("id", Quoted(Id(5_000))), ("game", "\"mtg\""), ("catalog_print_id", "\"00000000-0000-4000-8000-00000000dead\""),
            ("updated_at", Quoted(Stamp(Now.AddDays(3))))));

        var plan = Plan(File([.. copies]), CollectionBackupMode.Replace, []);

        Assert.Equal(1_004, plan.Issues.Count);
        Assert.Equal(MaxListedIssues, plan.ListedIssues.Count);
        Assert.True(plan.IssuesTruncated);
        Assert.Equal(plan.Issues.Take(MaxListedIssues), plan.ListedIssues);
        Assert.Equal(Codes.RowErrorsBlockReplace, plan.ListedIssues[0].Code);
        Assert.Equal(
            [
                new CollectionBackupIssueCount(CollectionBackupTokens.Error, Codes.InvalidGame, 1_001),
                new CollectionBackupIssueCount(CollectionBackupTokens.Error, Codes.RowErrorsBlockReplace, 1),
                new CollectionBackupIssueCount(CollectionBackupTokens.Warning, Codes.FutureTimestamp, 1),
                new CollectionBackupIssueCount(CollectionBackupTokens.Warning, Codes.PrintNotInCatalog, 1)
            ],
            plan.IssueCounts);
    }

    [Fact]
    public void IssuesUpTo1000AreNotTruncated()
    {
        var copies = Enumerable.Range(1, 1_000).Select(static number => Copy(("id", Quoted(Id(number))), ("game", "\"chess\""))).Append(Copy(("id", Quoted(Id(9_999)))));

        var plan = Plan(File([.. copies]), CollectionBackupMode.Merge, []);

        Assert.Equal(1_000, plan.ListedIssues.Count);
        Assert.False(plan.IssuesTruncated);
    }

    [Fact]
    public void ChangeGroupsAreOrderedByActionThenTheIdentityOrderKey()
    {
        var file = File(
            Copy(("id", Quoted(Id(1))), ("name", "\"beta\"")),
            Copy(("id", Quoted(Id(2))), ("name", "\"Alpha\""), ("set_code", "\"b\"")),
            Copy(("id", Quoted(Id(3))), ("name", "\"Alpha\"")),
            Copy(("id", Quoted(Id(4))), ("name", "\"Alpha\"")),
            Copy(("id", Quoted(Id(10))), ("name", "\"Zeta\""), ("notes", "\"changed\"")));
        CollectionBackupCopy[] stored = [Stored(10) with { Name = "Zeta" }, Stored(20) with { Name = "Delta" }, Stored(21) with { Name = "Delta" }];

        var plan = Plan(file, CollectionBackupMode.Replace, stored);

        Assert.Equal(
            [
                (CollectionBackupTokens.Create, "Alpha", (string?)null, 2),
                (CollectionBackupTokens.Create, "Alpha", "B", 1),
                (CollectionBackupTokens.Create, "beta", null, 1),
                (CollectionBackupTokens.Update, "Zeta", null, 1),
                (CollectionBackupTokens.Delete, "Delta", null, 2)
            ],
            plan.Changes.Select(static group => (group.Action, group.Name, group.SetCode, group.Copies)));
        Assert.Equal("changed", plan.Changes[3].Notes);
        Assert.False(plan.ChangesTruncated);
    }

    [Fact]
    public void ChangeGroupsAreListedUpTo2000()
    {
        var copies = Enumerable.Range(1, 1_500).Select(static number => Copy(("id", Quoted(Id(number))), ("name", Quoted($"Create {number:D5}")))).ToArray();
        var stored = Enumerable.Range(10_001, 600).Select(number => Stored(number) with { Name = $"Delete {number}" }).ToList();

        var plan = Plan(File(copies), CollectionBackupMode.Replace, stored);

        Assert.Equal(MaxListedChanges, plan.Changes.Count);
        Assert.True(plan.ChangesTruncated);
        Assert.Equal(1_500, plan.Changes.Count(static group => group.Action == CollectionBackupTokens.Create));
        Assert.Equal("Create 00001", plan.Changes[0].Name);
        Assert.Equal("Delete 10001", plan.Changes[1_500].Name);
        Assert.Equal(600, plan.Totals.CopiesToDelete);
        Assert.Equal(600, plan.Deletions.Count);
    }

    [Fact]
    public void TheIdentityOrderKeyIsCompareIdentity()
    {
        var file = File(
            Copy(("id", Quoted(Id(1))), ("name", "\"b\""), ("notes", "\"x\"")),
            Copy(("id", Quoted(Id(2))), ("name", "\"b\"")),
            Copy(("id", Quoted(Id(3))), ("name", "\"B\""), ("set_code", "\"a\""), ("finish", "\"foil\"")),
            Copy(("id", Quoted(Id(4))), ("name", "\"a\""), ("condition", "\"mint\"")));

        var plan = Plan(file, CollectionBackupMode.Merge, []);

        var keys = plan.Changes.Select(static group => new CollectionOrderKey(null, group.Name, group.SetCode, group.CollectorNumber, group.Finish, group.Condition, group.Notes)).ToList();
        Assert.Equal(keys.Order(Comparer<CollectionOrderKey>.Create(CollectionOrderingProductRule.CompareIdentity)), keys);
        Assert.Equal(["a", "b", "b", "B"], plan.Changes.Select(static group => group.Name));
    }

    // The apply as the design defines it, in memory: deletions, then updates, then each create
    // under its restored copy id when no copy of any owner holds it, else under a fresh id.
    private static List<CollectionBackupCopy> Apply(
        CollectionBackupPlan plan,
        IReadOnlyList<CollectionBackupCopy> before,
        IReadOnlyList<CollectionBackupCopy> others)
    {
        var deleted = plan.Deletions.Select(static copy => copy.Id).ToHashSet();
        Assert.DoesNotContain(plan.Rows, row => row.RestoredCopyId is { } restored && deleted.Contains(restored));
        var after = before.Where(copy => !deleted.Contains(copy.Id)).ToDictionary(static copy => copy.Id);
        var held = after.Keys.Concat(others.Select(static copy => copy.Id)).ToHashSet();
        foreach (var row in plan.Rows)
        {
            if (row.Action == CollectionBackupTokens.Update)
            {
                Assert.True(after.ContainsKey(row.RestoredCopyId!.Value));
                after[row.RestoredCopyId!.Value] = row.Written!;
            }
            else if (row.Action == CollectionBackupTokens.Create)
            {
                var id = row.RestoredCopyId is { } restored && held.Add(restored) ? restored : Guid.NewGuid();
                after[id] = row.Written! with { Id = id };
            }
        }

        return [.. after.Values];
    }

    private static CollectionBackupPlan Plan(
        byte[] file,
        CollectionBackupMode mode,
        IReadOnlyList<CollectionBackupCopy> stored,
        bool catalogReady = true,
        CollectionBackupNoAccountIds noAccountIds = CollectionBackupNoAccountIds.Use) =>
        CollectionBackupPlanner.Plan(CollectionBackupReader.Read(file), mode, noAccountIds, catalogReady, CollectionBackupStates.Prints(), stored, Owner, Now);

    private static CollectionBackupCopy Stored(int number) => Stored(Guid.Parse(Id(number)));

    private static CollectionBackupCopy Stored(Guid id) =>
        new(id, "other", "Test Card", null, null, null, "nonfoil", "near_mint", null, Time, Time);

    private static CollectionBackupCopy Linked(int number) =>
        Stored(number) with { Game = "mtg", Name = "Lightning Bolt", SetCode = "STA", CollectorNumber = "105", CatalogPrintId = Guid.Parse(BoltPrint) };

    private static string Stamp(DateTime instant) => FormatTimestamp(instant);

    private static List<KeyValuePair<string, string>> SortedDetails(IReadOnlyDictionary<string, string> details) =>
        [.. details.OrderBy(static pair => pair.Key, StringComparer.Ordinal)];
}
