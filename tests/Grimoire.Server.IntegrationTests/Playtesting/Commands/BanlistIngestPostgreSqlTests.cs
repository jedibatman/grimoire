using Grimoire.Server.Features.Catalog.Contracts;
using Grimoire.Server.Features.Decks.Contracts;
using Grimoire.Server.Features.Playtesting.Internal.Commands;
using Grimoire.Server.Features.Playtesting.Internal.Persistence;
using Grimoire.Server.Infrastructure.Persistence;
using Grimoire.Server.IntegrationTests.Persistence;
using Microsoft.Extensions.DependencyInjection;
using static Grimoire.Server.IntegrationTests.Playtesting.Commands.PlaytestCommandsTestSupport;
using static Grimoire.Server.IntegrationTests.Playtesting.Persistence.PlaytestingPersistenceTestSupport;

namespace Grimoire.Server.IntegrationTests.Playtesting.Commands;

/// <summary>
/// <c>banlist-ingest</c> as the web role behind a verified marker, resolving names through the
/// real Catalog lookup: resolution (resolved, unresolved, ambiguous, category never resolved,
/// Unicode whitespace normalization), precomputed counts, the fingerprint inputs and defaults,
/// duplicates, path confinement, invalid files, the unavailable exit for each shape, the
/// insert-only grants, and its events.
/// </summary>
[Collection(PlaytestCommandsPostgreSqlTestGroup.Name)]
public sealed class BanlistIngestPostgreSqlTests(PostgreSqlFixture fixture)
{
    private static readonly Guid Flash = Guid.Parse("b1000000-0000-4000-8000-000000000001");
    private static readonly Guid Lutri = Guid.Parse("b1000000-0000-4000-8000-000000000002");
    private static readonly Guid EchoingOne = Guid.Parse("b1000000-0000-4000-8000-000000000003");
    private static readonly Guid EchoingTwo = Guid.Parse("b1000000-0000-4000-8000-000000000004");
    private static readonly Guid EclatWarden = Guid.Parse("b1000000-0000-4000-8000-000000000005");
    private static readonly Guid Conspiracy = Guid.Parse("b1000000-0000-4000-8000-000000000006");

    private const string MissingRelicEntries = """[{"sourceName": "Missing Relic", "restrictionKind": "banned"}]""";

    /// <summary>
    /// Resolvable, unknown, conditional, and category entries: one completed snapshot with
    /// precomputed counts (four entries, one unresolved), each entry with its resolution, the
    /// category entry never looked up, and the published Decks reader returning it.
    /// </summary>
    [Fact]
    public async Task ABanlistStoresResolvedUnresolvedCategoryAndConditionalEntries()
    {
        await ArrangeAsync();
        await using var host = await PlaytestCommandHost.CreateAsync(fixture, mode: RuntimeMode.BanlistIngest);
        host.WriteImport(
            "commander-banlist.json",
            """
            {
              "format": "commander",
              "sourceKind": "manual",
              "sourceUri": "fixture://commander-banlist",
              "sourceVersion": "synthetic-2026-04-17",
              "effectiveDate": "2026-04-17",
              "entries": [
                {"sourceName": "Flash", "restrictionKind": "banned"},
                {"sourceName": "Missing Relic", "restrictionKind": "banned"},
                {"sourceName": "Lutri, the Spellchaser", "restrictionKind": "companion_only", "conditionText": "Banned as companion."},
                {"sourceName": "Conspiracy cards", "restrictionKind": "category", "category": "conspiracy"}
              ]
            }
            """);

        var run = await host.BanlistAsync("--file", "commander-banlist.json");

        Assert.Equal(PlaytestIngestExitCodes.Completed, run.ExitCode);
        Assert.Contains("4 entries, 1 unresolved, 0 ambiguous, 1 category", run.Output, StringComparison.Ordinal);
        var snapshot = Assert.Single(await RowsAsync(fixture, "SELECT *, effective_date::text AS effective_date_text FROM public.mtg_banlist_snapshots"));
        Assert.Equal("completed", snapshot["status"]);
        Assert.Equal("commander", snapshot["format"]);
        Assert.Equal("manual", snapshot["source_kind"]);
        Assert.Equal("fixture://commander-banlist", snapshot["source_uri"]);
        Assert.Equal("synthetic-2026-04-17", snapshot["source_version"]);
        Assert.Equal("2026-04-17", snapshot["effective_date_text"]);
        Assert.Equal(4, snapshot["entry_count"]);
        Assert.Equal(1, snapshot["unresolved_entry_count"]);
        Assert.Matches("^[0-9a-f]{64}$", (string)snapshot["source_sha256"]!);
        Assert.Null(snapshot["error_summary"]);

        var entries = (await RowsAsync(fixture, "SELECT * FROM public.mtg_banlist_entries"))
            .ToDictionary(static entry => (string)entry["source_name"]!, StringComparer.Ordinal);
        Assert.All(entries.Values, entry => Assert.Equal(snapshot["id"], entry["banlist_snapshot_id"]));
        Assert.All(entries.Values, static entry => Assert.Equal("commander", entry["format"]));
        AssertResolution(entries["Flash"], "resolved", Flash, "flash");
        Assert.Null(entries["Flash"]["resolution_notes"]);
        AssertResolution(entries["Missing Relic"], "unresolved", null, "missing relic");
        Assert.Equal("No local Oracle card matched.", entries["Missing Relic"]["resolution_notes"]);
        AssertResolution(entries["Lutri, the Spellchaser"], "resolved", Lutri, "lutri, the spellchaser");
        Assert.Equal("companion_only", entries["Lutri, the Spellchaser"]["restriction_kind"]);
        Assert.Equal("Banned as companion.", entries["Lutri, the Spellchaser"]["condition_text"]);
        AssertResolution(entries["Conspiracy cards"], "category", null, "conspiracy cards");
        Assert.Equal("conspiracy", entries["Conspiracy cards"]["category"]);
        Assert.Equal("category", entries["Conspiracy cards"]["restriction_kind"]);
        Assert.Equal("Category entry does not resolve to one card.", entries["Conspiracy cards"]["resolution_notes"]);

        var lookup = Assert.Single(host.Names.Calls);
        Assert.Equal(["flash", "lutri, the spellchaser", "missing relic"], lookup.Order(StringComparer.Ordinal));

        var latest = await LatestAsync(host);
        Assert.Equal((Guid)snapshot["id"]!, latest.Id);
        Assert.Equal(4, latest.EntryCount);
        Assert.Equal(1, latest.UnresolvedEntryCount);
        Assert.Equal(4, latest.Entries.Count);
    }

    /// <summary>A name two Oracle cards share is ambiguous, resolves to no card, and counts as unresolved.</summary>
    [Fact]
    public async Task ANameTwoCardsShareIsAmbiguous()
    {
        await ArrangeAsync();
        await using var host = await PlaytestCommandHost.CreateAsync(fixture, mode: RuntimeMode.BanlistIngest);
        host.WriteImport(
            "ambiguous.json",
            """
            {"format": "commander", "sourceUri": "fixture://ambiguous", "sourceVersion": "synthetic-ambiguous",
             "entries": [{"sourceName": "Echoing Test", "restrictionKind": "banned"}]}
            """);

        var run = await host.BanlistAsync("--file", "ambiguous.json");

        Assert.Equal(PlaytestIngestExitCodes.Completed, run.ExitCode);
        var entry = Assert.Single(await RowsAsync(fixture, "SELECT * FROM public.mtg_banlist_entries"));
        AssertResolution(entry, "ambiguous", null, "echoing test");
        Assert.Equal("Multiple local Oracle cards matched.", entry["resolution_notes"]);
        Assert.Equal(1, Assert.Single(await RowsAsync(fixture, "SELECT unresolved_entry_count FROM public.mtg_banlist_snapshots"))["unresolved_entry_count"]);
    }

    /// <summary>
    /// Names are trimmed, case-folded, and have each run of Unicode whitespace collapsed to one
    /// space before resolution; the source name is stored as supplied.
    /// </summary>
    [Fact]
    public async Task NamesAreNormalizedBeforeResolution()
    {
        await ArrangeAsync();
        await using var host = await PlaytestCommandHost.CreateAsync(fixture, mode: RuntimeMode.BanlistIngest);
        host.WriteImport(
            "normalized.json",
            """
            {"format": "commander", "entries": [
              {"sourceName": "\u2003 FLASH\u00a0"},
              {"sourceName": "\u00c9CLAT \t\u3000\u2009 Warden"},
              {"sourceName": "Lutri,\n the   SPELLCHASER"}
            ]}
            """);

        var run = await host.BanlistAsync("--file", "normalized.json");

        Assert.Equal(PlaytestIngestExitCodes.Completed, run.ExitCode);
        var entries = (await RowsAsync(fixture, "SELECT * FROM public.mtg_banlist_entries")).ToDictionary(
            static entry => (string)entry["normalized_name"]!,
            StringComparer.Ordinal);
        AssertResolution(entries["flash"], "resolved", Flash, "flash");
        Assert.Equal("\u2003 FLASH\u00a0", entries["flash"]["source_name"]);
        AssertResolution(entries["\u00e9clat warden"], "resolved", EclatWarden, "\u00e9clat warden");
        AssertResolution(entries["lutri, the spellchaser"], "resolved", Lutri, "lutri, the spellchaser");
        Assert.All(entries.Values, static entry => Assert.Equal("banned", entry["restriction_kind"]));
    }

    /// <summary>
    /// A category restriction is never resolved, even when its name matches a card, and is never
    /// looked up; a file of category entries alone reads no catalog name.
    /// </summary>
    [Fact]
    public async Task ACategoryEntryIsNeverLookedUp()
    {
        await ArrangeAsync();
        await using var host = await PlaytestCommandHost.CreateAsync(fixture, mode: RuntimeMode.BanlistIngest);
        host.WriteImport(
            "category.json",
            """
            {"format": "commander", "sourceVersion": "with-card", "entries": [
              {"sourceName": "Conspiracy", "restrictionKind": "category", "category": "conspiracy"},
              {"sourceName": "Flash"}
            ]}
            """);
        host.WriteImport(
            "category-only.json",
            """
            {"format": "commander", "sourceVersion": "category-only", "entries": [
              {"sourceName": "Conspiracy", "restrictionKind": "category", "category": "conspiracy"}
            ]}
            """);

        Assert.Equal(PlaytestIngestExitCodes.Completed, (await host.BanlistAsync("--file", "category.json")).ExitCode);
        Assert.Equal(["flash"], Assert.Single(host.Names.Calls));
        Assert.Equal(PlaytestIngestExitCodes.Completed, (await host.BanlistAsync("--file", "category-only.json")).ExitCode);
        Assert.Single(host.Names.Calls);

        var categories = await RowsAsync(fixture, "SELECT * FROM public.mtg_banlist_entries WHERE source_name = 'Conspiracy'");
        Assert.Equal(2, categories.Count);
        Assert.All(categories, static entry => AssertResolution(entry, "category", null, "conspiracy"));
        Assert.All(
            await RowsAsync(fixture, "SELECT unresolved_entry_count FROM public.mtg_banlist_snapshots"),
            static row => Assert.Equal(0, row["unresolved_entry_count"]));
    }

    /// <summary>
    /// Identical entries under another source version and date are a new snapshot with a new
    /// fingerprint, and the newer one is the latest the Decks reader returns.
    /// </summary>
    [Fact]
    public async Task IdenticalEntriesAreVersionedBySourceVersionAndDate()
    {
        await ArrangeAsync();
        await using var host = await PlaytestCommandHost.CreateAsync(fixture, mode: RuntimeMode.BanlistIngest);
        host.WriteImport("older.json", Snapshot("\"sourceVersion\": \"2026-04-17\", \"effectiveDate\": \"2026-04-17\", \"sourceBody\": \"same source\""));
        host.WriteImport("newer.json", Snapshot("\"sourceVersion\": \"2026-05-01\", \"effectiveDate\": \"2026-05-01\", \"sourceBody\": \"same source\""));

        Assert.Equal(PlaytestIngestExitCodes.Completed, (await host.BanlistAsync("--file", "older.json")).ExitCode);
        Assert.Equal(PlaytestIngestExitCodes.Completed, (await host.BanlistAsync("--file", "newer.json")).ExitCode);

        var snapshots = (await RowsAsync(fixture, "SELECT id, source_version, source_sha256 FROM public.mtg_banlist_snapshots"))
            .ToDictionary(static row => (string)row["source_version"]!, StringComparer.Ordinal);
        Assert.NotEqual(snapshots["2026-04-17"]["source_sha256"], snapshots["2026-05-01"]["source_sha256"]);
        Assert.Equal((Guid)snapshots["2026-05-01"]["id"]!, (await LatestAsync(host)).Id);
    }

    /// <summary>A dated snapshot is the latest over an undated one ingested earlier.</summary>
    [Fact]
    public async Task TheLatestSnapshotPrefersDatedOverUndated()
    {
        await ArrangeAsync();
        await using var host = await PlaytestCommandHost.CreateAsync(fixture, mode: RuntimeMode.BanlistIngest);
        host.WriteImport("undated.json", Snapshot("\"sourceUri\": \"fixture://undated\", \"sourceVersion\": \"undated\""));
        host.WriteImport("dated.json", Snapshot("\"sourceUri\": \"fixture://dated\", \"sourceVersion\": \"dated\", \"effectiveDate\": \"2026-04-17\""));

        Assert.Equal(PlaytestIngestExitCodes.Completed, (await host.BanlistAsync("--file", "undated.json")).ExitCode);
        Assert.Equal(PlaytestIngestExitCodes.Completed, (await host.BanlistAsync("--file", "dated.json")).ExitCode);

        Assert.Equal("dated", (await LatestAsync(host)).SourceVersion);
    }

    /// <summary>
    /// A caller cannot supply the digest: a <c>sourceSha256</c> member is not part of the
    /// format, so the file is refused and the fingerprint is always computed.
    /// </summary>
    [Fact]
    public async Task ACallerSuppliedDigestIsRefused()
    {
        await ArrangeAsync();
        await using var host = await PlaytestCommandHost.CreateAsync(fixture, mode: RuntimeMode.BanlistIngest);
        host.WriteImport("digest.json", Snapshot("\"sourceVersion\": \"2026-04-17\", \"sourceSha256\": \"caller-supplied-same-digest\""));

        var run = await host.BanlistAsync("--file", "digest.json");

        Assert.Equal(PlaytestIngestExitCodes.Invalid, run.ExitCode);
        Assert.Equal(new long[] { 0, 0, 0, 0, 0 }, await CountsAsync(fixture));
    }

    /// <summary>
    /// With every optional member absent: the source kind and URI are <c>manual</c>, the stored
    /// version is the fingerprint, the restriction is <c>banned</c>, there is no date, and the
    /// fingerprint is the SHA-256 of the canonical JSON of an empty version, null date, null
    /// body, and the entries as supplied.
    /// </summary>
    [Fact]
    public async Task DefaultsApplyWhenOptionalMembersAreAbsent()
    {
        await ArrangeAsync();
        await using var host = await PlaytestCommandHost.CreateAsync(fixture, mode: RuntimeMode.BanlistIngest);
        host.WriteImport("defaults.json", """{"format": "commander", "entries": [{"sourceName": "Flash"}]}""");

        var run = await host.BanlistAsync("--file", "defaults.json");

        Assert.Equal(PlaytestIngestExitCodes.Completed, run.ExitCode);
        var expected = Sha256("""{"effective_date":null,"entries":[{"sourceName":"Flash"}],"source_body":null,"source_version":""}""");
        var snapshot = Assert.Single(await RowsAsync(fixture, "SELECT * FROM public.mtg_banlist_snapshots"));
        Assert.Equal(expected, snapshot["source_sha256"]);
        Assert.Equal(expected, snapshot["source_version"]);
        Assert.Equal("manual", snapshot["source_kind"]);
        Assert.Equal("manual", snapshot["source_uri"]);
        Assert.Null(snapshot["effective_date"]);
        var entry = Assert.Single(await RowsAsync(fixture, "SELECT * FROM public.mtg_banlist_entries"));
        Assert.Equal("banned", entry["restriction_kind"]);
        Assert.Null(entry["condition_text"]);
        Assert.Null(entry["category"]);
    }

    /// <summary>The same file twice is refused with exit <c>2</c> and no new row.</summary>
    [Fact]
    public async Task TheSameFileTwiceIsADuplicate()
    {
        await ArrangeAsync();
        await using var host = await PlaytestCommandHost.CreateAsync(fixture, mode: RuntimeMode.BanlistIngest);
        host.WriteImport("banlist.json", Snapshot("\"sourceVersion\": \"v1\""));
        Assert.Equal(PlaytestIngestExitCodes.Completed, (await host.BanlistAsync("--file", "banlist.json")).ExitCode);
        var counts = await CountsAsync(fixture);

        var run = await host.BanlistAsync("--file", "banlist.json");

        Assert.Equal(PlaytestIngestExitCodes.Invalid, run.ExitCode);
        Assert.Contains("already ingested", run.ErrorOutput, StringComparison.Ordinal);
        Assert.Equal(counts, await CountsAsync(fixture));
        Assert.Equal("duplicate", Assert.Single(Events(host.Logs, 2184)).Properties["reason"]);
    }

    /// <summary>
    /// Only the source URI, only the source kind, or only the member order and escape spelling
    /// differ: the fingerprint is the same, so each is a duplicate with exit <c>2</c> and no row.
    /// </summary>
    [Fact]
    public async Task ChangingOnlyTheUriKindOrSpellingKeepsTheFingerprint()
    {
        await ArrangeAsync();
        await using var host = await PlaytestCommandHost.CreateAsync(fixture, mode: RuntimeMode.BanlistIngest);
        host.WriteImport(
            "base.json",
            """
            {"format": "commander", "sourceKind": "manual", "sourceUri": "fixture://one", "sourceVersion": "v1",
             "effectiveDate": "2026-04-17", "sourceBody": "body", "entries": [{"sourceName": "Flash", "restrictionKind": "banned"}]}
            """);
        host.WriteImport(
            "uri.json",
            """
            {"format": "commander", "sourceKind": "manual", "sourceUri": "fixture://two", "sourceVersion": "v1",
             "effectiveDate": "2026-04-17", "sourceBody": "body", "entries": [{"sourceName": "Flash", "restrictionKind": "banned"}]}
            """);
        host.WriteImport(
            "kind.json",
            """
            {"format": "commander", "sourceKind": "url", "sourceUri": "https://banlist.example.test/", "sourceVersion": "v1",
             "effectiveDate": "2026-04-17", "sourceBody": "body", "entries": [{"sourceName": "Flash", "restrictionKind": "banned"}]}
            """);
        host.WriteImport(
            "spelling.json",
            """
            {"entries": [{"restrictionKind": "banned", "sourceName": "Flash"}], "sourceBody": "body",
             "effectiveDate": "2026-04-17", "sourceVersion": "v1", "format": "commander"}
            """);
        Assert.Equal(PlaytestIngestExitCodes.Completed, (await host.BanlistAsync("--file", "base.json")).ExitCode);
        var counts = await CountsAsync(fixture);

        foreach (var name in new[] { "uri.json", "kind.json", "spelling.json" })
        {
            Assert.Equal(PlaytestIngestExitCodes.Invalid, (await host.BanlistAsync("--file", name)).ExitCode);
        }

        Assert.Equal(counts, await CountsAsync(fixture));
    }

    public static TheoryData<string> FingerprintChanges() =>
        ["version", "date", "no-date", "body", "no-body", "entry-order", "entry-added", "entry-text", "restriction-spelled-out"];

    /// <summary>
    /// Each fingerprint input changes it: the version, the date, the body, and the entries as
    /// supplied, including their order and a default spelled out; each is a new snapshot.
    /// </summary>
    [Theory]
    [MemberData(nameof(FingerprintChanges))]
    public async Task EachFingerprintInputChangesIt(string change)
    {
        await ArrangeAsync();
        await using var host = await PlaytestCommandHost.CreateAsync(fixture, mode: RuntimeMode.BanlistIngest);
        const string entries = """[{"sourceName": "Flash"}, {"sourceName": "Missing Relic"}]""";
        host.WriteImport("base.json", Members("v1", "\"2026-04-17\"", "\"body\"", entries));
        host.WriteImport("changed.json", change switch
        {
            "version" => Members("v2", "\"2026-04-17\"", "\"body\"", entries),
            "date" => Members("v1", "\"2026-04-18\"", "\"body\"", entries),
            "no-date" => Members("v1", "null", "\"body\"", entries),
            "body" => Members("v1", "\"2026-04-17\"", "\"other body\"", entries),
            "no-body" => Members("v1", "\"2026-04-17\"", "null", entries),
            "entry-order" => Members("v1", "\"2026-04-17\"", "\"body\"", """[{"sourceName": "Missing Relic"}, {"sourceName": "Flash"}]"""),
            "entry-added" => Members("v1", "\"2026-04-17\"", "\"body\"", """[{"sourceName": "Flash"}, {"sourceName": "Missing Relic"}, {"sourceName": "Lutri, the Spellchaser"}]"""),
            "entry-text" => Members("v1", "\"2026-04-17\"", "\"body\"", """[{"sourceName": "Flash", "conditionText": "As a companion."}, {"sourceName": "Missing Relic"}]"""),
            _ => Members("v1", "\"2026-04-17\"", "\"body\"", """[{"sourceName": "Flash", "restrictionKind": "banned"}, {"sourceName": "Missing Relic"}]""")
        });

        Assert.Equal(PlaytestIngestExitCodes.Completed, (await host.BanlistAsync("--file", "base.json")).ExitCode);
        Assert.Equal(PlaytestIngestExitCodes.Completed, (await host.BanlistAsync("--file", "changed.json")).ExitCode);

        var fingerprints = (await RowsAsync(fixture, "SELECT source_sha256 FROM public.mtg_banlist_snapshots")).Select(static row => row["source_sha256"]);
        Assert.Equal(2, fingerprints.Distinct().Count());

        static string Members(string version, string date, string body, string entryList) =>
            $$"""{"format": "commander", "sourceVersion": "{{version}}", "effectiveDate": {{date}}, "sourceBody": {{body}}, "entries": {{entryList}}}""";
    }

    /// <summary>
    /// The format is not a fingerprint input: the same inputs under another format share the
    /// fingerprint and are stored, because a duplicate is the format and fingerprint together.
    /// </summary>
    [Fact]
    public async Task TheSameInputsInAnotherFormatAreStoredWithTheSameFingerprint()
    {
        await ArrangeAsync();
        await using var host = await PlaytestCommandHost.CreateAsync(fixture, mode: RuntimeMode.BanlistIngest);
        host.WriteImport("commander.json", Snapshot("\"sourceVersion\": \"v1\""));
        host.WriteImport("brawl.json", Snapshot("\"sourceVersion\": \"v1\"", format: "brawl"));

        Assert.Equal(PlaytestIngestExitCodes.Completed, (await host.BanlistAsync("--file", "commander.json")).ExitCode);
        Assert.Equal(PlaytestIngestExitCodes.Completed, (await host.BanlistAsync("--file", "brawl.json")).ExitCode);

        var rows = await RowsAsync(fixture, "SELECT format, source_sha256 FROM public.mtg_banlist_snapshots ORDER BY format");
        Assert.Equal(["brawl", "commander"], rows.Select(static row => row["format"]));
        Assert.Single(rows.Select(static row => row["source_sha256"]).Distinct());
    }

    public static TheoryData<string, string> InvalidFiles() => new()
    {
        { "not-json", "{" },
        { "not-an-object", "[]" },
        { "missing-format", """{"entries": []}""" },
        { "blank-format", """{"format": "  ", "entries": []}""" },
        { "long-format", $$"""{"format": "{{new string('f', 256)}}", "entries": []}""" },
        { "unknown-member", """{"format": "commander", "entries": [], "schema": "secret-value"}""" },
        { "repeated-member", """{"format": "commander", "format": "secret-format", "entries": []}""" },
        { "missing-entries", """{"format": "commander"}""" },
        { "entries-not-an-array", """{"format": "commander", "entries": {"sourceName": "Flash"}}""" },
        { "entry-not-an-object", """{"format": "commander", "entries": ["Flash"]}""" },
        { "unknown-entry-member", """{"format": "commander", "entries": [{"sourceName": "Flash", "oracleId": "secret-value"}]}""" },
        { "missing-source-name", """{"format": "commander", "entries": [{"restrictionKind": "banned"}]}""" },
        { "blank-source-name", """{"format": "commander", "entries": [{"sourceName": " \u00a0\u2003 "}]}""" },
        { "number-source-name", """{"format": "commander", "entries": [{"sourceName": 7}]}""" },
        { "nul-source-name", """{"format": "commander", "entries": [{"sourceName": "Fl\u0000ash"}]}""" },
        { "lone-surrogate", """{"format": "commander", "entries": [{"sourceName": "Fl\ud800ash"}]}""" },
        { "unknown-restriction", """{"format": "commander", "entries": [{"sourceName": "Flash", "restrictionKind": "secret-kind"}]}""" },
        { "unknown-source-kind", """{"format": "commander", "sourceKind": "secret-kind", "entries": []}""" },
        { "bad-date", """{"format": "commander", "effectiveDate": "17/04/2026", "entries": []}""" },
        { "comment", """{"format": "commander", /* secret */ "entries": []}""" }
    };

    /// <summary>
    /// A file that is not a valid <c>banlist-snapshot-v1</c> document exits <c>2</c>, looks up
    /// no name, writes nothing, and the message repeats no value from it.
    /// </summary>
    [Theory]
    [MemberData(nameof(InvalidFiles))]
    public async Task AnInvalidFileIsRefused(string invalid, string json)
    {
        await ArrangeAsync();
        await using var host = await PlaytestCommandHost.CreateAsync(fixture, mode: RuntimeMode.BanlistIngest);
        host.WriteImport("invalid.json", json);

        var run = await host.BanlistAsync("--file", "invalid.json");

        Assert.Equal(PlaytestIngestExitCodes.Invalid, run.ExitCode);
        Assert.StartsWith(BanlistIngestArguments.Command, run.ErrorOutput, StringComparison.Ordinal);
        Assert.DoesNotContain("secret", run.ErrorOutput, StringComparison.Ordinal);
        Assert.DoesNotContain("Flash", run.ErrorOutput, StringComparison.Ordinal);
        Assert.Empty(host.Names.Calls);
        Assert.Equal(new long[] { 0, 0, 0, 0, 0 }, await CountsAsync(fixture));
        Assert.True(invalid.Length > 0);
        Assert.Equal("invalid_input", Assert.Single(Events(host.Logs, 2184)).Properties["reason"]);
    }

    /// <summary>A name outside the import directory, or one that is not a file, exits <c>2</c> and writes nothing.</summary>
    [Theory]
    [InlineData("../banlist.json")]
    [InlineData("/etc/hosts")]
    [InlineData("absent.json")]
    [InlineData(".")]
    public async Task AFileOutsideTheImportDirectoryIsRefused(string name)
    {
        await ArrangeAsync();
        await using var host = await PlaytestCommandHost.CreateAsync(fixture, mode: RuntimeMode.BanlistIngest);
        File.WriteAllText(Path.Join(host.ImportDirectory.Parent!.FullName, "banlist.json"), Snapshot("\"sourceVersion\": \"v1\""));
        try
        {
            var run = await host.BanlistAsync("--file", name);

            Assert.Equal(PlaytestIngestExitCodes.Invalid, run.ExitCode);
            Assert.Empty(host.Names.Calls);
            Assert.Equal(new long[] { 0, 0, 0, 0, 0 }, await CountsAsync(fixture));
            Assert.Equal("path_refused", Assert.Single(Events(host.Logs, 2184)).Properties["reason"]);
        }
        finally
        {
            File.Delete(Path.Join(host.ImportDirectory.Parent!.FullName, "banlist.json"));
        }
    }

    /// <summary>
    /// A file the command cannot open (no permission) exits <c>2</c> with a refusal that names
    /// no file, looks up no name, and writes nothing.
    /// </summary>
    [Fact]
    public async Task AnUnreadableFileIsRefused()
    {
        await ArrangeAsync();
        await using var host = await PlaytestCommandHost.CreateAsync(fixture, mode: RuntimeMode.BanlistIngest);
        MakeUnreadable(host.WriteImport("secret-unreadable-banlist.json", Snapshot("\"sourceVersion\": \"v1\"")));

        var run = await host.BanlistAsync("--file", "secret-unreadable-banlist.json");

        Assert.Equal(PlaytestIngestExitCodes.Invalid, run.ExitCode);
        Assert.Contains("could not be read", run.ErrorOutput, StringComparison.Ordinal);
        Assert.DoesNotContain("secret", run.AllText, StringComparison.Ordinal);
        Assert.Empty(host.Names.Calls);
        Assert.Equal(new long[] { 0, 0, 0, 0, 0 }, await CountsAsync(fixture));
        Assert.Equal("path_refused", Assert.Single(Events(host.Logs, 2184)).Properties["reason"]);
    }

    public static TheoryData<string, string?> UnavailableShapes() => new()
    {
        { "marker", null },
        { RulesShape.ShapeName, null },
        { RulesShape.ShapeName, "v2" },
        { "decks", null },
        { "decks", "v2" },
        { CatalogShapeVersion.ShapeName, null },
        { CatalogShapeVersion.ShapeName, "v0" }
    };

    /// <summary>
    /// Without a verified marker, or with the <c>rules</c>, <c>decks</c>, or <c>catalog</c> row
    /// missing or at another version, the command exits <c>3</c>, reads no catalog name, and
    /// writes no banlist row.
    /// </summary>
    [Theory]
    [MemberData(nameof(UnavailableShapes))]
    public async Task BanlistIngestIsUnavailableWithoutEveryShape(string shape, string? version)
    {
        await ArrangeAsync();
        if (shape != "marker")
        {
            await SetShapeRowAsync(fixture, shape, version, Cancellation);
        }

        await using var host = await PlaytestCommandHost.CreateAsync(fixture, mode: RuntimeMode.BanlistIngest, guarded: shape != "marker");
        host.WriteImport("banlist.json", Snapshot("\"sourceVersion\": \"v1\""));

        var run = await host.BanlistAsync("--file", "banlist.json");

        Assert.Equal(PlaytestIngestExitCodes.Unavailable, run.ExitCode);
        Assert.Contains("no banlist row was written", run.ErrorOutput, StringComparison.Ordinal);
        Assert.Empty(host.Names.Calls);
        Assert.Equal(new long[] { 0, 0, 0, 0, 0 }, await CountsAsync(fixture));
        Assert.Equal("unavailable", Assert.Single(Events(host.Logs, 2184)).Properties["reason"]);
    }

    /// <summary>
    /// The web role that ran the ingest may read and insert banlist rows but never update or
    /// delete them: the database refuses both on either table.
    /// </summary>
    [Fact]
    public async Task TheWebRoleOnlyReadsAndInsertsBanlistRows()
    {
        await ArrangeAsync();
        await using var host = await PlaytestCommandHost.CreateAsync(fixture, mode: RuntimeMode.BanlistIngest);
        host.WriteImport("banlist.json", Snapshot("\"sourceVersion\": \"v1\""));
        Assert.Equal(PlaytestIngestExitCodes.Completed, (await host.BanlistAsync("--file", "banlist.json")).ExitCode);

        Assert.Null(await WebRoleSqlStateAsync(fixture, "SELECT count(*) FROM public.mtg_banlist_entries"));
        foreach (var sql in new[]
                 {
                     "UPDATE public.mtg_banlist_snapshots SET entry_count = 0",
                     "DELETE FROM public.mtg_banlist_snapshots",
                     "UPDATE public.mtg_banlist_entries SET resolution_status = 'unresolved'",
                     "DELETE FROM public.mtg_banlist_entries"
                 })
        {
            Assert.Equal("42501", await WebRoleSqlStateAsync(fixture, sql));
        }
    }

    private static readonly string[][] UsageErrorArguments =
    [
        [],
        ["--file"],
        ["--file", "secret-one.json", "--file", "secret-two.json"],
        ["--url", "https://secret.example.test/banlist.json"],
        ["--file", "secret-one.json", "secret-positional"]
    ];

    public static TheoryData<string[]> UsageErrors()
    {
        TheoryData<string[]> data = new();
        foreach (var arguments in UsageErrorArguments)
        {
            data.Add(arguments);
        }

        return data;
    }

    /// <summary>A usage error exits <c>2</c> before anything is read, naming the command and never a value.</summary>
    [Theory]
    [MemberData(nameof(UsageErrors))]
    public async Task AUsageErrorExitsTwoAndNamesNoValue(string[] arguments)
    {
        await ArrangeAsync();
        await using var host = await PlaytestCommandHost.CreateAsync(fixture, mode: RuntimeMode.BanlistIngest);

        var run = await host.BanlistAsync(arguments);

        Assert.Equal(PlaytestIngestExitCodes.Invalid, run.ExitCode);
        Assert.StartsWith(BanlistIngestArguments.Command, run.ErrorOutput, StringComparison.Ordinal);
        Assert.DoesNotContain("secret", run.ErrorOutput, StringComparison.Ordinal);
        Assert.Empty(host.Names.Calls);
    }

    /// <summary>
    /// A stored snapshot fires its event with the counts by resolution, refusals fire theirs
    /// with the reason, and nothing captured (any log category, the output, or the error
    /// output) carries a card name, the URI, the version, the body, or the file name.
    /// </summary>
    [Fact]
    public async Task EventsCarryCountsAndNoCardNameUriOrPath()
    {
        await ArrangeAsync();
        await using var host = await PlaytestCommandHost.CreateAsync(fixture, mode: RuntimeMode.BanlistIngest);
        host.WriteImport(
            "sentinel-banlist-file.json",
            """
            {"format": "commander", "sourceKind": "url", "sourceUri": "https://sentinel-banlist-host.example.test/list?token=SentinelQuery",
             "sourceVersion": "sentinel-version-label", "sourceBody": "sentinel body text", "entries": [
              {"sourceName": "Flash"},
              {"sourceName": "Sentinel Unknown Card"},
              {"sourceName": "Echoing Test"},
              {"sourceName": "Sentinel Category Name", "restrictionKind": "category", "category": "sentinel-category"}
            ]}
            """);

        CommandRun[] runs =
        [
            await host.BanlistAsync("--file", "sentinel-banlist-file.json"),
            await host.BanlistAsync("--file", "sentinel-banlist-file.json"),
            await host.BanlistAsync("--file", "../sentinel-escape.json")
        ];

        Assert.Equal(
            [PlaytestIngestExitCodes.Completed, PlaytestIngestExitCodes.Invalid, PlaytestIngestExitCodes.Invalid],
            runs.Select(static run => run.ExitCode));
        var completed = Assert.Single(Events(host.Logs, 2183));
        Assert.Equal("completed", completed.Properties["outcome"]);
        Assert.Equal(4, completed.Properties["entryCount"]);
        Assert.Equal(1, completed.Properties["unresolvedCount"]);
        Assert.Equal(1, completed.Properties["ambiguousCount"]);
        Assert.Equal(1, completed.Properties["categoryCount"]);
        Assert.Equal(["duplicate", "path_refused"], Events(host.Logs, 2184).Select(static entry => entry.Properties["reason"]));
        AssertNothingCarries(
            host.Logs,
            runs,
            "Flash",
            "Sentinel Unknown Card",
            "Echoing Test",
            "Sentinel Category Name",
            "sentinel-category",
            "sentinel-banlist-host",
            "SentinelQuery",
            "sentinel-version-label",
            "sentinel body text",
            "sentinel-banlist-file",
            "sentinel-escape",
            Flash.ToString(),
            host.ImportDirectory.FullName);
    }

    /// <summary>A migrated database with the cards the banlist tests resolve against.</summary>
    private async Task ArrangeAsync()
    {
        await ResetAndMigrateAsync(fixture);
        await InsertOracleCardsAsync(
            fixture,
            (Flash, "Flash"),
            (Lutri, "Lutri, the Spellchaser"),
            (EchoingOne, "Echoing Test"),
            (EchoingTwo, "Echoing Test"),
            (EclatWarden, "\u00c9clat Warden"),
            (Conspiracy, "Conspiracy"));
    }

    private static string Snapshot(string members, string format = "commander") =>
        $$"""{"format": "{{format}}", {{members}}, "entries": {{MissingRelicEntries}}}""";

    private static void AssertResolution(
        IReadOnlyDictionary<string, object?> entry,
        string status,
        Guid? oracleCardId,
        string normalizedName)
    {
        Assert.Equal(status, entry["resolution_status"]);
        Assert.Equal(oracleCardId, (Guid?)entry["oracle_card_id"]);
        Assert.Equal(normalizedName, entry["normalized_name"]);
    }

    private static async Task<DeckCommanderBanlistSnapshot> LatestAsync(PlaytestCommandHost host)
    {
        var read = await host.Services.GetRequiredService<IDeckCommanderBanlistReader>().ReadLatestAsync("commander", Cancellation);
        return Assert.IsType<DecksResult<DeckCommanderBanlistSnapshot?>.Available>(read).Value!;
    }
}
