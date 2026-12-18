using System.Text;
using Grimoire.Server.Features.Collection.Internal.Backup;
using static Grimoire.Server.Features.Collection.Internal.Backup.CollectionBackupFormat;
using static Grimoire.Server.IntegrationTests.Collection.Backup.CollectionBackupTestFiles;

namespace Grimoire.Server.IntegrationTests.Collection.Backup;

/// <summary>
/// <c>CollectionBackupReader</c>: file-level checks 1 to 9 (the case-insensitive half of 9),
/// row errors in order, and normalization, through the shared fixtures and small files.
/// </summary>
public sealed class CollectionBackupReaderTests
{
    // File-level checks

    [Theory]
    [InlineData("invalid/invalid-utf8.grimoirebackup", Codes.InvalidEncoding)]
    [InlineData(CollectionBackupContractFixtures.BomThenInvalidUtf8File, Codes.InvalidEncoding)]
    [InlineData(CollectionBackupContractFixtures.SurrogateMemberNameFile, Codes.MalformedJson)]
    [InlineData("invalid/malformed-empty.grimoirebackup", Codes.MalformedJson)]
    [InlineData("invalid/malformed-truncated.grimoirebackup", Codes.MalformedJson)]
    [InlineData("invalid/malformed-trailing-content.grimoirebackup", Codes.MalformedJson)]
    [InlineData("invalid/malformed-duplicate-member.grimoirebackup", Codes.MalformedJson)]
    [InlineData("invalid/malformed-duplicate-top-level-member.grimoirebackup", Codes.MalformedJson)]
    [InlineData("invalid/malformed-escaped-duplicate-member.grimoirebackup", Codes.MalformedJson)]
    [InlineData("invalid/malformed-depth-65.grimoirebackup", Codes.MalformedJson)]
    [InlineData("invalid/unsupported-format-array.grimoirebackup", Codes.UnsupportedFormat)]
    [InlineData("invalid/unsupported-format-absent.grimoirebackup", Codes.UnsupportedFormat)]
    [InlineData("invalid/unsupported-format-case.grimoirebackup", Codes.UnsupportedFormat)]
    [InlineData("invalid/unsupported-format-other.grimoirebackup", Codes.UnsupportedFormat)]
    [InlineData("invalid/version-2.grimoirebackup", Codes.NewerVersion)]
    [InlineData("invalid/version-huge.grimoirebackup", Codes.NewerVersion)]
    [InlineData("invalid/version-2-point-0.grimoirebackup", Codes.UnsupportedVersion)]
    [InlineData("invalid/version-1e1.grimoirebackup", Codes.UnsupportedVersion)]
    [InlineData("invalid/version-1-point-0.grimoirebackup", Codes.UnsupportedVersion)]
    [InlineData("invalid/version-string.grimoirebackup", Codes.UnsupportedVersion)]
    [InlineData("invalid/version-zero.grimoirebackup", Codes.UnsupportedVersion)]
    [InlineData("invalid/version-negative.grimoirebackup", Codes.UnsupportedVersion)]
    [InlineData("invalid/version-absent.grimoirebackup", Codes.UnsupportedVersion)]
    [InlineData("invalid/exported-at-absent.grimoirebackup", Codes.InvalidDocument)]
    [InlineData("invalid/exported-at-invalid.grimoirebackup", Codes.InvalidDocument)]
    [InlineData("invalid/exported-at-impossible-date.grimoirebackup", Codes.InvalidDocument)]
    [InlineData("invalid/source-empty.grimoirebackup", Codes.InvalidDocument)]
    [InlineData("invalid/source-too-long.grimoirebackup", Codes.InvalidDocument)]
    [InlineData("invalid/source-uppercase.grimoirebackup", Codes.InvalidDocument)]
    [InlineData("invalid/copies-absent.grimoirebackup", Codes.InvalidDocument)]
    [InlineData("invalid/copies-not-array.grimoirebackup", Codes.InvalidDocument)]
    [InlineData("invalid/duplicate-copy-id.grimoirebackup", Codes.DuplicateCopyId)]
    [InlineData(CollectionBackupContractFixtures.DuplicateCopyIdTwoPairsFile, Codes.DuplicateCopyId)]
    public void AnInvalidFixtureGivesItsFileLevelCodeAndNoRow(string file, string code) =>
        AssertFileIssue(CollectionBackupReader.Read(CollectionBackupContractFixtures.Bytes(file)), code);

    [Theory]
    [InlineData(CollectionBackupContractFixtures.FileTooLargeRule, Codes.FileTooLarge)]
    [InlineData(CollectionBackupContractFixtures.TooManyCopiesRule, Codes.TooManyCopies)]
    public void AGeneratedFileGivesItsFileLevelCode(string rule, string code) =>
        AssertFileIssue(CollectionBackupReader.Read(CollectionBackupContractFixtures.Generate(rule)), code);

    [Fact]
    public void SizeIsCheckedBeforeEncoding()
    {
        var bytes = new byte[MaxFileBytes + 1];
        bytes[0] = 0xC3;
        bytes[1] = 0x28;

        AssertFileIssue(CollectionBackupReader.Read(bytes), Codes.FileTooLarge);
    }

    [Fact]
    public void AFileOfExactlyTheLimitIsNotTooLarge()
    {
        var minimal = CollectionBackupContractFixtures.Bytes(CollectionBackupContractFixtures.MinimalFile);
        var bytes = new byte[MaxFileBytes];
        minimal.CopyTo(bytes, 0);
        bytes.AsSpan(minimal.Length).Fill((byte)' ');

        Assert.Null(CollectionBackupReader.Read(bytes).FileIssue);
    }

    [Fact]
    public void EncodingIsCheckedBeforeJson() =>
        AssertFileIssue(CollectionBackupReader.Read([(byte)'{', (byte)'"', 0xC3, 0x28]), Codes.InvalidEncoding);

    [Fact]
    public void AnEncodedSurrogateIsNotUtf8()
    {
        // U+D800 encoded as three bytes is not valid UTF-8.
        var text = Encoding.UTF8.GetBytes(Header + "\n" + Copy(("notes", "\"x")));
        byte[] bytes = [.. text, 0xED, 0xA0, 0x80, (byte)'"', (byte)'}', (byte)']', (byte)'}'];

        AssertFileIssue(CollectionBackupReader.Read(bytes), Codes.InvalidEncoding);
    }

    [Fact]
    public void ALeadingByteOrderMarkIsIgnored()
    {
        var document = CollectionBackupReader.Read(CollectionBackupContractFixtures.Bytes("valid/bom.grimoirebackup"));

        Assert.Null(document.FileIssue);
        Assert.Single(document.Rows);
    }

    [Fact]
    public void AByteOrderMarkIsCheckedForEncodingFirst()
    {
        byte[] bytes = [0xEF, 0xBB, 0xBF, (byte)'{', 0xC3, 0x28];

        AssertFileIssue(CollectionBackupReader.Read(bytes), Codes.InvalidEncoding);
    }

    [Fact]
    public void ASecondByteOrderMarkIsNotIgnored()
    {
        byte[] bytes = [0xEF, 0xBB, 0xBF, .. Encoding.UTF8.GetBytes("\uFEFF"), .. File(Copy())];

        AssertFileIssue(CollectionBackupReader.Read(bytes), Codes.MalformedJson);
    }

    [Theory]
    [InlineData("""{"format":"grimoire-collection-backup","version":1,"exported_at":"2026-12-01T09:30:00Z","source":"web","copies":[]} // note""")]
    [InlineData("""{"format":"grimoire-collection-backup","version":1,"exported_at":"2026-12-01T09:30:00Z","source":"web","copies":[],}""")]
    [InlineData("""{"format":"grimoire-collection-backup","version":1,"exported_at":"2026-12-01T09:30:00Z","source":"web","copies":[]}{}""")]
    [InlineData("""{"format":"grimoire-collection-backup","version":1,"exported_at":"2026-12-01T09:30:00Z","source":"web","copies":[],"n\ud800ame":1}""")]
    [InlineData("""{"format":"grimoire-collection-backup","version":1,"exported_at":"2026-12-01T09:30:00Z","source":"web","copies":[{"\udc00":1}]}""")]
    [InlineData("""{"format":"grimoire-collection-backup","version":1,"exported_at":"2026-12-01T09:30:00Z","source":"web","copies":[],"extra":{"deep":{"\ud800x":1}}}""")]
    public void CommentsTrailingCommasTrailingValuesAndUnpairedSurrogateNamesAreMalformed(string text) =>
        AssertFileIssue(Read(text), Codes.MalformedJson);

    [Fact]
    public void MalformedIsCheckedBeforeFormat() =>
        AssertFileIssue(Read("""[{"format":"other"},"""), Codes.MalformedJson);

    [Fact]
    public void FormatIsCheckedBeforeVersion() =>
        AssertFileIssue(Read("""{"format":"other","version":2}"""), Codes.UnsupportedFormat);

    [Theory]
    [InlineData("""{"format":"grimoire-collection-backup","version":2}""", Codes.NewerVersion)]
    [InlineData("""{"format":"grimoire-collection-backup","version":"1"}""", Codes.UnsupportedVersion)]
    [InlineData("""{"format":"grimoire-collection-backup","version":1.0}""", Codes.UnsupportedVersion)]
    [InlineData("""{"format":"grimoire-collection-backup","version":-0}""", Codes.UnsupportedVersion)]
    [InlineData("""{"format":"grimoire-collection-backup","version":1E0}""", Codes.UnsupportedVersion)]
    [InlineData("""{"format":"grimoire-collection-backup","version":-1}""", Codes.UnsupportedVersion)]
    [InlineData("""{"format":"grimoire-collection-backup","version":null}""", Codes.UnsupportedVersion)]
    [InlineData("""{"format":"grimoire-collection-backup","version":true}""", Codes.UnsupportedVersion)]
    [InlineData("""{"format":"grimoire-collection-backup","version":10}""", Codes.NewerVersion)]
    public void VersionIsCheckedBeforeTheHeaderAndComparedAsText(string text, string code) =>
        AssertFileIssue(Read(text), code);

    [Fact]
    public void AnEscapedFormatIsTheSameFormat()
    {
        var document = Read("""{"format":"grimoire\u002dcollection-backup","version":1,"exported_at":"2026-12-01T09:30:00Z","source":"web","copies":[]}""");

        Assert.Null(document.FileIssue);
    }

    [Fact]
    public void TheHeaderIsCheckedBeforeTheCopyCount()
    {
        var text = Encoding.UTF8.GetString(CollectionBackupContractFixtures.Generate(CollectionBackupContractFixtures.TooManyCopiesRule))
            .Replace("\"source\":\"ios\"", "\"source\":\"IOS\"", StringComparison.Ordinal);

        AssertFileIssue(Read(text), Codes.InvalidDocument);
    }

    [Fact]
    public void TheCopyCountIsCheckedBeforeDuplicateIds()
    {
        var text = Encoding.UTF8.GetString(CollectionBackupContractFixtures.Generate(CollectionBackupContractFixtures.TooManyCopiesRule))
            .Replace("00000000-0000-4000-8000-000000000002", "00000000-0000-4000-8000-000000000001", StringComparison.Ordinal);

        var document = Read(text);

        AssertFileIssue(document, Codes.TooManyCopies);
        Assert.Equal(CollectionBackupContractFixtures.TooManyCopiesCount, document.CopiesRead);
    }

    [Fact]
    public void ExactlyTheMostCopiesIsNotTooMany()
    {
        var copies = Enumerable.Range(1, MaxCopies).Select(static number => Copy(("id", Quoted(Id(number))))).ToArray();

        var document = CollectionBackupReader.Read(File(copies));

        Assert.Null(document.FileIssue);
        Assert.Equal(MaxCopies, document.Rows.Count);
    }

    [Fact]
    public void TheHeaderIsNullWhenTheReadStoppedAtFormatOrBefore()
    {
        Assert.Null(CollectionBackupReader.Read(CollectionBackupContractFixtures.Bytes("invalid/unsupported-format-other.grimoirebackup")).Header);
        Assert.Null(CollectionBackupReader.Read(CollectionBackupContractFixtures.Bytes("invalid/malformed-truncated.grimoirebackup")).Header);
        Assert.Equal(0, CollectionBackupReader.Read(CollectionBackupContractFixtures.Bytes("invalid/unsupported-format-other.grimoirebackup")).CopiesRead);
    }

    [Fact]
    public void TheHeaderIsReadAfterAVersionOrHeaderIssue()
    {
        var newer = CollectionBackupReader.Read(CollectionBackupContractFixtures.Bytes("invalid/version-2.grimoirebackup"));
        var huge = CollectionBackupReader.Read(CollectionBackupContractFixtures.Bytes("invalid/version-huge.grimoirebackup"));
        var invalid = CollectionBackupReader.Read(CollectionBackupContractFixtures.Bytes("invalid/exported-at-invalid.grimoirebackup"));

        Assert.Equal("2", newer.Header!.Version);
        Assert.Equal(1, newer.CopiesRead);
        Assert.Equal("99999999999999999999", huge.Header!.Version);
        Assert.Equal(1, invalid.CopiesRead);
        Assert.Equal("ios", invalid.Header!.Source);
    }

    [Fact]
    public void AMinimalFileReadsItsHeaderAndCopy()
    {
        var document = CollectionBackupReader.Read(CollectionBackupContractFixtures.Bytes(CollectionBackupContractFixtures.MinimalFile));

        Assert.Null(document.FileIssue);
        Assert.Equal(new CollectionBackupHeader("1", "2026-12-01T09:30:00Z", document.Header!.Source, 1), document.Header);
        var row = Assert.Single(document.Rows);
        Assert.Equal(0, row.Index);
        Assert.Null(row.Error);
        Assert.Equal(CollectionBackupStates.Copies("states/minimal.grimoirebackup").Single(), row.Copy);
        Assert.Equal(row.Copy!.Id, row.CopyId);
    }

    [Fact]
    public void TwoDuplicatePairsNameTheFirstRowInFileOrderThatHasADuplicate()
    {
        // Rows A, B, b, a: B's pair closes first, but A is the first row with any duplicate.
        var document = CollectionBackupReader.Read(CollectionBackupContractFixtures.Bytes(CollectionBackupContractFixtures.DuplicateCopyIdTwoPairsFile));

        AssertFileIssue(document, Codes.DuplicateCopyId);
        Assert.Equal("0d0d00ff-0000-4000-8000-0000000000ff", document.FileIssue!.Details[CollectionBackupTokens.CopyIdDetail]);
    }

    [Fact]
    public void IdsEqualIgnoringCaseAreDuplicatesNamingTheFirstSuchRowsId()
    {
        var document = CollectionBackupReader.Read(File(
            Copy(("id", Quoted(Id(1)))),
            Copy(("id", Quoted(Id(2).ToUpperInvariant())), ("game", "\"MTG\"")),
            Copy(("id", Quoted(Id(3)))),
            Copy(("id", Quoted(Id(2))))));

        AssertFileIssue(document, Codes.DuplicateCopyId);
        Assert.Equal(Id(2), document.FileIssue!.Details[CollectionBackupTokens.CopyIdDetail]);
    }

    // The account marker

    private const string OwnerMarker = "34c20e5a-40f3-57e0-a0e4-35661196b308";

    [Fact]
    public void AnAbsentOrNullAccountNamesNoAccount()
    {
        var absent = CollectionBackupReader.Read(File(Copy()));
        var none = CollectionBackupReader.Read(FileWithAccount("null", "1", Copy()));

        Assert.Null(absent.FileIssue);
        Assert.Null(absent.Header!.Account);
        Assert.False(absent.Header.AccountInvalid);
        Assert.Null(none.FileIssue);
        Assert.Null(none.Header!.Account);
        Assert.False(none.Header.AccountInvalid);
    }

    [Theory]
    [InlineData(OwnerMarker)]
    [InlineData("34C20E5A-40F3-57E0-A0E4-35661196B308")]
    public void AnAccountMarkerIsReadAsLowercase(string marker)
    {
        var document = CollectionBackupReader.Read(FileWithAccount(Quoted(marker), "1", Copy()));

        Assert.Null(document.FileIssue);
        Assert.Equal(OwnerMarker, IdText(document.Header!.Account!.Value));
        Assert.False(document.Header.AccountInvalid);
        Assert.Single(document.Rows);
    }

    [Theory]
    [InlineData("\"34c20e5a-40f3-57e0-a0e4-35661196b30\"")]
    [InlineData("\"34c20e5a-40f3-57e0-a0e4-35661196b3080\"")]
    [InlineData("\"34c20e5a40f357e0a0e435661196b308\"")]
    [InlineData("\" 34c20e5a-40f3-57e0-a0e4-35661196b308\"")]
    [InlineData("\"34c20e5a-40f3-57e0-a0e4-35661196b308 \"")]
    [InlineData("\"00000000-0000-0000-0000-000000000000\"")]
    [InlineData("1")]
    [InlineData("true")]
    [InlineData("{}")]
    [InlineData("[]")]
    public void AnAccountThatIsNotAMarkerIsInvalidDocument(string raw)
    {
        var document = CollectionBackupReader.Read(FileWithAccount(raw, "1", Copy()));

        AssertFileIssue(document, Codes.InvalidDocument);
        Assert.True(document.Header!.AccountInvalid);
        Assert.Null(document.Header.Account);
    }

    [Fact]
    public void AnInvalidAccountReportsTheCopiesArraysLength()
    {
        var document = CollectionBackupReader.Read(FileWithAccount("1", "1", Copy(("id", Quoted(Id(1)))), Copy(("id", Quoted(Id(2))))));

        AssertFileIssue(document, Codes.InvalidDocument);
        Assert.Equal(2, document.CopiesRead);
    }

    [Fact]
    public void ANewerVersionWithAnInvalidAccountIsNewerVersion()
    {
        var document = CollectionBackupReader.Read(FileWithAccount("\"34c20e5a\"", "2", Copy()));

        AssertFileIssue(document, Codes.NewerVersion);
    }

    [Fact]
    public void InvalidDocumentSaysTheHeaderIsIncompleteOrInvalid() =>
        Assert.Equal("The backup is damaged: its header is incomplete or invalid.", MessageFor(Codes.InvalidDocument));

    [Theory]
    [InlineData("invalid/account-not-uuid.grimoirebackup")]
    [InlineData("invalid/account-nil.grimoirebackup")]
    [InlineData("invalid/account-number.grimoirebackup")]
    public void AnInvalidAccountFixtureIsInvalidDocument(string file) =>
        AssertFileIssue(CollectionBackupReader.Read(CollectionBackupContractFixtures.Bytes(file)), Codes.InvalidDocument);

    [Fact]
    public void InvalidIdsAreNeverDuplicates()
    {
        var document = CollectionBackupReader.Read(File(
            Copy(("id", "\"00000000-0000-0000-0000-000000000000\"")),
            Copy(("id", "\"00000000-0000-0000-0000-000000000000\"")),
            Copy(("id", "\"not-an-id\"")),
            Copy(("id", "\"not-an-id\""))));

        Assert.Null(document.FileIssue);
        Assert.All(document.Rows, static row => Assert.Equal(Codes.InvalidId, row.Error));
    }

    // Row errors

    [Fact]
    public void EveryRowErrorIsReportedInOrderOnePerRow()
    {
        var expected = CollectionBackupContractFixtures.Cases.Single(static item => item.Name == "row-errors-merge")
            .ExpectationFor(CollectionBackupContractFixtures.Web).Rows;

        var document = CollectionBackupReader.Read(CollectionBackupContractFixtures.Bytes("valid/row-errors.grimoirebackup"));

        Assert.Null(document.FileIssue);
        Assert.Equal(expected.Count, document.Rows.Count);
        foreach (var (row, want) in document.Rows.Zip(expected))
        {
            Assert.Equal(want.Index, row.Index);
            Assert.Equal(want.Action == "skipped" ? want.Issues.Single() : null, row.Error);
            Assert.Equal(row.Error is null, row.Copy is not null);
        }

        // Every row error code appears, in the design's order.
        Assert.Equal(RowErrorCodes, document.Rows.Select(static row => row.Error).OfType<string>().Distinct().Take(RowErrorCodes.Count));
    }

    [Fact]
    public void ARowsCopyIdIsReadWhenItsIdIsValid()
    {
        var document = CollectionBackupReader.Read(CollectionBackupContractFixtures.Bytes("valid/row-errors.grimoirebackup"));

        Assert.All(document.Rows, static row =>
            Assert.Equal(row.Error is Codes.InvalidCopy or Codes.InvalidId, row.CopyId is null));
        Assert.Equal(Guid.Parse("0e440008-0000-4000-8000-000000000008"), document.Rows[8].CopyId);
    }

    [Fact]
    public void OnlyTheFirstRowErrorIsReported() =>
        Assert.Equal(Codes.InvalidGame, ReadOne(Copy(("game", "\"chess\""), ("condition", "\"excellent\""), ("updated_at", "\"x\""))).Error);

    [Theory]
    [InlineData("id", "42", Codes.InvalidId)]
    [InlineData("id", "\"0c0c0001-0000-4000-8000-00000000000\"", Codes.InvalidId)]
    [InlineData("id", "\"{0c0c0001-0000-4000-8000-000000000001}\"", Codes.InvalidId)]
    [InlineData("game", "null", Codes.InvalidGame)]
    [InlineData("game", "\"MTG\"", Codes.InvalidGame)]
    [InlineData("game", "\" mtg\"", Codes.InvalidGame)]
    [InlineData("name", "null", Codes.InvalidName)]
    [InlineData("name", "7", Codes.InvalidName)]
    [InlineData("name", "\"\\u3000\\u0085\"", Codes.InvalidName)]
    [InlineData("set_code", "[]", Codes.InvalidSetCode)]
    [InlineData("collector_number", "{}", Codes.InvalidCollectorNumber)]
    [InlineData("catalog_print_id", "1", Codes.InvalidPrintId)]
    [InlineData("catalog_print_id", "\"b14fae632e8249c18e62d84a65f27479\"", Codes.InvalidPrintId)]
    [InlineData("catalog_print_id", "\"b14fae63-2e82-49c1-8e62-d84a65f27479\"", Codes.PrintGameMismatch)]
    [InlineData("finish", "\"Foil\"", Codes.InvalidFinish)]
    [InlineData("finish", "\" foil\"", Codes.InvalidFinish)]
    [InlineData("finish", null, Codes.InvalidFinish)]
    [InlineData("condition", "\"Near_Mint\"", Codes.InvalidCondition)]
    [InlineData("condition", "\"excellent\"", Codes.InvalidCondition)]
    [InlineData("notes", "false", Codes.InvalidNotes)]
    [InlineData("inserted_at", null, Codes.InvalidTimestamp)]
    [InlineData("updated_at", "1780000000", Codes.InvalidTimestamp)]
    public void AMemberThatBreaksItsRuleGivesItsRowError(string member, string? raw, string code) =>
        Assert.Equal(code, ReadOne(Copy((member, raw))).Error);

    [Fact]
    public void EveryTokenIsAccepted()
    {
        Assert.All(Games, static game => Assert.Equal(game, ReadOne(Copy(("game", Quoted(game)))).Copy!.Game));
        Assert.All(Finishes, static finish => Assert.Equal(finish, ReadOne(Copy(("finish", Quoted(finish)))).Copy!.Finish));
        Assert.All(Conditions, static condition => Assert.Equal(condition, ReadOne(Copy(("condition", Quoted(condition)))).Copy!.Condition));
    }

    [Fact]
    public void ANonMagicCopyWithABlankPrintIdHasNoPrint()
    {
        var row = ReadOne(Copy(("game", "\"pokemon\""), ("catalog_print_id", "\" \"")));

        Assert.Null(row.Error);
        Assert.Null(row.Copy!.CatalogPrintId);
    }

    [Theory]
    [InlineData("id", Codes.InvalidId)]
    [InlineData("game", Codes.InvalidGame)]
    [InlineData("name", Codes.InvalidName)]
    [InlineData("set_code", Codes.InvalidSetCode)]
    [InlineData("collector_number", Codes.InvalidCollectorNumber)]
    [InlineData("catalog_print_id", Codes.InvalidPrintId)]
    [InlineData("finish", Codes.InvalidFinish)]
    [InlineData("condition", Codes.InvalidCondition)]
    [InlineData("notes", Codes.InvalidNotes)]
    [InlineData("inserted_at", Codes.InvalidTimestamp)]
    [InlineData("updated_at", Codes.InvalidTimestamp)]
    public void NulAndUnpairedSurrogatesFailTheirMember(string member, string code)
    {
        Assert.Equal(code, ReadOne(Copy((member, "\"Bolt \\u0000\""))).Error);
        Assert.Equal(code, ReadOne(Copy((member, "\"Bolt \\ud800\""))).Error);
        Assert.Equal(code, ReadOne(Copy((member, "\"\\udc00 Bolt\""))).Error);
        Assert.Equal(code, ReadOne(Copy((member, "\"\\ud800\\ud800\""))).Error);
    }

    [Fact]
    public void ASurrogatePairEscapeIsOneCodePoint()
    {
        var row = ReadOne(Copy(("name", "\"\\ud83d\\ude00\"")));

        Assert.Equal("\U0001F600", row.Copy!.Name);
    }

    [Fact]
    public void AnUnknownMembersValueIsNeverRead()
    {
        var row = ReadOne(Copy(("extra", "\"\\ud800\\u0000\""), ("other", "[[[{\"x\":\"\\udc00\"}]]]")));

        Assert.Null(row.Error);
    }

    // Normalization

    [Fact]
    public void TheTextRulesFixtureReadsAsItsState()
    {
        var expected = CollectionBackupStates.Copies("states/text-rules.grimoirebackup").ToDictionary(static copy => copy.Id);

        var document = CollectionBackupReader.Read(CollectionBackupContractFixtures.Bytes("valid/text-rules.grimoirebackup"));

        Assert.Null(document.FileIssue);
        Assert.All(document.Rows, row => Assert.Equal(expected[row.CopyId!.Value], row.Copy));
    }

    [Theory]
    [InlineData("\"stra\\u00DFe\"", "STRASSE")]
    [InlineData("\"\\uFB01\"", "FI")]
    [InlineData("\"\\u0131\"", "I")]
    [InlineData("\"\\u0130\"", "\u0130")]
    [InlineData("\"\\u0149\"", "\u02BCN")]
    [InlineData("\" sta \"", "STA")]
    [InlineData("\"\\u3000\"", null)]
    [InlineData("\"\"", null)]
    [InlineData("null", null)]
    public void ASetCodeIsTrimmedBlankToNullThenUpperCased(string raw, string? expected) =>
        Assert.Equal(expected, ReadOne(Copy(("set_code", raw))).Copy!.SetCode);

    [Fact]
    public void ASetCodeIsMeasuredAfterUpperCasing()
    {
        Assert.Equal(Codes.InvalidSetCode, ReadOne(Copy(("set_code", Quoted(new string('ß', 128))))).Error);
        Assert.Equal(new string('S', 254), ReadOne(Copy(("set_code", Quoted(new string('ß', 127))))).Copy!.SetCode);
    }

    [Fact]
    public void TrimmingRemovesOnlyTheWhiteSpaceSet()
    {
        var row = ReadOne(Copy(
            ("name", "\"\\u3000Bolt\\u0085\""),
            ("collector_number", "\"\\uFEFF12\\u200B\""),
            ("notes", "\"\\u200Bnote\\u001F\\u180E\"")));

        Assert.Equal("Bolt", row.Copy!.Name);
        Assert.Equal("\uFEFF12\u200B", row.Copy.CollectorNumber);
        Assert.Equal("\u200Bnote\u001F\u180E", row.Copy.Notes);
    }

    [Fact]
    public void InnerLineBreaksAreKept() =>
        Assert.Equal("line one\nline two", ReadOne(Copy(("notes", "\" line one\\nline two\\n\""))).Copy!.Notes);

    [Fact]
    public void AnIdIsNotTrimmedAndIsReadAsLowercase()
    {
        Assert.Equal(Codes.InvalidId, ReadOne(Copy(("id", Quoted(" " + Id(1))))).Error);

        var document = CollectionBackupReader.Read(CollectionBackupContractFixtures.Bytes("valid/uppercase-ids.grimoirebackup"));
        var expected = CollectionBackupStates.Copies("states/uppercase-ids.grimoirebackup");

        Assert.Null(document.FileIssue);
        Assert.Equal(expected.Select(static copy => copy.Id).Order(IdOrder), document.Rows.Select(static row => row.CopyId!.Value).Order(IdOrder));
        Assert.Equal(expected.OrderBy(static copy => copy.Id, IdOrder), document.Rows.Select(static row => row.Copy!).OrderBy(static copy => copy.Id, IdOrder));
    }

    [Fact]
    public void APrintIdIsTrimmedAndReadAsLowercase()
    {
        var row = ReadOne(Copy(("game", "\"mtg\""), ("catalog_print_id", "\" B14FAE63-2E82-49C1-8E62-D84A65F27479\\t\"")));

        Assert.Equal(Guid.Parse("b14fae63-2e82-49c1-8e62-d84a65f27479"), row.Copy!.CatalogPrintId);
    }

    [Fact]
    public void UnknownMembersAreIgnored()
    {
        var document = CollectionBackupReader.Read(CollectionBackupContractFixtures.Bytes("valid/unknown-members.grimoirebackup"));

        Assert.Null(document.FileIssue);
        Assert.Equal(CollectionBackupStates.Copies("states/unknown-members.grimoirebackup").Single(), Assert.Single(document.Rows).Copy);
    }

    [Fact]
    public void AbsentNullableMembersReadAsNull()
    {
        var row = ReadOne(Copy(("set_code", null), ("collector_number", null), ("catalog_print_id", null), ("notes", null)));

        Assert.Null(row.Error);
        Assert.Equal(new CollectionBackupCopy(
            Guid.Parse(Id(1)), "other", "Test Card", null, null, null, "nonfoil", "near_mint", null,
            CollectionBackupStates.Instant(Timestamp), CollectionBackupStates.Instant(Timestamp)), row.Copy);

        var document = CollectionBackupReader.Read(CollectionBackupContractFixtures.Bytes("valid/absent-nullable-members.grimoirebackup"));
        Assert.Equal(CollectionBackupStates.Copies("states/absent-nullable-members.grimoirebackup"), document.Rows.Select(static row => row.Copy!));
    }

    [Fact]
    public void TextIsBoundAt255CodePointsAfterTrimming()
    {
        var astral255 = string.Concat(Enumerable.Repeat("\U0001F600", 255));

        Assert.Equal(astral255, ReadOne(Copy(("notes", Quoted(astral255)))).Copy!.Notes);
        Assert.Equal(Codes.InvalidNotes, ReadOne(Copy(("notes", Quoted(astral255 + "\U0001F600")))).Error);
        Assert.Equal(astral255, ReadOne(Copy(("name", Quoted(astral255)))).Copy!.Name);
        Assert.Equal(Codes.InvalidName, ReadOne(Copy(("name", Quoted(astral255 + "x")))).Error);
        Assert.Equal(Codes.InvalidCollectorNumber, ReadOne(Copy(("collector_number", Quoted(new string('1', 256))))).Error);
        Assert.Equal(new string('N', 255), ReadOne(Copy(("name", Quoted("  " + new string('N', 255) + "  ")))).Copy!.Name);
    }

    [Theory]
    [InlineData("0001-01-01T00:00:00Z", "2024-02-29T23:59:59Z", null)]
    [InlineData("2026-06-01T10:00:00Z", "2026-06-01T10:00:00Z", null)]
    [InlineData("0000-01-01T00:00:00Z", "2026-06-01T10:00:00Z", Codes.InvalidTimestamp)]
    [InlineData("2026-06-01T10:00:00Z", "2025-02-29T10:00:00Z", Codes.InvalidTimestamp)]
    [InlineData("2026-06-01T10:00:00Z", "2026-06-01T24:00:00Z", Codes.InvalidTimestamp)]
    [InlineData("2026-06-01T10:00:00Z", "2026-06-01T23:59:60Z", Codes.InvalidTimestamp)]
    [InlineData("2026-06-01T10:00:00Z", "2026-06-01T09:59:59Z", Codes.InvalidTimestamp)]
    [InlineData("2026-06-01T10:00:00Z", "2026-06-01T10:00:00.5Z", Codes.InvalidTimestamp)]
    [InlineData("2026-06-01T10:00:00Z", "2026-06-01T10:00:00+00:00", Codes.InvalidTimestamp)]
    [InlineData("2026-06-01t10:00:00Z", "2026-06-01T10:00:00Z", Codes.InvalidTimestamp)]
    public void TimestampsFollowTheExactShape(string insertedAt, string updatedAt, string? code)
    {
        var row = ReadOne(Copy(("inserted_at", Quoted(insertedAt)), ("updated_at", Quoted(updatedAt))));

        Assert.Equal(code, row.Error);
        if (code is null)
        {
            Assert.Equal(CollectionBackupStates.Instant(insertedAt), row.Copy!.InsertedAt);
            Assert.Equal(DateTimeKind.Utc, row.Copy.UpdatedAt.Kind);
        }
    }

    [Fact]
    public void NameAndCapitalNameAreNotDuplicates()
    {
        var document = CollectionBackupReader.Read(CollectionBackupContractFixtures.Bytes("valid/name-and-capital-name.grimoirebackup"));

        Assert.Null(document.FileIssue);
        Assert.Equal(CollectionBackupStates.Copies("states/name-and-capital-name.grimoirebackup").Single(), Assert.Single(document.Rows).Copy);
    }

    [Fact]
    public void Depth64IsAcceptedInsideAnUnknownMember()
    {
        var document = CollectionBackupReader.Read(CollectionBackupContractFixtures.Bytes("valid/depth-64.grimoirebackup"));

        Assert.Null(document.FileIssue);
        Assert.Null(Assert.Single(document.Rows).Error);
    }

    [Fact]
    public void Depth65IsMalformedAnywhere()
    {
        // The top-level object is depth 1, copies 2, a copy 3: 62 more arrays reach 65.
        var deep = new string('[', 62) + new string(']', 62);

        Assert.Null(CollectionBackupReader.Read(File(Copy(("extra", deep[1..^1])))).FileIssue);
        AssertFileIssue(CollectionBackupReader.Read(File(Copy(("extra", deep)))), Codes.MalformedJson);
    }

    [Fact]
    public void AnEscapedDuplicateNameIsMalformed() =>
        AssertFileIssue(CollectionBackupReader.Read(File(Copy(("n\\u0061me", "\"Twin\"")))), Codes.MalformedJson);

    [Fact]
    public void ReadingIsWhitespaceAndOrderInsensitive()
    {
        var document = Read(
            "\t{ \"copies\" : [ { \"updated_at\" : \"2026-06-01T10:00:00Z\" , \"inserted_at\":\"2026-06-01T10:00:00Z\",\"condition\":\"mint\"," +
            "\"finish\":\"foil\",\"name\":\"Bolt\",\"game\":\"other\",\"id\":\"" + Id(9) + "\" } ] ,\r\n \"source\":\"ios\",\"exported_at\":\"2026-12-01T09:30:00Z\"," +
            "\"version\":1,\"format\":\"grimoire-collection-backup\"}\n\n");

        Assert.Null(document.FileIssue);
        Assert.Equal("Bolt", Assert.Single(document.Rows).Copy!.Name);
    }

    private static void AssertFileIssue(CollectionBackupDocument document, string code)
    {
        Assert.Equal(code, document.FileIssue?.Code);
        Assert.Equal(CollectionBackupTokens.Error, document.FileIssue!.Severity);
        Assert.Null(document.FileIssue.Index);
        Assert.Null(document.FileIssue.CopyId);
        Assert.Equal(MessageFor(code), document.FileIssue.Message);
        Assert.Empty(document.Rows);
    }
}
