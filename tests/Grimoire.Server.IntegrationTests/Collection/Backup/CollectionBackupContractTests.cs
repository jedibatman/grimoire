using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using Grimoire.Server.Features.Collection.Internal.Backup;
using Grimoire.Server.Features.Collection.Internal.Rules;
using static Grimoire.Server.IntegrationTests.Collection.Backup.CollectionBackupContractFixtures;

namespace Grimoire.Server.IntegrationTests.Collection.Backup;

/// <summary>
/// The shared backup fixtures in <c>src/contracts/collection-backup/v1/</c> against the format
/// constants: <c>schema.json</c>'s members, enumerations, and limits; every file
/// <c>cases.json</c> names; every case's mode, platforms, catalog, and codes; the phone's
/// <c>expect.ios</c> outcomes; and the web golden bytes of the <c>states/</c> files. No database.
/// </summary>
public sealed class CollectionBackupContractTests
{
    private static readonly string[] Actions = ["create", "update", "unchanged", "kept_newer", "skipped"];

    private static readonly string[] ConcreteFinishes = ["nonfoil", "foil", "etched"];

    private static readonly string[] GenerateRules = [TooManyCopiesRule, FileTooLargeRule];

    private static readonly string[] Platforms = [Web, Ios];

    private static readonly string[] Catalogs = [CatalogFile, NoCatalog];

    private const string DetailsMember = "details";

    private const string FileIssueDetailsMember = "fileIssueDetails";

    // The unknown member the surrogate fixture adds to the minimal file's copy.
    private const string SurrogateMember = ",\"unknown\\ud800\":true";

    private static readonly string[] RowMembers = ["index", "action", "restoredCopyId", "issues", DetailsMember];

    private static readonly string[] IdentityFields = ["name", "set_code", "collector_number"];

    // The row issue codes with details, each with its one key; every other row code has none.
    private static readonly Dictionary<string, string> RowDetailKeys = new(StringComparer.Ordinal)
    {
        [CollectionBackupFormat.Codes.IdentityFromCatalog] = CollectionBackupFormat.FieldsDetail,
        [CollectionBackupFormat.Codes.PrintLinkRemoved] = CollectionBackupTokens.StoredPrintIdDetail
    };

    // schema.json

    [Fact]
    public void TheSchemaMembersRequiredListsEnumerationsAndLimitsEqualTheFormatConstants()
    {
        var schema = Json(SchemaFile);
        var copy = schema.GetProperty("$defs").GetProperty("copy");

        Assert.Equal("https://json-schema.org/draft/2020-12/schema", schema.GetProperty("$schema").GetString());
        Assert.Equal(CollectionBackupFormat.DocumentMembers, PropertyNames(schema));
        Assert.Equal(CollectionBackupFormat.RequiredDocumentMembers, Strings(schema.GetProperty("required")));
        Assert.Equal(CollectionBackupFormat.CopyMembers, PropertyNames(copy));
        Assert.Equal(CollectionBackupFormat.RequiredCopyMembers, Strings(copy.GetProperty("required")));

        var properties = schema.GetProperty("properties");
        Assert.Equal(CollectionBackupFormat.FormatName, properties.GetProperty("format").GetProperty("const").GetString());
        Assert.Equal(CollectionBackupFormat.Version, properties.GetProperty("version").GetProperty("const").GetInt32());
        Assert.Equal(CollectionBackupFormat.MaxCopies, properties.GetProperty("copies").GetProperty("maxItems").GetInt32());
        Assert.Equal(CollectionBackupFormat.MaxSourceLength, properties.GetProperty("source").GetProperty("maxLength").GetInt32());

        var copyProperties = copy.GetProperty("properties");
        Assert.Equal(CollectionBackupFormat.Games, Strings(copyProperties.GetProperty("game").GetProperty("enum")));
        Assert.Equal(CollectionBackupFormat.Finishes, Strings(copyProperties.GetProperty("finish").GetProperty("enum")));
        Assert.Equal(CollectionBackupFormat.Conditions, Strings(copyProperties.GetProperty("condition").GetProperty("enum")));
        foreach (var member in CollectionBackupFormat.TextMembers)
        {
            Assert.Equal(CollectionBackupFormat.MaxTextCodePoints, copyProperties.GetProperty(member).GetProperty("maxLength").GetInt32());
        }
    }

    [Fact]
    public void TheFormatTokensAreTheStoredTokens()
    {
        Assert.Equal(CollectionTokens.Games.Order(StringComparer.Ordinal), CollectionBackupFormat.Games.Order(StringComparer.Ordinal));
        Assert.Equal(CollectionTokens.Finishes.Order(StringComparer.Ordinal), CollectionBackupFormat.Finishes.Order(StringComparer.Ordinal));
        Assert.Equal(CollectionTokens.Conditions.Order(StringComparer.Ordinal), CollectionBackupFormat.Conditions.Order(StringComparer.Ordinal));
    }

    // cases.json

    [Fact]
    public void TheCasesHeaderNamesTheOwnersTheClockAndTheDerivedChain()
    {
        var header = CasesJson;

        Assert.Equal("grimoire-collection-backup-cases", header.GetProperty("fixtures").GetString());
        Assert.Equal(CollectionBackupFormat.Version, header.GetProperty("version").GetInt32());
        Assert.True(Guid.TryParseExact(header.GetProperty("owner").GetString(), "D", out var owner));
        Assert.True(Guid.TryParseExact(header.GetProperty("otherOwner").GetString(), "D", out var otherOwner));
        Assert.NotEqual(owner, otherOwner);
        Assert.True(CollectionBackupFormat.TryParseTimestamp(header.GetProperty("now").GetString(), out _));

        var chain = header.GetProperty("derivedChain");
        Assert.Equal("11111111-1111-4111-8111-111111111111", chain.GetProperty("rowId").GetString());
        var ids = Strings(chain.GetProperty("ids"));
        Assert.Equal(9, ids.Count);
        Assert.Equal("50e1f4f7-8b08-5442-86a5-dcf9b8917fcc", ids[0]);
        Assert.Equal(9, ids.Distinct(StringComparer.Ordinal).Count());
        Assert.All(ids, static id => Assert.Equal(CollectionBackupFormat.IdText(Guid.ParseExact(id, "D")), id));
    }

    [Fact]
    public void EveryFileTheCasesNameExists()
    {
        var missing = new List<string>();
        foreach (var item in Cases)
        {
            if (item.File.ValueKind == JsonValueKind.String)
            {
                Require(item.File.GetString());
            }
            else
            {
                Assert.Contains(item.File.GetProperty("generate").GetString(), GenerateRules);
            }

            Require(item.Before);
            Require(item.OtherOwnerBefore);
            foreach (var platform in item.Platforms)
            {
                var expected = item.ExpectationFor(platform);
                Require(expected.After);
                Require(expected.OtherOwnerAfter);
            }
        }

        Assert.Empty(missing);

        void Require(string? relative)
        {
            if (relative is not null && !Exists(relative))
            {
                missing.Add(relative);
            }
        }
    }

    [Fact]
    public void EveryCaseNamesAKnownModePlatformCatalogActionAndCode()
    {
        var cases = Cases;
        Assert.Equal(cases.Count, cases.Select(static item => item.Name).Distinct(StringComparer.Ordinal).Count());

        foreach (var item in cases)
        {
            Assert.False(string.IsNullOrWhiteSpace(item.Description), item.Name);
            Assert.Contains(item.Mode, CollectionBackupFormat.Modes);
            Assert.NotEmpty(item.Platforms);
            Assert.All(item.Platforms, static platform => Assert.Contains(platform, Platforms));
            Assert.Equal(item.Platforms.Count, item.Platforms.Distinct(StringComparer.Ordinal).Count());
            Assert.Contains(item.Catalog, Catalogs);
            if (item.Catalog == NoCatalog)
            {
                // The phone's catalog always ships, so an unready catalog is a web case only.
                Assert.Equal([Web], item.Platforms);
            }

            foreach (var platform in item.Platforms)
            {
                var expected = item.ExpectationFor(platform);
                if (item.OtherOwnerBefore is null)
                {
                    Assert.Null(expected.OtherOwnerAfter);
                }

                if (expected.FileIssue is { } fileIssue)
                {
                    Assert.Contains(fileIssue, CollectionBackupFormat.FileIssueCodes);
                }

                Assert.Equal(expected.Complete, expected.FileIssue is null);
                Assert.Equal(!expected.Complete, expected.After is null);
                Assert.Equal(Enumerable.Range(0, expected.Rows.Count), expected.Rows.Select(static row => row.Index));
                foreach (var row in expected.Rows)
                {
                    Assert.Contains(row.Action, Actions);
                    if (row.Action == "skipped")
                    {
                        Assert.Null(row.RestoredCopyId);
                    }
                    else
                    {
                        Assert.True(
                            Guid.TryParseExact(row.RestoredCopyId, "D", out var restored) &&
                            CollectionBackupFormat.IdText(restored) == row.RestoredCopyId,
                            $"{item.Name} row {row.Index}: restoredCopyId {row.RestoredCopyId} is not a lowercase hyphenated UUID");
                    }

                    if (row.Action == "skipped")
                    {
                        Assert.Single(row.Issues);
                        Assert.Contains(row.Issues[0], CollectionBackupFormat.RowErrorCodes);
                    }
                    else
                    {
                        Assert.All(row.Issues, static code => Assert.Contains(code, CollectionBackupFormat.WarningCodes));
                        Assert.Equal(
                            row.Issues.OrderBy(static code => IndexOf(CollectionBackupFormat.WarningCodes, code)),
                            row.Issues);
                    }

                    Assert.All(row.Details?.Keys ?? [], code => Assert.Contains(code, row.Issues));
                }
            }
        }
    }

    [Fact]
    public void EveryPhoneOutcomeReplacesAnExpectMemberAndNamesAPhoneState()
    {
        foreach (var item in Cases)
        {
            var hasIos = item.Expect.TryGetProperty("ios", out var ios);
            var unresolvedPrint = item.ExpectationFor(Web).Rows.Any(static row => row.Issues.Contains("print_not_in_catalog"));

            // A case whose print the catalog lacks carries the phone's outcome, which keeps the id.
            Assert.Equal(unresolvedPrint, hasIos);
            if (!hasIos)
            {
                continue;
            }

            Assert.Contains(Ios, item.Platforms);
            foreach (var member in ios.EnumerateObject())
            {
                Assert.NotEqual("ios", member.Name);
                Assert.True(item.Expect.TryGetProperty(member.Name, out _), $"{item.Name}: expect.ios.{member.Name} names no member of expect");
            }

            var after = ios.GetProperty("after").GetString();
            Assert.Equal($"states/{item.Name}.ios.grimoirebackup", after);
            var state = Json(after!);
            Assert.Equal(CollectionBackupFormat.FormatName, state.GetProperty("format").GetString());
            Assert.Equal(CollectionBackupFormat.Version, state.GetProperty("version").GetInt32());
            Assert.Equal(CollectionBackupFormat.IosSource, state.GetProperty("source").GetString());
            Assert.Equal(JsonValueKind.Array, state.GetProperty("copies").ValueKind);
        }
    }

    [Fact]
    public void EveryIssueCodeHasItsMessage()
    {
        var expectations = Cases.SelectMany(static item => item.Platforms.Select(item.ExpectationFor)).ToList();
        string[] codes =
        [
            .. CollectionBackupFormat.FileIssueCodes,
            .. CollectionBackupFormat.RowErrorCodes,
            .. CollectionBackupFormat.WarningCodes,
            .. expectations.Select(static expected => expected.FileIssue).OfType<string>(),
            .. expectations.SelectMany(static expected => expected.Rows.SelectMany(static row => row.Issues))
        ];

        Assert.All(codes, static code => Assert.False(string.IsNullOrWhiteSpace(CollectionBackupFormat.MessageFor(code)), code));
    }

    [Fact]
    public void TheIssueCodesAreInTheDesignsOrder()
    {
        Assert.Equal(
            [
                "file_too_large", "invalid_encoding", "malformed_json", "unsupported_format", "newer_version",
                "unsupported_version", "invalid_document", "too_many_copies", "duplicate_copy_id", "catalog_not_synced",
                "no_importable_copies", "row_errors_block_replace"
            ],
            CollectionBackupFormat.FileIssueCodes);
        Assert.Equal(
            [
                "invalid_copy", "invalid_id", "invalid_game", "invalid_name", "invalid_set_code",
                "invalid_collector_number", "invalid_print_id", "print_game_mismatch", "invalid_finish",
                "invalid_condition", "invalid_notes", "invalid_timestamp"
            ],
            CollectionBackupFormat.RowErrorCodes);
        Assert.Equal(
            [
                "print_not_in_catalog", "identity_from_catalog", "finish_not_offered", "future_timestamp",
                "same_time_differs", "print_link_removed"
            ],
            CollectionBackupFormat.WarningCodes);
    }

    [Fact]
    public void TheCatalogPrintIdsAreUniqueAndTheirFinishesAreConcrete()
    {
        var prints = CatalogPrints;

        Assert.NotEmpty(prints);
        Assert.Equal(prints.Count, prints.Select(static print => print.Id).Distinct().Count());
        Assert.All(prints, static print => Assert.All(print.Finishes, static finish => Assert.Contains(finish, ConcreteFinishes)));
        Assert.Contains(prints, static print => print.Finishes.Count == 3);
        Assert.Contains(prints, static print => print.Finishes is ["nonfoil"]);
        Assert.Contains(prints, static print => print.Finishes.Count == 0);
        Assert.Contains(prints, static print => print.Name.Contains(" // ", StringComparison.Ordinal));
    }

    [Fact]
    public void TheGeneratedFilesFollowTheirRules()
    {
        Assert.Equal(FileTooLargeLength - 1, CollectionBackupFormat.MaxFileBytes);
        Assert.Equal(TooManyCopiesCount - 1, CollectionBackupFormat.MaxCopies);

        var large = Generate(FileTooLargeRule);
        Assert.Equal(FileTooLargeLength, large.Length);
        Assert.True(large.Length > CollectionBackupFormat.MaxFileBytes);
        Assert.Equal(Bytes(MinimalFile), large[..Bytes(MinimalFile).Length]);

        using var many = JsonDocument.Parse(Generate(TooManyCopiesRule));
        var copies = many.RootElement.GetProperty("copies");
        Assert.Equal(TooManyCopiesCount, copies.GetArrayLength());
        Assert.Equal("00000000-0000-4000-8000-000000000001", copies[0].GetProperty("id").GetString());
        Assert.Equal("00000000-0000-4000-8000-000000100001", copies[TooManyCopiesCount - 1].GetProperty("id").GetString());
    }

    [Fact]
    public void TheInvalidUtf8FixtureIsExactlyItsTwoBytes() =>
        Assert.Equal([0xC3, 0x28], Bytes("invalid/invalid-utf8.grimoirebackup"));

    // The 12/16/2026 settlements (design, Owner Decisions 12/16/2026)

    [Fact]
    public void TheByteOrderMarkThenInvalidUtf8FixtureIsExactlyItsFiveBytes() =>
        Assert.Equal([0xEF, 0xBB, 0xBF, 0xC3, 0x28], Bytes(BomThenInvalidUtf8File));

    [Fact]
    public void TheSurrogateMemberNameFixtureIsTheMinimalFileWithOneUnknownMemberWhoseNameHasAnUnpairedSurrogate()
    {
        var text = Encoding.UTF8.GetString(Bytes(SurrogateMemberNameFile));

        Assert.Contains(SurrogateMember, text, StringComparison.Ordinal);
        Assert.Equal(Encoding.UTF8.GetString(Bytes(MinimalFile)), text.Replace(SurrogateMember, string.Empty, StringComparison.Ordinal));
    }

    [Theory]
    [InlineData(BomThenInvalidUtf8File, "invalid_encoding")]
    [InlineData(SurrogateMemberNameFile, "malformed_json")]
    [InlineData(DuplicateCopyIdTwoPairsFile, "duplicate_copy_id")]
    public void EachSettlementFixtureHasItsCaseOnBothPlatforms(string file, string code)
    {
        var item = Assert.Single(Cases, item => item.File.ValueKind == JsonValueKind.String && item.File.GetString() == file);

        Assert.Equal(Platforms, item.Platforms);
        Assert.All(item.Platforms, platform => Assert.Equal(code, item.ExpectationFor(platform).FileIssue));
    }

    [Fact]
    public void EveryCaseRowHoldsOnlyTheRowMembersInOrder()
    {
        foreach (var item in Cases)
        {
            List<JsonElement> rowLists = [item.Expect.GetProperty("rows")];
            if (item.Expect.TryGetProperty("ios", out var ios) && ios.TryGetProperty("rows", out var iosRows))
            {
                rowLists.Add(iosRows);
            }

            foreach (var row in rowLists.SelectMany(static rows => rows.EnumerateArray()))
            {
                var names = row.EnumerateObject().Select(static member => member.Name).ToList();
                Assert.True(
                    (row.TryGetProperty(DetailsMember, out _) ? RowMembers : RowMembers[..^1]).SequenceEqual(names),
                    $"{item.Name}: a row holds [{string.Join(", ", names)}]");
            }
        }
    }

    [Fact]
    public void OnlyRowsWhoseIssuesHaveDetailsCarryThemKeyedByIssueCode()
    {
        foreach (var item in Cases)
        {
            var storedPrints = CollectionBackupStates.Copies(item.Before)
                .Select(static copy => copy.CatalogPrintId)
                .OfType<Guid>()
                .Select(CollectionBackupFormat.IdText)
                .ToHashSet(StringComparer.Ordinal);
            foreach (var platform in item.Platforms)
            {
                foreach (var row in item.ExpectationFor(platform).Rows)
                {
                    var codes = row.Issues.Where(RowDetailKeys.ContainsKey).ToList();
                    if (codes.Count == 0)
                    {
                        Assert.True(row.Details is null, $"{item.Name} row {row.Index}: details on issues that have none");
                        continue;
                    }

                    Assert.NotNull(row.Details);
                    Assert.Equal(codes.Order(StringComparer.Ordinal), row.Details.Keys.Order(StringComparer.Ordinal));
                    foreach (var code in codes)
                    {
                        var details = row.Details[code];
                        Assert.Equal([RowDetailKeys[code]], details.Keys);
                        var value = details[RowDetailKeys[code]];
                        if (code == CollectionBackupFormat.Codes.IdentityFromCatalog)
                        {
                            // The differing members, in table order, joined by "," with no spaces.
                            var fields = value.Split(',');
                            Assert.Equal(IdentityFields.Where(fields.Contains), fields);
                        }
                        else
                        {
                            Assert.True(IsIdText(value), $"{item.Name} row {row.Index}: storedPrintId {value}");
                            Assert.Contains(value, storedPrints);
                        }
                    }
                }
            }
        }
    }

    [Fact]
    public void EveryCaseExpectsFileIssueDetailsWhichOnlyDuplicateCopyIdCarries()
    {
        var duplicateCases = 0;
        foreach (var item in Cases)
        {
            Assert.True(item.Expect.TryGetProperty(FileIssueDetailsMember, out var raw), $"{item.Name}: expect has no {FileIssueDetailsMember}");
            Assert.True(raw.ValueKind is JsonValueKind.Object or JsonValueKind.Null, $"{item.Name}: {FileIssueDetailsMember} is {raw.ValueKind}");

            foreach (var platform in item.Platforms)
            {
                var expected = item.ExpectationFor(platform);
                if (expected.FileIssue != CollectionBackupFormat.Codes.DuplicateCopyId)
                {
                    Assert.True(expected.FileIssueDetails is null, $"{item.Name}: {FileIssueDetailsMember} without a duplicate_copy_id");
                    continue;
                }

                duplicateCases++;
                Assert.NotNull(expected.FileIssueDetails);
                Assert.Equal([CollectionBackupTokens.CopyIdDetail], expected.FileIssueDetails.Keys);
                var copyId = expected.FileIssueDetails[CollectionBackupTokens.CopyIdDetail];
                Assert.True(IsIdText(copyId), $"{item.Name}: copyId {copyId}");
                var fileIds = Json(item.File.GetString()!).GetProperty("copies").EnumerateArray()
                    .Select(static copy => copy.GetProperty("id").GetString()!.ToLowerInvariant());
                Assert.Contains(copyId, fileIds);
            }
        }

        Assert.NotEqual(0, duplicateCases);
    }

    [Fact]
    public void EveryCasesTotalsFollowItsRowsOrItsFileLevelIssue()
    {
        var firstRowCheck = IndexOf(CollectionBackupFormat.FileIssueCodes, CollectionBackupFormat.Codes.NoImportableCopies);
        var firstHeaderCheck = IndexOf(CollectionBackupFormat.FileIssueCodes, CollectionBackupFormat.Codes.NewerVersion);
        foreach (var item in Cases)
        {
            foreach (var platform in item.Platforms)
            {
                var expected = item.ExpectationFor(platform);
                var order = expected.FileIssue is { } code ? IndexOf(CollectionBackupFormat.FileIssueCodes, code) : int.MaxValue;
                if (order < firstRowCheck)
                {
                    // No row is evaluated: copiesRead is the copies array's length when the read got
                    // past the format check, else 0, and every other total is 0.
                    Assert.Empty(expected.Rows);
                    Assert.Equal(new CollectionBackupExpectedTotals(order < firstHeaderCheck ? 0 : CopiesLength(item), 0, 0, 0, 0, 0, 0), expected.Totals);
                    continue;
                }

                var rows = expected.Rows;
                Assert.Equal(
                    new CollectionBackupExpectedTotals(
                        rows.Count, Count("create"), Count("update"), Count("unchanged"), Count("kept_newer"), Count("skipped"), expected.Totals.CopiesToDelete),
                    expected.Totals);
                if (!expected.Complete || item.Mode == CollectionBackupFormat.MergeMode)
                {
                    Assert.Equal(0, expected.Totals.CopiesToDelete);
                }

                if (expected.FileIssue == CollectionBackupFormat.Codes.NoImportableCopies)
                {
                    Assert.Equal(CollectionBackupFormat.MergeMode, item.Mode);
                    Assert.All(rows, static row => Assert.Equal("skipped", row.Action));
                }
                else if (expected.FileIssue == CollectionBackupFormat.Codes.RowErrorsBlockReplace)
                {
                    // An incomplete replace counts every row's action and deletes nothing, though
                    // the owner holds a copy no row restores, which a complete replace would delete.
                    Assert.Equal(CollectionBackupFormat.ReplaceMode, item.Mode);
                    Assert.Contains(rows, static row => row.Action == "skipped");
                    Assert.Contains(rows, static row => row.Action != "skipped");
                    var restored = rows.Select(static row => row.RestoredCopyId).OfType<string>().ToHashSet(StringComparer.Ordinal);
                    Assert.Contains(CollectionBackupStates.Copies(item.Before), copy => !restored.Contains(CollectionBackupFormat.IdText(copy.Id)));
                }

                int Count(string action) => rows.Count(row => row.Action == action);
            }
        }
    }

    // CollectionBackupFormat

    [Theory]
    [InlineData("0001-01-01T00:00:00Z")]
    [InlineData("2024-02-29T23:59:59Z")]
    [InlineData("9999-12-31T23:59:59Z")]
    [InlineData("2026-12-08T12:00:00Z")]
    public void ATimestampParsesAndFormatsBackToItsText(string text)
    {
        Assert.True(CollectionBackupFormat.TryParseTimestamp(text, out var value));
        Assert.Equal(DateTimeKind.Utc, value.Kind);
        Assert.Equal(text, CollectionBackupFormat.FormatTimestamp(value));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("0000-01-01T00:00:00Z")]
    [InlineData("2025-02-29T10:00:00Z")]
    [InlineData("2026-13-01T10:00:00Z")]
    [InlineData("2026-04-31T10:00:00Z")]
    [InlineData("2026-06-01T24:00:00Z")]
    [InlineData("2026-06-01T23:60:00Z")]
    [InlineData("2026-06-01T23:59:60Z")]
    [InlineData("2026-06-01T10:00:00.5Z")]
    [InlineData("2026-06-01T10:00:00+00:00")]
    [InlineData("2026-06-01t10:00:00Z")]
    [InlineData("2026-06-01T10:00:00z")]
    [InlineData("2026-06-01 10:00:00Z")]
    [InlineData("2026-6-01T10:00:00Z")]
    [InlineData("+026-06-01T10:00:00Z")]
    [InlineData("2026-06-01T10:00:00Z ")]
    [InlineData("２０２６-06-01T10:00:00Z")]
    public void ATimestampOutsideTheExactShapeIsRefused(string? text) =>
        Assert.False(CollectionBackupFormat.TryParseTimestamp(text, out _));

    [Fact]
    public void FormattingRefusesALocalOrFractionalInstant()
    {
        Assert.Throws<ArgumentException>(() => CollectionBackupFormat.FormatTimestamp(new DateTime(2026, 6, 1, 10, 0, 0, DateTimeKind.Local)));
        Assert.Throws<ArgumentException>(() => CollectionBackupFormat.FormatTimestamp(new DateTime(2026, 6, 1, 10, 0, 0, 500, DateTimeKind.Utc)));
    }

    [Fact]
    public void IdsOrderByTheirLowercaseTextNotByGuidBytes()
    {
        var byteOrderFirst = Guid.ParseExact("01000000-0000-4000-8000-000000000000", "D");
        var textOrderFirst = Guid.ParseExact("00000001-0000-4000-8000-000000000000", "D");

        Assert.True(CollectionBackupFormat.CompareIds(textOrderFirst, byteOrderFirst) < 0);
        Assert.True(byteOrderFirst.ToByteArray().AsSpan().SequenceCompareTo(textOrderFirst.ToByteArray()) < 0);
        Assert.Equal([textOrderFirst, byteOrderFirst], new[] { byteOrderFirst, textOrderFirst }.Order(CollectionBackupFormat.IdOrder));
        Assert.Equal("abcdef01-2345-4678-9abc-def012345678", CollectionBackupFormat.IdText(Guid.ParseExact("ABCDEF01-2345-4678-9ABC-DEF012345678", "D")));
    }

    [Theory]
    [InlineData("web", true)]
    [InlineData("ios", true)]
    [InlineData("a-backup-tool-0123456789-abcdefg", true)]
    [InlineData("", false)]
    [InlineData("Web", false)]
    [InlineData("web_app", false)]
    [InlineData("aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa", false)]
    public void ASourceIsOneTo32LowercaseLettersDigitsOrHyphens(string source, bool valid) =>
        Assert.Equal(valid, CollectionBackupFormat.IsSource(source));

    [Fact]
    public void TheFileNameIsTheExportDateInUtc()
    {
        Assert.Equal(
            "grimoire-2026-12-08.grimoirebackup",
            CollectionBackupFormat.FileName(new DateTime(2026, 12, 8, 23, 59, 59, DateTimeKind.Utc)));
        Assert.Throws<ArgumentException>(() => CollectionBackupFormat.FileName(new DateTime(2026, 12, 8, 23, 59, 59, DateTimeKind.Local)));
    }

    // Golden bytes (task 2.4)

    /// <summary>
    /// Every web state file is byte for byte what the web writer writes for its copies. Until
    /// the export writer lands (group 4), <see cref="WriteAsTheWebWriter"/> states the design's
    /// writer configuration; task 4.2 replaces it with <c>CollectionBackupExportWriter</c> and
    /// removes the skip.
    /// </summary>
    [Fact(Skip = "group 4")]
    public void EveryWebStateFileIsTheWebWritersExactBytes()
    {
        var states = Directory.GetFiles(PathOf("states"), "*.grimoirebackup")
            .Where(static path => !path.EndsWith(".ios.grimoirebackup", StringComparison.Ordinal))
            .Order(StringComparer.Ordinal)
            .ToList();
        Assert.Contains(states, static path => path.EndsWith("escapes.grimoirebackup", StringComparison.Ordinal));

        foreach (var path in states)
        {
            var bytes = File.ReadAllBytes(path);
            using var document = JsonDocument.Parse(bytes);
            var root = document.RootElement;
            Assert.Equal(CollectionBackupFormat.WebSource, root.GetProperty("source").GetString());

            var copies = root.GetProperty("copies").EnumerateArray().ToList();
            var ids = copies.Select(static copy => Guid.ParseExact(copy.GetProperty("id").GetString()!, "D")).ToList();
            Assert.Equal(ids.Order(CollectionBackupFormat.IdOrder), ids);

            var expected = WriteAsTheWebWriter(root.GetProperty("exported_at").GetString()!, copies);
            Assert.True(expected.AsSpan().SequenceEqual(bytes), $"{Path.GetFileName(path)} is not the web writer's bytes");
        }
    }

    private static byte[] WriteAsTheWebWriter(string exportedAt, List<JsonElement> copies)
    {
        var options = new JsonWriterOptions { Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping };
        using var stream = new MemoryStream();
        using (var writer = new Utf8JsonWriter(stream, options))
        {
            writer.WriteStartObject();
            writer.WriteString(CollectionBackupFormat.Members.Format, CollectionBackupFormat.FormatName);
            writer.WriteNumber(CollectionBackupFormat.Members.Version, CollectionBackupFormat.Version);
            writer.WriteString(CollectionBackupFormat.Members.ExportedAt, exportedAt);
            writer.WriteString(CollectionBackupFormat.Members.Source, CollectionBackupFormat.WebSource);
            writer.WriteStartArray(CollectionBackupFormat.Members.Copies);
            writer.Flush();
        }

        stream.WriteByte((byte)'\n');
        for (var index = 0; index < copies.Count; index++)
        {
            if (index > 0)
            {
                stream.Write(",\n"u8);
            }

            using var writer = new Utf8JsonWriter(stream, options);
            writer.WriteStartObject();
            foreach (var member in CollectionBackupFormat.CopyMembers)
            {
                var value = copies[index].GetProperty(member);
                if (value.ValueKind == JsonValueKind.Null)
                {
                    writer.WriteNull(member);
                }
                else
                {
                    writer.WriteString(member, value.GetString());
                }
            }

            writer.WriteEndObject();
        }

        if (copies.Count > 0)
        {
            stream.WriteByte((byte)'\n');
        }

        stream.Write("]}\n"u8);
        return stream.ToArray();
    }

    private static bool IsIdText(string value) =>
        Guid.TryParseExact(value, "D", out var id) && CollectionBackupFormat.IdText(id) == value;

    // The copies array's length, or 0 when the file has none.
    private static int CopiesLength(CollectionBackupCase item)
    {
        using var document = JsonDocument.Parse(item.FileBytes());
        return document.RootElement.ValueKind == JsonValueKind.Object &&
               document.RootElement.TryGetProperty(CollectionBackupFormat.Members.Copies, out var copies) &&
               copies.ValueKind == JsonValueKind.Array
            ? copies.GetArrayLength()
            : 0;
    }

    private static List<string> PropertyNames(JsonElement schema) =>
        [.. schema.GetProperty("properties").EnumerateObject().Select(static property => property.Name)];

    private static List<string> Strings(JsonElement array) =>
        [.. array.EnumerateArray().Select(static item => item.GetString()!)];

    private static int IndexOf(IReadOnlyList<string> list, string value)
    {
        for (var index = 0; index < list.Count; index++)
        {
            if (list[index] == value)
            {
                return index;
            }
        }

        return -1;
    }
}
