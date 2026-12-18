using System.Security.Cryptography;
using System.Text;
using Grimoire.Server.Features.Collection.Internal.Backup;
using static Grimoire.Server.IntegrationTests.Collection.Backup.CollectionBackupTestFiles;

namespace Grimoire.Server.IntegrationTests.Collection.Backup;

/// <summary>
/// <c>CollectionBackupFingerprint</c>: the source hash over raw bytes, the collection digest
/// over every member of every owner copy in id order, and the preview fingerprint over the
/// mode, both hashes, completeness, every row, and every issue, exactly as the design writes
/// them.
/// </summary>
public sealed class CollectionBackupFingerprintTests
{
    private static readonly Guid Owner = Guid.Parse("00000000-0000-4000-8000-0000000000a1");

    private static readonly DateTime Time = CollectionBackupStates.Instant(Timestamp);

    private static readonly CollectionBackupCopy StoredCopy = new(
        Guid.Parse("0c0c0001-0000-4000-8000-0000000000ff"), "mtg", "Bolt é", "STA", "105",
        Guid.Parse("b14fae63-2e82-49c1-8e62-d84a65f27479"), "foil", "mint", "a\nnote", Time, Time.AddSeconds(1));

    // Source hash

    [Fact]
    public void TheSourceHashIsTheSha256OfTheRawBytes()
    {
        var bytes = File(Copy());
        byte[] withMark = [0xEF, 0xBB, 0xBF, .. bytes];

        Assert.Equal(Convert.ToHexStringLower(SHA256.HashData(bytes)), CollectionBackupFingerprint.SourceHash(bytes));
        Assert.NotEqual(CollectionBackupFingerprint.SourceHash(bytes), CollectionBackupFingerprint.SourceHash(withMark));
        Assert.NotEqual(CollectionBackupFingerprint.SourceHash(bytes), CollectionBackupFingerprint.SourceHash([.. bytes, (byte)' ']));
    }

    // Collection digest

    [Fact]
    public void TheDigestIsTheDesignsCanonicalArray()
    {
        var other = StoredCopy with { Id = Guid.Parse("0a000000-0000-4000-8000-000000000000"), SetCode = null, CollectorNumber = null, CatalogPrintId = null, Notes = null, Game = "other" };
        var text =
            """["grimoire-collection-digest-v1",[""" +
            """["0a000000-0000-4000-8000-000000000000","other","Bolt é",null,null,null,"foil","mint",null,"2026-06-01T10:00:00Z","2026-06-01T10:00:01Z"],""" +
            """["0c0c0001-0000-4000-8000-0000000000ff","mtg","Bolt é","STA","105","b14fae63-2e82-49c1-8e62-d84a65f27479","foil","mint","a\nnote","2026-06-01T10:00:00Z","2026-06-01T10:00:01Z"]""" +
            "]]";

        Assert.Equal(Sha256(text), CollectionBackupFingerprint.CollectionDigest([StoredCopy, other]));
    }

    [Fact]
    public void TheDigestOfNoCopiesIsTheEmptyArray() =>
        Assert.Equal(Sha256("""["grimoire-collection-digest-v1",[]]"""), CollectionBackupFingerprint.CollectionDigest([]));

    [Fact]
    public void TheDigestIgnoresTheOrderCopiesAreReadIn()
    {
        var other = StoredCopy with { Id = Guid.Parse("0c0c0001-0000-4000-8000-0000000000fe") };
        var third = StoredCopy with { Id = Guid.Parse("f0000000-0000-4000-8000-000000000000") };

        Assert.Equal(
            CollectionBackupFingerprint.CollectionDigest([StoredCopy, other, third]),
            CollectionBackupFingerprint.CollectionDigest([third, StoredCopy, other]));
    }

    public static TheoryData<string> DigestColumns =>
        ["id", "game", "name", "set_code", "collector_number", "catalog_print_id", "finish", "condition", "notes", "inserted_at", "updated_at"];

    [Theory]
    [MemberData(nameof(DigestColumns))]
    public void TheDigestChangesWithEachColumn(string column)
    {
        var changed = column switch
        {
            "id" => StoredCopy with { Id = Guid.NewGuid() },
            "game" => StoredCopy with { Game = "other" },
            "name" => StoredCopy with { Name = "Bolt e" },
            "set_code" => StoredCopy with { SetCode = null },
            "collector_number" => StoredCopy with { CollectorNumber = "106" },
            "catalog_print_id" => StoredCopy with { CatalogPrintId = null },
            "finish" => StoredCopy with { Finish = "etched" },
            "condition" => StoredCopy with { Condition = "damaged" },
            "notes" => StoredCopy with { Notes = "a note" },
            "inserted_at" => StoredCopy with { InsertedAt = Time.AddSeconds(-1) },
            "updated_at" => StoredCopy with { UpdatedAt = Time },
            _ => throw new ArgumentOutOfRangeException(nameof(column))
        };

        Assert.NotEqual(CollectionBackupFingerprint.CollectionDigest([StoredCopy]), CollectionBackupFingerprint.CollectionDigest([changed]));
    }

    // Fingerprint

    [Fact]
    public void TheFingerprintIsTheDesignsCanonicalArray()
    {
        var plan = Plan(File(Copy(("id", Quoted(Id(2))), ("game", "\"chess\"")), Copy(("id", Quoted(Id(1))), ("name", "\" Bolt é \"")), "42"), CollectionBackupMode.Merge);
        var text =
            """["grimoire-collection-backup-preview-v1","merge","none","use","s","d",true,[""" +
            """[0,"0c0c0001-0000-4000-8000-000000000002","skipped",null,null,null,null,null,null,null],""" +
            """[1,"0c0c0001-0000-4000-8000-000000000001","create","0c0c0001-0000-4000-8000-000000000001",null,"Bolt é",null,null,"nonfoil","near_mint"],""" +
            """[2,null,"skipped",null,null,null,null,null,null,null]""" +
            """],[["error","invalid_game",0],["error","invalid_copy",2]]]""";

        Assert.Equal(Sha256(text), CollectionBackupFingerprint.Compute("s", "d", plan));
    }

    [Fact]
    public void TheFingerprintWritesAFileIssueWithNoIndexAndAResolvedPrint()
    {
        var plan = Plan(File(Copy(("game", "\"mtg\""), ("name", "\"Lightning Bolt\""), ("set_code", "\"STA\""), ("collector_number", "\"105\""),
            ("catalog_print_id", "\"b14fae63-2e82-49c1-8e62-d84a65f27479\""), ("finish", "\"foil\"")), Copy(("id", Quoted(Id(2))), ("finish", "\"shiny\""))), CollectionBackupMode.Replace);
        var text =
            """["grimoire-collection-backup-preview-v1","replace","none","use","s","d",false,[""" +
            """[0,"0c0c0001-0000-4000-8000-000000000001","create","0c0c0001-0000-4000-8000-000000000001","b14fae63-2e82-49c1-8e62-d84a65f27479","Lightning Bolt","STA","105","foil","near_mint"],""" +
            """[1,"0c0c0001-0000-4000-8000-000000000002","skipped",null,null,null,null,null,null,null]""" +
            """],[["error","row_errors_block_replace",null],["error","invalid_finish",1]]]""";

        Assert.Equal(Sha256(text), CollectionBackupFingerprint.Compute("s", "d", plan));
    }

    public static TheoryData<string> FingerprintInputs =>
    [
        "mode", "account", "noAccountIds", "sourceHash", "collectionDigest", "complete",
        "row.index", "row.copyId", "row.action", "row.restoredCopyId", "row.restoredCopyIdNull", "row.printId", "row.name", "row.setCode",
        "row.collectorNumber", "row.finish", "row.condition", "row.removed",
        "issue.severity", "issue.code", "issue.index", "issue.added", "issue.removed"
    ];

    [Theory]
    [MemberData(nameof(FingerprintInputs))]
    public void TheFingerprintChangesWithEachInput(string input)
    {
        var plan = BasePlan();
        var row = plan.Rows[1];
        var written = row.Written!;
        var issue = plan.Issues[0];
        var (sourceHash, digest) = ("s", "d");

        switch (input)
        {
            case "mode": plan = plan with { Mode = CollectionBackupMode.Replace }; break;
            case "account": plan = plan with { Account = CollectionBackupAccountMatch.Other }; break;
            case "noAccountIds": plan = plan with { NoAccountIds = CollectionBackupNoAccountIds.New }; break;
            case "sourceHash": sourceHash = "t"; break;
            case "collectionDigest": digest = "e"; break;
            case "complete": plan = plan with { Complete = false }; break;
            case "row.index": plan = WithRow(plan, row with { Index = 7 }); break;
            case "row.copyId": plan = WithRow(plan, row with { CopyId = Guid.NewGuid() }); break;
            case "row.action": plan = WithRow(plan, row with { Action = CollectionBackupTokens.Update }); break;
            case "row.restoredCopyId": plan = WithRow(plan, row with { RestoredCopyId = Guid.NewGuid() }); break;
            case "row.restoredCopyIdNull": plan = WithRow(plan, row with { RestoredCopyId = null }); break;
            case "row.printId": plan = WithRow(plan, row with { Written = written with { CatalogPrintId = Guid.NewGuid() } }); break;
            case "row.name": plan = WithRow(plan, row with { Written = written with { Name = "Other" } }); break;
            case "row.setCode": plan = WithRow(plan, row with { Written = written with { SetCode = "X" } }); break;
            case "row.collectorNumber": plan = WithRow(plan, row with { Written = written with { CollectorNumber = "9" } }); break;
            case "row.finish": plan = WithRow(plan, row with { Written = written with { Finish = "etched" } }); break;
            case "row.condition": plan = WithRow(plan, row with { Written = written with { Condition = "damaged" } }); break;
            case "row.removed": plan = plan with { Rows = [plan.Rows[0]] }; break;
            case "issue.severity": plan = WithIssue(plan, issue with { Severity = CollectionBackupTokens.Warning }); break;
            case "issue.code": plan = WithIssue(plan, issue with { Code = "invalid_condition" }); break;
            case "issue.index": plan = WithIssue(plan, issue with { Index = 5 }); break;
            case "issue.added": plan = plan with { Issues = [.. plan.Issues, issue] }; break;
            case "issue.removed": plan = plan with { Issues = [] }; break;
            default: throw new ArgumentOutOfRangeException(nameof(input));
        }

        Assert.NotEqual(CollectionBackupFingerprint.Compute("s", "d", BasePlan()), CollectionBackupFingerprint.Compute(sourceHash, digest, plan));
    }

    [Fact]
    public void TheFingerprintChangesWhenOnlyTheAccountMatchChanges()
    {
        var (owner, other) = CollectionBackupContractFixtures.AccountMarkers;
        var same = Plan(FileWithAccount(Quoted(owner)), CollectionBackupMode.Merge);
        var another = Plan(FileWithAccount(Quoted(other)), CollectionBackupMode.Merge);

        Assert.Equal(CollectionBackupAccountMatch.Same, same.Account);
        Assert.Equal(CollectionBackupAccountMatch.Other, another.Account);
        Assert.Empty(same.Rows);
        Assert.Empty(another.Rows);
        Assert.Equal(same.Complete, another.Complete);
        Assert.Equal(same.Issues, another.Issues);
        Assert.NotEqual(CollectionBackupFingerprint.Compute("s", "d", same), CollectionBackupFingerprint.Compute("s", "d", another));
    }

    /// <summary>
    /// A <c>same</c> file plans the same rows with either <c>noAccountIds</c>, yet the
    /// fingerprint differs, so changing the choice between preview and apply answers stale.
    /// </summary>
    [Fact]
    public void TheFingerprintChangesWhenOnlyTheNoAccountIdsChoiceChanges()
    {
        var file = FileWithAccount(Quoted(CollectionBackupContractFixtures.AccountMarkers.Owner), "1", Copy());
        var use = Plan(file, CollectionBackupMode.Merge);
        var asNew = Plan(file, CollectionBackupMode.Merge, CollectionBackupNoAccountIds.New);

        Assert.Equal(use.Rows, asNew.Rows);
        Assert.Equal(use.Issues, asNew.Issues);
        Assert.Equal(use.Account, asNew.Account);
        Assert.NotEqual(CollectionBackupFingerprint.Compute("s", "d", use), CollectionBackupFingerprint.Compute("s", "d", asNew));
    }

    [Fact]
    public void ANewChoiceIsWrittenAfterTheAccountMatch()
    {
        var plan = Plan(FileWithAccount("1"), CollectionBackupMode.Merge, CollectionBackupNoAccountIds.New);
        var text =
            """["grimoire-collection-backup-preview-v1","merge",null,"new","s","d",false,[],[["error","invalid_document",null]]]""";

        Assert.Equal(Sha256(text), CollectionBackupFingerprint.Compute("s", "d", plan));
    }

    [Fact]
    public void AnUnknownAccountMatchIsWrittenAsNull()
    {
        var plan = Plan(FileWithAccount("1"), CollectionBackupMode.Merge);
        var text =
            """["grimoire-collection-backup-preview-v1","merge",null,"use","s","d",false,[],[["error","invalid_document",null]]]""";

        Assert.Null(plan.Account);
        Assert.Equal(Sha256(text), CollectionBackupFingerprint.Compute("s", "d", plan));
    }

    [Fact]
    public void TheFingerprintIgnoresMessagesDetailsAndWhatIsOnlyListed()
    {
        var plan = BasePlan();
        var issue = plan.Issues[0];
        var changed = plan with
        {
            Issues = [issue with { Message = "Another message.", Details = CollectionBackupIssue.Detail("x", "y"), CopyId = Guid.NewGuid() }],
            ListedIssues = [],
            IssuesTruncated = true,
            Changes = [],
            ChangesTruncated = true
        };

        Assert.Equal(CollectionBackupFingerprint.Compute("s", "d", plan), CollectionBackupFingerprint.Compute("s", "d", changed));
    }

    [Fact]
    public void TheFingerprintIgnoresTheOrderStoredCopiesAreReadIn()
    {
        var file = File(Copy(("id", Quoted(Id(1))), ("notes", "\"new\""), ("updated_at", "\"2026-06-02T10:00:00Z\"")), Copy(("id", Quoted(Id(2)))));
        CollectionBackupCopy[] stored = [StoredCopy, StoredCopy with { Id = Guid.Parse(Id(1)), Game = "other", CatalogPrintId = null }];

        var forward = Fingerprint(file, stored);
        var reversed = Fingerprint(file, [.. stored.Reverse()]);

        Assert.Equal(forward, reversed);
    }

    private static string Fingerprint(byte[] file, IReadOnlyList<CollectionBackupCopy> stored)
    {
        var plan = CollectionBackupPlanner.Plan(CollectionBackupReader.Read(file), CollectionBackupMode.Replace, CollectionBackupNoAccountIds.Use, true,
            CollectionBackupStates.Prints(), stored, Owner, Time);
        return CollectionBackupFingerprint.Compute(
            CollectionBackupFingerprint.SourceHash(file), CollectionBackupFingerprint.CollectionDigest(stored), plan);
    }

    private static CollectionBackupPlan BasePlan() =>
        Plan(File(Copy(("id", Quoted(Id(2))), ("game", "\"chess\"")), Copy(("id", Quoted(Id(1))), ("set_code", "\"sta\""), ("collector_number", "\"1\""))), CollectionBackupMode.Merge);

    private static CollectionBackupPlan WithRow(CollectionBackupPlan plan, CollectionBackupPlannedRow row) =>
        plan with { Rows = [plan.Rows[0], row] };

    private static CollectionBackupPlan WithIssue(CollectionBackupPlan plan, CollectionBackupIssue issue) =>
        plan with { Issues = [issue, .. plan.Issues.Skip(1)] };

    private static CollectionBackupPlan Plan(
        byte[] file,
        CollectionBackupMode mode,
        CollectionBackupNoAccountIds noAccountIds = CollectionBackupNoAccountIds.Use) =>
        CollectionBackupPlanner.Plan(CollectionBackupReader.Read(file), mode, noAccountIds, true, CollectionBackupStates.Prints(), [], Owner, Time);

    private static string Sha256(string text) => Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(text)));
}
