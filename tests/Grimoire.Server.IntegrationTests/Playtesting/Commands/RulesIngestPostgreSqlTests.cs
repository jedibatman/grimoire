using System.Net;
using System.Text;
using System.Text.Json;
using Grimoire.Server.Features.Catalog.Contracts;
using Grimoire.Server.Features.Playtesting.Internal.Commands;
using Grimoire.Server.Features.Playtesting.Internal.Persistence;
using Grimoire.Server.IntegrationTests.Persistence;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Time.Testing;
using Npgsql;
using static Grimoire.Server.IntegrationTests.Playtesting.Commands.PlaytestCommandsTestSupport;
using static Grimoire.Server.IntegrationTests.Playtesting.Persistence.PlaytestingPersistenceTestSupport;

namespace Grimoire.Server.IntegrationTests.Playtesting.Commands;

/// <summary>
/// <c>rules-ingest</c> as the web role behind a verified marker: file and offline HTTPS URL
/// sources, provenance and structural entries without rule bodies, rule text rows for a file
/// only, text filled in for a ruleset fetched by URL (once, even when two runs race), failed
/// provenance, the HTTPS-only, 30-second, and 10 MiB fetch limits, path confinement,
/// duplicates, re-ingest under a new parser version, the defaults, the unavailable exit
/// without the <c>rules</c> or <c>rules_text</c> shape, the insert-only grants, and its
/// events. Every source is synthetic, and no output or log carries its rule text.
/// </summary>
[Collection(PlaytestCommandsPostgreSqlTestGroup.Name)]
public sealed class RulesIngestPostgreSqlTests(PostgreSqlFixture fixture)
{
    private const string RulesUrl = "https://rules.example.test/MagicCompRules.txt";

    /// <summary>
    /// A synthetic edition with front matter, a table of contents, a continuation line, two
    /// examples after blank lines, and an end-of-file glossary after the last subrule.
    /// </summary>
    private const string TextFixture =
        """
        Synthetic Placeholder Rules

        Contents
        1. Game Concepts
        100. General
        5. Turn Structure
        Glossary

        1. Game Concepts

        100. General

        100.1. A synthetic placeholder rule body.
        A synthetic continuation line.

        Example: A synthetic placeholder example.

        Example: A second synthetic example.

        100.1a A synthetic placeholder subrule.

        5. Turn Structure

        500. Turn Steps

        500.1. Another synthetic placeholder rule.

        Glossary

        Placeholder Term
        A synthetic glossary sense.

        """;

    /// <summary>Rule text and examples of <see cref="TextFixture"/>, which no output or log may carry.</summary>
    private static readonly string[] TextFixtureText =
    [
        "A synthetic placeholder rule body",
        "A synthetic continuation line",
        "A synthetic placeholder example",
        "A second synthetic example",
        "A synthetic placeholder subrule",
        "Another synthetic placeholder rule",
        "A synthetic glossary sense"
    ];

    /// <summary>
    /// A rules file in the import directory stores one completed ruleset with the given version
    /// and date, its counts, the digest of the bytes, the structural entries in source order
    /// with no rule body, and one text row per entry; readiness then reads it as the latest
    /// ruleset, and nothing the command prints or logs carries rule text.
    /// </summary>
    [Fact]
    public async Task AFileStoresProvenanceStructuralEntriesAndOneTextRowPerEntry()
    {
        await ResetAndMigrateAsync(fixture);
        await using var host = await PlaytestCommandHost.CreateAsync(fixture);
        host.WriteImport("rules.txt", RulesFixture);

        var run = await host.RulesAsync(
            "--file", "rules.txt", "--rules-version", "synthetic-2026-04-17", "--effective-date", "2026-04-17");

        Assert.Equal(PlaytestIngestExitCodes.Completed, run.ExitCode);
        Assert.Contains("Stored completed ruleset", run.Output, StringComparison.Ordinal);
        Assert.Empty(run.ErrorOutput);
        var ruleset = Assert.Single(await RowsAsync(fixture, "SELECT *, effective_date::text AS effective_date_text FROM public.mtg_rulesets"));
        Assert.Equal("completed", ruleset["status"]);
        Assert.Equal("file", ruleset["source_kind"]);
        Assert.Equal("rules.txt", ruleset["source_uri"]);
        Assert.Equal("synthetic-2026-04-17", ruleset["rules_version"]);
        Assert.Equal("2026-04-17", ruleset["effective_date_text"]);
        Assert.Equal(5, ruleset["rule_count"]);
        Assert.Equal(2, ruleset["heading_count"]);
        Assert.Equal(Sha256(RulesFixture), ruleset["source_sha256"]);
        Assert.Equal("structural-v2", ruleset["parser_version"]);
        Assert.Null(ruleset["error_summary"]);

        var entries = await RowsAsync(fixture, "SELECT * FROM public.mtg_rule_entries ORDER BY order_index");
        Assert.Equal(["100", "100.1", "100.1a", "903", "903.1"], entries.Select(static entry => entry["number"]));
        Assert.Equal([null, "100", "100.1", null, "903"], entries.Select(static entry => entry["parent_number"]));
        Assert.Equal(["General", null, null, "Commander", null], entries.Select(static entry => entry["title"]));
        Assert.Equal([1, 2, 3, 1, 2], entries.Select(static entry => entry["depth"]));
        Assert.All(entries, entry => Assert.Equal(ruleset["id"], entry["ruleset_id"]));
        Assert.All(entries, static entry => Assert.Matches("^[0-9a-f]{64}$", (string)entry["entry_digest"]!));

        var everything = await fixture.ScalarAdminAsync<string>(
            "SELECT concat((SELECT string_agg(t::text, '|') FROM public.mtg_rulesets AS t), (SELECT string_agg(t::text, '|') FROM public.mtg_rule_entries AS t))",
            Cancellation);
        Assert.All(RuleBodies, body => Assert.DoesNotContain(body, everything, StringComparison.Ordinal));

        var texts = await TextRowsAsync();
        Assert.Equal(["100", "100.1", "100.1a", "903", "903.1"], texts.Select(static text => text.Number));
        Assert.Equal(
            [
                "General", "These synthetic rules exist only for tests.", "A synthetic subrule keeps hierarchy parseable.",
                "Commander", "A synthetic Commander rule keeps format coverage traceable."
            ],
            texts.Select(static text => text.Body));
        Assert.All(texts, static text => Assert.Empty(text.Examples));
        Assert.All(texts, text => Assert.Equal(ruleset["id"], text.RulesetId));
        var completed = Assert.Single(Events(host.Logs, 2180));
        Assert.Equal(("completed", 5), (completed.Properties["outcome"], completed.Properties["textRowCount"]));
        Assert.Contains("5 text rows", run.Output, StringComparison.Ordinal);
        AssertNothingCarries(host.Logs, [run], RuleBodies);

        var latest = Assert.IsType<PlaytestRulesetRead.Available>(
            await host.Services.GetRequiredService<IPlaytestRulesetReader>().ReadLatestCompletedAsync(Cancellation));
        Assert.Equal("synthetic-2026-04-17", latest.Latest?.RulesVersion);
    }

    /// <summary>
    /// The digest is always computed from the bytes received, and an absent rules version falls
    /// back to it; no argument can supply a digest.
    /// </summary>
    [Fact]
    public async Task TheDigestComesFromTheBytesAndTheVersionFallsBackToIt()
    {
        await ResetAndMigrateAsync(fixture);
        await using var host = await PlaytestCommandHost.CreateAsync(fixture);
        var bytes = Encoding.UTF8.GetPreamble().Concat(Encoding.UTF8.GetBytes(RulesFixture)).ToArray();
        host.WriteImport("rules.txt", bytes);

        var forged = await host.RulesAsync("--file", "rules.txt", "--source-sha256", new string('0', 64));
        Assert.Equal(PlaytestIngestExitCodes.Invalid, forged.ExitCode);
        Assert.Equal(new long[] { 0, 0, 0, 0, 0 }, await CountsAsync(fixture));

        var run = await host.RulesAsync("--file", "rules.txt");

        Assert.Equal(PlaytestIngestExitCodes.Completed, run.ExitCode);
        var ruleset = Assert.Single(await RowsAsync(fixture, "SELECT * FROM public.mtg_rulesets"));
        Assert.Equal(Sha256(bytes), ruleset["source_sha256"]);
        Assert.NotEqual(new string('0', 64), ruleset["source_sha256"]);
        Assert.Equal(Sha256(bytes), ruleset["rules_version"]);
        Assert.Null(ruleset["effective_date"]);

        // The byte order mark is not part of the first rule line.
        Assert.Equal(5, ruleset["rule_count"]);
    }

    /// <summary>An HTTPS URL is fetched once through the offline handler and stored as URL provenance.</summary>
    [Fact]
    public async Task AnHttpsUrlStoresUrlProvenanceThroughAnOfflineHandler()
    {
        await ResetAndMigrateAsync(fixture);
        var handler = new FakeRulesHandler { Body = Encoding.UTF8.GetBytes(RulesFixture) };
        await using var host = await PlaytestCommandHost.CreateAsync(fixture, handler: handler);

        var run = await host.RulesAsync("--url", RulesUrl, "--rules-version", "synthetic-url", "--effective-date", "2026-04-17");

        Assert.Equal(PlaytestIngestExitCodes.Completed, run.ExitCode);
        var request = Assert.Single(handler.Requests);
        Assert.Equal(HttpMethod.Get, request.Method);
        Assert.Equal(new Uri(RulesUrl), request.RequestUri);
        var ruleset = Assert.Single(await RowsAsync(fixture, "SELECT * FROM public.mtg_rulesets"));
        Assert.Equal("url", ruleset["source_kind"]);
        Assert.Equal(RulesUrl, ruleset["source_uri"]);
        Assert.Equal(5, ruleset["rule_count"]);
        Assert.Equal(Sha256(RulesFixture), ruleset["source_sha256"]);
        Assert.Equal(5L, await CountAsync(fixture, "mtg_rule_entries"));
        Assert.Equal(0L, await CountAsync(fixture, "mtg_rule_texts"));
        var completed = Assert.Single(Events(host.Logs, 2180));
        Assert.Equal(("completed", 0), (completed.Properties["outcome"], completed.Properties["textRowCount"]));
    }

    /// <summary>
    /// Through the real command, a synthetic edition stores each entry's text with its
    /// continuation line and its examples in order, skips the table of contents and the front
    /// matter, drops blank lines and every line after the last subrule, and stores one entry
    /// and one text row per number, from the rules body.
    /// </summary>
    [Fact]
    public async Task AFileStoresTextContinuationLinesAndExamplesFromTheRulesBody()
    {
        await ResetAndMigrateAsync(fixture);
        await using var host = await PlaytestCommandHost.CreateAsync(fixture);
        host.WriteImport("edition.txt", TextFixture);

        var run = await host.RulesAsync("--file", "edition.txt");

        Assert.Equal(PlaytestIngestExitCodes.Completed, run.ExitCode);
        var texts = await TextRowsAsync();
        Assert.Equal(["1", "100", "100.1", "100.1a", "5", "500", "500.1"], texts.Select(static text => text.Number));
        Assert.Equal(
            [
                "Game Concepts", "General", "A synthetic placeholder rule body.\nA synthetic continuation line.",
                "A synthetic placeholder subrule.", "Turn Structure", "Turn Steps", "Another synthetic placeholder rule."
            ],
            texts.Select(static text => text.Body));
        Assert.Equal(
            [[], [], ["Example: A synthetic placeholder example.", "Example: A second synthetic example."], [], [], [], []],
            texts.Select(static text => text.Examples));
        var entries = await RowsAsync(fixture, "SELECT number, order_index FROM public.mtg_rule_entries ORDER BY order_index");
        Assert.Equal(texts.Select(static text => text.Number), entries.Select(static entry => (string)entry["number"]!));
        Assert.Equal(8, entries[0]["order_index"]);
        var stored = await fixture.ScalarAdminAsync<string>(
            "SELECT coalesce(string_agg(body || examples::text, '|'), '') FROM public.mtg_rule_texts",
            Cancellation);
        Assert.DoesNotContain("glossary sense", stored, StringComparison.Ordinal);
        Assert.DoesNotContain("Placeholder Term", stored, StringComparison.Ordinal);
        Assert.DoesNotContain("Contents", stored, StringComparison.Ordinal);
        AssertNothingCarries(host.Logs, [run], TextFixtureText);
    }

    /// <summary>
    /// A ruleset fetched by URL stores no text; a later file of the same bytes adds one text
    /// row per entry to that ruleset, adds no ruleset or entry and changes none, logs
    /// <c>text_added</c>, and exits <c>0</c>. A third run of the same file is a duplicate.
    /// </summary>
    [Fact]
    public async Task AFileOfTheSameBytesFillsInTheTextOfAUrlRuleset()
    {
        await ResetAndMigrateAsync(fixture);
        var handler = new FakeRulesHandler { Body = Encoding.UTF8.GetBytes(TextFixture) };
        await using var host = await PlaytestCommandHost.CreateAsync(fixture, handler: handler);
        host.WriteImport("edition.txt", TextFixture);
        var fetched = await host.RulesAsync("--url", RulesUrl, "--rules-version", "synthetic-url");
        Assert.Equal(PlaytestIngestExitCodes.Completed, fetched.ExitCode);
        Assert.Equal(new long[] { 1, 7, 0, 0, 0 }, await CountsAsync(fixture));
        var rulesetRows = await RulesetRowsDigestAsync();

        var filled = await host.RulesAsync("--file", "edition.txt", "--rules-version", "another-label");

        Assert.Equal(PlaytestIngestExitCodes.Completed, filled.ExitCode);
        Assert.Contains("Added rule text to completed ruleset", filled.Output, StringComparison.Ordinal);
        Assert.Contains("7 text rows", filled.Output, StringComparison.Ordinal);
        Assert.Empty(filled.ErrorOutput);
        Assert.Equal(new long[] { 1, 7, 7, 0, 0 }, await CountsAsync(fixture));
        Assert.Equal(rulesetRows, await RulesetRowsDigestAsync());
        var ruleset = Assert.Single(await RowsAsync(fixture, "SELECT id, rules_version, source_kind FROM public.mtg_rulesets"));
        Assert.Equal(("synthetic-url", "url"), (ruleset["rules_version"], ruleset["source_kind"]));
        var texts = await TextRowsAsync();
        Assert.All(texts, text => Assert.Equal(ruleset["id"], text.RulesetId));
        Assert.Equal(["1", "100", "100.1", "100.1a", "5", "500", "500.1"], texts.Select(static text => text.Number));
        var events = Events(host.Logs, 2180);
        Assert.Equal(2, events.Count);
        Assert.Equal(
            ("text_added", "file", 7, 4, 7),
            (events[1].Properties["outcome"], events[1].Properties["sourceKind"], events[1].Properties["ruleCount"],
                events[1].Properties["headingCount"], events[1].Properties["textRowCount"]));

        var again = await host.RulesAsync("--file", "edition.txt");

        Assert.Equal(PlaytestIngestExitCodes.Invalid, again.ExitCode);
        Assert.Contains("already ingested", again.ErrorOutput, StringComparison.Ordinal);
        Assert.Equal(new long[] { 1, 7, 7, 0, 0 }, await CountsAsync(fixture));
        Assert.Equal("duplicate", Assert.Single(Events(host.Logs, 2182)).Properties["reason"]);
        AssertNothingCarries(host.Logs, [fetched, filled, again], TextFixtureText);
    }

    /// <summary>
    /// Only a file fills in text: a second fetch of the same bytes by URL, against a completed
    /// ruleset with no text rows, is a duplicate that adds no row and exits <c>2</c>.
    /// </summary>
    [Fact]
    public async Task ASecondUrlFetchOfTheSameBytesIsADuplicateAndAddsNoText()
    {
        await ResetAndMigrateAsync(fixture);
        var handler = new FakeRulesHandler { Body = Encoding.UTF8.GetBytes(TextFixture) };
        await using var host = await PlaytestCommandHost.CreateAsync(fixture, handler: handler);
        var fetched = await host.RulesAsync("--url", RulesUrl);
        Assert.Equal(PlaytestIngestExitCodes.Completed, fetched.ExitCode);
        Assert.Equal(new long[] { 1, 7, 0, 0, 0 }, await CountsAsync(fixture));
        var rulesetRows = await RulesetRowsDigestAsync();

        var again = await host.RulesAsync("--url", RulesUrl);

        Assert.Equal(PlaytestIngestExitCodes.Invalid, again.ExitCode);
        Assert.Contains("already ingested", again.ErrorOutput, StringComparison.Ordinal);
        Assert.Empty(again.Output);
        Assert.Equal(new long[] { 1, 7, 0, 0, 0 }, await CountsAsync(fixture));
        Assert.Equal(rulesetRows, await RulesetRowsDigestAsync());
        Assert.Single(Events(host.Logs, 2180));
        Assert.Equal("duplicate", Assert.Single(Events(host.Logs, 2182)).Properties["reason"]);
        AssertNothingCarries(host.Logs, [fetched, again], TextFixtureText);
    }

    /// <summary>
    /// Two file runs race to fill in the text of the same ruleset fetched by URL. A lock on the
    /// text table holds both after each has seen no text row, so both reach the insert; when
    /// it is released one adds the rows and exits <c>0</c>, and the other hits the unique
    /// <c>(ruleset_id, number)</c> index, exits <c>2</c> as a duplicate, and adds no row.
    /// </summary>
    [Fact]
    public async Task TwoConcurrentFillInsAddTheTextOnce()
    {
        await ResetAndMigrateAsync(fixture);
        var handler = new FakeRulesHandler { Body = Encoding.UTF8.GetBytes(TextFixture) };
        await using var host = await PlaytestCommandHost.CreateAsync(fixture, handler: handler);
        host.WriteImport("edition.txt", TextFixture);
        Assert.Equal(PlaytestIngestExitCodes.Completed, (await host.RulesAsync("--url", RulesUrl)).ExitCode);

        await using var holder = new NpgsqlConnection(fixture.AdminConnectionString);
        await holder.OpenAsync(Cancellation);
        await using var transaction = await holder.BeginTransactionAsync(Cancellation);
        await using (var lockTable = new NpgsqlCommand(
                         "LOCK TABLE public.mtg_rule_texts IN SHARE ROW EXCLUSIVE MODE",
                         holder,
                         transaction))
        {
            await lockTable.ExecuteNonQueryAsync(Cancellation);
        }

        var first = Task.Run(() => host.RulesAsync("--file", "edition.txt"), Cancellation);
        var second = Task.Run(() => host.RulesAsync("--file", "edition.txt"), Cancellation);
        await WaitForWaitingInsertsAsync(holder, transaction, 2);
        await transaction.CommitAsync(Cancellation);
        var runs = await Task.WhenAll(first, second).WaitAsync(TimeSpan.FromSeconds(60), Cancellation);

        Assert.Equal(
            [PlaytestIngestExitCodes.Completed, PlaytestIngestExitCodes.Invalid],
            runs.Select(static run => run.ExitCode).Order());
        Assert.Contains("already ingested", runs.Single(static run => run.ExitCode != 0).ErrorOutput, StringComparison.Ordinal);
        Assert.Equal(new long[] { 1, 7, 7, 0, 0 }, await CountsAsync(fixture));
        Assert.Equal("text_added", Events(host.Logs, 2180)[^1].Properties["outcome"]);
        Assert.Equal("duplicate", Assert.Single(Events(host.Logs, 2182)).Properties["reason"]);
        AssertNothingCarries(host.Logs, runs, TextFixtureText);
    }

    /// <summary>
    /// A file whose bytes match a ruleset stored under <c>structural-v1</c> is a new source for
    /// this parser: it stores a new completed ruleset under <c>structural-v2</c> with its text
    /// rows, which becomes the latest, and the earlier ruleset and its entry are unchanged.
    /// </summary>
    [Fact]
    public async Task ASourceStoredByThePreviousParserIsIngestedAgain()
    {
        await ResetAndMigrateAsync(fixture);
        await fixture.ExecuteMigratorAsync(
            $"""
            INSERT INTO public.mtg_rulesets (
                id, rules_version, source_kind, source_uri, source_sha256, parser_version, status,
                rule_count, heading_count, ingested_at, inserted_at, updated_at)
            VALUES ('{OlderRuleset}', 'synthetic-v1', 'file', 'rules.txt', '{Sha256(RulesFixture)}', 'structural-v1',
                'completed', 1, 1, '2026-11-01 10:00:00', '2026-11-01 10:00:00', '2026-11-01 10:00:00');
            INSERT INTO public.mtg_rule_entries (
                id, ruleset_id, number, parent_number, title, depth, order_index, entry_digest, inserted_at, updated_at)
            VALUES ('c2000000-0000-4000-8000-000000000001', '{OlderRuleset}', '100', NULL, 'General', 1, 0,
                repeat('d', 64), '2026-11-01 10:00:00', '2026-11-01 10:00:00');
            """,
            Cancellation);
        var older = await RulesetRowsDigestAsync();
        await using var host = await PlaytestCommandHost.CreateAsync(fixture);
        host.WriteImport("rules.txt", RulesFixture);

        var run = await host.RulesAsync("--file", "rules.txt", "--rules-version", "synthetic-v1");

        Assert.Equal(PlaytestIngestExitCodes.Completed, run.ExitCode);
        Assert.Equal(new long[] { 2, 6, 5, 0, 0 }, await CountsAsync(fixture));
        Assert.Equal(
            older,
            await fixture.ScalarAdminAsync<string>(
                $"""
                SELECT md5(concat_ws('|',
                    (SELECT string_agg(t::text, ',' ORDER BY t.id) FROM public.mtg_rulesets AS t WHERE t.id = '{OlderRuleset}'),
                    (SELECT string_agg(t::text, ',' ORDER BY t.id) FROM public.mtg_rule_entries AS t WHERE t.ruleset_id = '{OlderRuleset}')))
                """,
                Cancellation));
        Assert.Equal(
            0L,
            await fixture.ScalarAdminAsync<long>(
                $"SELECT count(*) FROM public.mtg_rule_texts WHERE ruleset_id = '{OlderRuleset}'",
                Cancellation));
        var latest = Assert.IsType<PlaytestRulesetRead.Available>(
            await host.Services.GetRequiredService<IPlaytestRulesetReader>().ReadLatestCompletedAsync(Cancellation)).Latest;
        Assert.Equal(("structural-v2", "synthetic-v1"), (latest?.ParserVersion, latest?.RulesVersion));
    }

    /// <summary>
    /// A source with no rule entry stores failed provenance with a bounded summary and no
    /// entries, exits <c>1</c>, and leaves readiness with no completed ruleset; a completed
    /// ruleset ingested earlier stays the latest.
    /// </summary>
    [Fact]
    public async Task ASourceWithoutRuleEntriesStoresFailedProvenanceAndExitsOne()
    {
        await ResetAndMigrateAsync(fixture);
        await using var host = await PlaytestCommandHost.CreateAsync(fixture);
        host.WriteImport("invalid.txt", "not a rules document");
        var reader = host.Services.GetRequiredService<IPlaytestRulesetReader>();

        var run = await host.RulesAsync("--file", "invalid.txt", "--rules-version", "invalid-rules");

        Assert.Equal(PlaytestIngestExitCodes.Failed, run.ExitCode);
        Assert.Contains("no rule entry", run.ErrorOutput, StringComparison.Ordinal);
        var failed = Assert.Single(await RowsAsync(fixture, "SELECT * FROM public.mtg_rulesets"));
        Assert.Equal("failed", failed["status"]);
        Assert.Equal("invalid-rules", failed["rules_version"]);
        Assert.Equal(0, failed["rule_count"]);
        Assert.Equal(0, failed["heading_count"]);
        Assert.Equal("no_rule_entries", failed["error_summary"]);
        Assert.Equal(0L, await CountAsync(fixture, "mtg_rule_entries"));
        Assert.Equal(0L, await CountAsync(fixture, "mtg_rule_texts"));
        Assert.Null(Assert.IsType<PlaytestRulesetRead.Available>(await reader.ReadLatestCompletedAsync(Cancellation)).Latest);

        host.WriteImport("rules.txt", RulesFixture);
        Assert.Equal(PlaytestIngestExitCodes.Completed, (await host.RulesAsync("--file", "rules.txt", "--rules-version", "good")).ExitCode);
        host.WriteImport("invalid-later.txt", "still not a rules document");
        Assert.Equal(PlaytestIngestExitCodes.Failed, (await host.RulesAsync("--file", "invalid-later.txt")).ExitCode);

        Assert.Equal(
            "good",
            Assert.IsType<PlaytestRulesetRead.Available>(await reader.ReadLatestCompletedAsync(Cancellation)).Latest?.RulesVersion);
    }

    /// <summary>
    /// The contents list of the comprehensive rules repeats each section's number before the
    /// rules themselves; the parser skips it, so each number is stored once, from its line in the
    /// rules body, at that line's order position.
    /// </summary>
    [Fact]
    public async Task TableOfContentsLinesYieldToTheRulesBody()
    {
        await ResetAndMigrateAsync(fixture);
        await using var host = await PlaytestCommandHost.CreateAsync(fixture);
        host.WriteImport("rules.txt", "Contents\n100. General\n903. Commander\n\n" + RulesFixture);

        var run = await host.RulesAsync("--file", "rules.txt");

        Assert.Equal(PlaytestIngestExitCodes.Completed, run.ExitCode);
        var entries = await RowsAsync(fixture, "SELECT number, order_index FROM public.mtg_rule_entries ORDER BY order_index");
        Assert.Equal(["100", "100.1", "100.1a", "903", "903.1"], entries.Select(static entry => entry["number"]));
        Assert.Equal([4, 5, 6, 7, 8], entries.Select(static entry => entry["order_index"]));
        Assert.Equal(5, Assert.Single(await RowsAsync(fixture, "SELECT rule_count FROM public.mtg_rulesets"))["rule_count"]);
    }

    /// <summary>
    /// An <c>http</c> URL, or an <c>https</c> URL that carries user information, is refused
    /// before any fetch: exit <c>2</c>, nothing written, and no credential echoed.
    /// </summary>
    [Theory]
    [InlineData("http://rules.example.test/MagicCompRules.txt", "insecure_url")]
    [InlineData("https://secret-user:secret-password@rules.example.test/MagicCompRules.txt", "invalid_input")]
    [InlineData("https://secret-user@rules.example.test/MagicCompRules.txt", "invalid_input")]
    public async Task AnUnacceptableUrlIsRefusedWithoutAFetch(string url, string reason)
    {
        await ResetAndMigrateAsync(fixture);
        var handler = new FakeRulesHandler { Body = Encoding.UTF8.GetBytes(RulesFixture) };
        await using var host = await PlaytestCommandHost.CreateAsync(fixture, handler: handler);

        var run = await host.RulesAsync("--url", url);

        Assert.Equal(PlaytestIngestExitCodes.Invalid, run.ExitCode);
        Assert.Contains(RulesIngestArguments.UrlOption, run.ErrorOutput, StringComparison.Ordinal);
        Assert.Empty(handler.Requests);
        Assert.Equal(new long[] { 0, 0, 0, 0, 0 }, await CountsAsync(fixture));
        Assert.Equal(reason, Assert.Single(Events(host.Logs, 2182)).Properties["reason"]);
        AssertNothingCarries(host.Logs, [run], "secret-user", "secret-password");
    }

    public static TheoryData<string> FetchFailures() =>
        ["declared-too-large", "streamed-too-large", "not-found", "connection-failed", "redirected-to-http"];

    /// <summary>
    /// A response past 10 MiB (declared, or undeclared and stopped as soon as it passes the
    /// limit), an unsuccessful status, a connection failure, or a redirect to plain HTTP exits
    /// <c>2</c> and writes nothing.
    /// </summary>
    [Theory]
    [MemberData(nameof(FetchFailures))]
    public async Task AFetchThatStopsWritesNothing(string failure)
    {
        await ResetAndMigrateAsync(fixture);
        var stream = new CountingStream(64L * 1024 * 1024);
        var handler = new FakeRulesHandler
        {
            Respond = (request, _) => failure switch
            {
                "declared-too-large" => Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
                {
                    Content = new ByteArrayContent(Encoding.UTF8.GetBytes(RulesFixture))
                    {
                        Headers = { ContentLength = PlaytestImportFiles.MaxBytes + 1L }
                    },
                    RequestMessage = request
                }),
                "streamed-too-large" => Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
                {
                    Content = new StreamContent(stream),
                    RequestMessage = request
                }),
                "not-found" => Task.FromResult(new HttpResponseMessage(HttpStatusCode.NotFound) { RequestMessage = request }),
                "connection-failed" => Task.FromException<HttpResponseMessage>(new HttpRequestException("offline")),
                _ => Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
                {
                    Content = new ByteArrayContent(Encoding.UTF8.GetBytes(RulesFixture)),
                    RequestMessage = new HttpRequestMessage(HttpMethod.Get, "http://rules.example.test/MagicCompRules.txt")
                })
            }
        };
        await using var host = await PlaytestCommandHost.CreateAsync(fixture, handler: handler);

        var run = await host.RulesAsync("--url", RulesUrl);

        Assert.Equal(PlaytestIngestExitCodes.Invalid, run.ExitCode);
        Assert.Equal(new long[] { 0, 0, 0, 0, 0 }, await CountsAsync(fixture));
        Assert.True(stream.Served <= PlaytestImportFiles.MaxBytes + (1024 * 1024), $"read {stream.Served} bytes");
        var expected = failure switch
        {
            "declared-too-large" or "streamed-too-large" => "response_too_large",
            "not-found" => "http_status",
            "connection-failed" => "fetch_failed",
            _ => "insecure_url"
        };
        Assert.Equal(expected, Assert.Single(Events(host.Logs, 2182)).Properties["reason"]);
        Assert.Empty(Events(host.Logs, 2180));
        Assert.Empty(Events(host.Logs, 2181));
    }

    /// <summary>
    /// One 30-second deadline covers the request and the whole body: a server that stalls
    /// before its headers or in the middle of its body is abandoned at 30 seconds, not before,
    /// with exit <c>2</c> and nothing written.
    /// </summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ASlowResponseIsAbandonedAtThirtySeconds(bool stallInBody)
    {
        await ResetAndMigrateAsync(fixture);
        var time = new FakeTimeProvider(new DateTimeOffset(2026, 11, 25, 12, 0, 0, TimeSpan.Zero));
        var body = new StallingStream();
        var handler = new FakeRulesHandler
        {
            Respond = async (request, cancellationToken) =>
            {
                if (!stallInBody)
                {
                    await Task.Delay(Timeout.Infinite, cancellationToken);
                }

                return new HttpResponseMessage(HttpStatusCode.OK) { Content = new StreamContent(body), RequestMessage = request };
            }
        };
        await using var host = await PlaytestCommandHost.CreateAsync(fixture, handler: handler, timeProvider: time);

        var run = host.RulesAsync("--url", RulesUrl);
        var stalled = stallInBody ? body.Reading.Task : handler.Started.Task;
        await Task.WhenAny(stalled, run).WaitAsync(TimeSpan.FromSeconds(30), Cancellation);
        Assert.False(run.IsCompleted);

        time.Advance(TimeSpan.FromSeconds(29));
        await Task.Delay(50, Cancellation);
        Assert.False(run.IsCompleted);

        time.Advance(TimeSpan.FromSeconds(1));
        var result = await run.WaitAsync(TimeSpan.FromSeconds(30), Cancellation);

        Assert.Equal(PlaytestIngestExitCodes.Invalid, result.ExitCode);
        Assert.Contains("30 seconds", result.ErrorOutput, StringComparison.Ordinal);
        Assert.Equal(new long[] { 0, 0, 0, 0, 0 }, await CountsAsync(fixture));
        Assert.Equal("fetch_timeout", Assert.Single(Events(host.Logs, 2182)).Properties["reason"]);
        Assert.Empty(Events(host.Logs, 2181));
    }

    public static TheoryData<string> EscapingFiles() =>
        ["traversal", "absolute-outside", "symlink-outside", "directory", "missing", "unset-directory", "missing-directory"];

    /// <summary>
    /// A name that escapes the import directory by traversal, an absolute path, or a symbolic
    /// link, a name that is not a regular file, or an unset or missing import directory exits
    /// <c>2</c> and writes nothing; the message never repeats the name.
    /// </summary>
    [Theory]
    [MemberData(nameof(EscapingFiles))]
    public async Task AFileOutsideTheImportDirectoryIsRefused(string escape)
    {
        await ResetAndMigrateAsync(fixture);
        var outside = Directory.CreateTempSubdirectory("grimoire-playtest-outside-");
        try
        {
            var outsideFile = Path.Join(outside.FullName, "outside-rules.txt");
            await File.WriteAllTextAsync(outsideFile, RulesFixture, Cancellation);
            await using var host = await PlaytestCommandHost.CreateAsync(
                fixture,
                importDirectory: escape == "missing-directory" ? Path.Join(outside.FullName, "absent") : null,
                configureImportDirectory: escape != "unset-directory");
            host.WriteImport("nested/rules.txt", RulesFixture);
            var name = escape switch
            {
                "traversal" => "nested/../../" + outside.Name + "/outside-rules.txt",
                "absolute-outside" => outsideFile,
                "symlink-outside" => CreateLink(host, outsideFile),
                "directory" => "nested",
                "missing" => "absent-rules.txt",
                _ => "nested/rules.txt"
            };

            var run = await host.RulesAsync("--file", name);

            Assert.Equal(PlaytestIngestExitCodes.Invalid, run.ExitCode);
            Assert.DoesNotContain("outside-rules", run.AllText, StringComparison.Ordinal);
            Assert.DoesNotContain(outside.FullName, run.AllText, StringComparison.Ordinal);
            Assert.Equal(new long[] { 0, 0, 0, 0, 0 }, await CountsAsync(fixture));
            Assert.Equal("path_refused", Assert.Single(Events(host.Logs, 2182)).Properties["reason"]);
        }
        finally
        {
            outside.Delete(recursive: true);
        }

        static string CreateLink(PlaytestCommandHost host, string target)
        {
            File.CreateSymbolicLink(Path.Join(host.ImportDirectory.FullName, "linked-rules.txt"), target);
            return "linked-rules.txt";
        }
    }

    /// <summary>
    /// A nested name, a traversal that stays inside, an absolute path inside the directory,
    /// and a link to a file inside are accepted; the stored URI is the path relative to the
    /// import directory.
    /// </summary>
    [Theory]
    [InlineData("nested", "nested/rules.txt")]
    [InlineData("inner-traversal", "nested/rules.txt")]
    [InlineData("absolute-inside", "nested/rules.txt")]
    [InlineData("symlink-inside", "nested/rules.txt")]
    public async Task ANameInsideTheImportDirectoryIsAccepted(string form, string storedUri)
    {
        await ResetAndMigrateAsync(fixture);
        await using var host = await PlaytestCommandHost.CreateAsync(fixture);
        var path = host.WriteImport("nested/rules.txt", RulesFixture);
        Directory.CreateDirectory(Path.Join(host.ImportDirectory.FullName, "other"));
        var name = form switch
        {
            "nested" => "nested/rules.txt",
            "inner-traversal" => "other/../nested/./rules.txt",
            "absolute-inside" => path,
            _ => Link(host)
        };

        var run = await host.RulesAsync("--file", name);

        Assert.Equal(PlaytestIngestExitCodes.Completed, run.ExitCode);
        Assert.Equal(storedUri, Assert.Single(await RowsAsync(fixture, "SELECT source_uri FROM public.mtg_rulesets"))["source_uri"]);

        static string Link(PlaytestCommandHost host)
        {
            File.CreateSymbolicLink(Path.Join(host.ImportDirectory.FullName, "linked.txt"), "nested/rules.txt");
            return "linked.txt";
        }
    }

    /// <summary>
    /// A file larger than 10 MiB is refused without being stored, like an oversized response.
    /// </summary>
    [Fact]
    public async Task AnOversizedFileIsRefused()
    {
        await ResetAndMigrateAsync(fixture);
        await using var host = await PlaytestCommandHost.CreateAsync(fixture);
        var bytes = new byte[PlaytestImportFiles.MaxBytes + 1];
        Encoding.UTF8.GetBytes(RulesFixture).CopyTo(bytes, 0);
        host.WriteImport("large.txt", bytes);

        var run = await host.RulesAsync("--file", "large.txt");

        Assert.Equal(PlaytestIngestExitCodes.Invalid, run.ExitCode);
        Assert.Equal(new long[] { 0, 0, 0, 0, 0 }, await CountsAsync(fixture));
        Assert.Equal("invalid_input", Assert.Single(Events(host.Logs, 2182)).Properties["reason"]);
    }

    /// <summary>
    /// A file the command cannot open (no permission) exits <c>2</c> with a refusal that names
    /// no file, writes nothing, and never reaches the failed event.
    /// </summary>
    [Fact]
    public async Task AnUnreadableFileIsRefused()
    {
        await ResetAndMigrateAsync(fixture);
        await using var host = await PlaytestCommandHost.CreateAsync(fixture);
        MakeUnreadable(host.WriteImport("secret-unreadable-rules.txt", RulesFixture));

        var run = await host.RulesAsync("--file", "secret-unreadable-rules.txt");

        Assert.Equal(PlaytestIngestExitCodes.Invalid, run.ExitCode);
        Assert.Contains("could not be read", run.ErrorOutput, StringComparison.Ordinal);
        Assert.DoesNotContain("secret", run.AllText, StringComparison.Ordinal);
        Assert.Equal(new long[] { 0, 0, 0, 0, 0 }, await CountsAsync(fixture));
        Assert.Equal("path_refused", Assert.Single(Events(host.Logs, 2182)).Properties["reason"]);
        Assert.Empty(Events(host.Logs, 2181));
    }

    public static TheoryData<string, string> UnstorableSources() => new()
    {
        { "nul-heading", "100. Gen\u0000eral\n100.1. A rule.\n" },
        { "long-number", new string('1', 256) + ". Heading\n" + new string('1', 256) + ".1. A rule.\n" },
        { "nul-rule-text", "100. General\n100.1. A synthetic ru\u0000le.\n" },
        { "nul-continuation", "100. General\n100.1. A synthetic rule.\nA synthetic contin\u0000uation.\n100.2. Another rule.\n" },
        { "nul-example", "100. General\n100.1. A synthetic rule.\nExample: A synthetic exam\u0000ple.\n100.2. Another rule.\n" }
    };

    /// <summary>
    /// A source the parser accepts but whose entries PostgreSQL cannot store (a NUL in a
    /// heading, a rule's text, a continuation line, or an example, or a rule number over 255
    /// characters) stores failed provenance with the bounded summary and no entries or text,
    /// logs the failed event, and exits <c>1</c>.
    /// </summary>
    [Theory]
    [MemberData(nameof(UnstorableSources))]
    public async Task AnUnstorableRuleEntryStoresFailedProvenance(string kind, string source)
    {
        Assert.NotEmpty(kind);
        await ResetAndMigrateAsync(fixture);
        await using var host = await PlaytestCommandHost.CreateAsync(fixture);
        host.WriteImport("unstorable.txt", source);

        var run = await host.RulesAsync("--file", "unstorable.txt");

        Assert.Equal(PlaytestIngestExitCodes.Failed, run.ExitCode);
        Assert.Contains("cannot be stored", run.ErrorOutput, StringComparison.Ordinal);
        var failed = Assert.Single(await RowsAsync(fixture, "SELECT * FROM public.mtg_rulesets"));
        Assert.Equal("failed", failed["status"]);
        Assert.Equal(RulesIngestCommand.UnstorableRuleEntry, failed["error_summary"]);
        Assert.Equal(0, failed["rule_count"]);
        Assert.Equal(0, failed["heading_count"]);
        Assert.Equal(Sha256(source), failed["source_sha256"]);
        Assert.Equal(0L, await CountAsync(fixture, "mtg_rule_entries"));
        Assert.Equal(0L, await CountAsync(fixture, "mtg_rule_texts"));
        Assert.Equal("parse_failed", Assert.Single(Events(host.Logs, 2181)).Properties["reason"]);
        Assert.Empty(Events(host.Logs, 2182));
    }

    /// <summary>
    /// A source whose digest and parser version are stored is refused with exit <c>2</c> and no
    /// new row, whether it comes again from the file of a ruleset that has text, from a URL with
    /// the same bytes, or as a repeated failed source, which a file never fills in; another
    /// version label does not make it new.
    /// </summary>
    [Fact]
    public async Task TheSameSourceTwiceIsADuplicate()
    {
        await ResetAndMigrateAsync(fixture);
        var handler = new FakeRulesHandler { Body = Encoding.UTF8.GetBytes(RulesFixture) };
        await using var host = await PlaytestCommandHost.CreateAsync(fixture, handler: handler);
        host.WriteImport("rules.txt", RulesFixture);
        host.WriteImport("copy.txt", RulesFixture);
        host.WriteImport("invalid.txt", "not a rules document");
        Assert.Equal(PlaytestIngestExitCodes.Completed, (await host.RulesAsync("--file", "rules.txt")).ExitCode);
        Assert.Equal(PlaytestIngestExitCodes.Failed, (await host.RulesAsync("--file", "invalid.txt")).ExitCode);
        var counts = await CountsAsync(fixture);

        CommandRun[] repeats =
        [
            await host.RulesAsync("--file", "rules.txt"),
            await host.RulesAsync("--file", "copy.txt", "--rules-version", "another-label"),
            await host.RulesAsync("--url", RulesUrl),
            await host.RulesAsync("--file", "invalid.txt")
        ];

        Assert.All(repeats, static run => Assert.Equal(PlaytestIngestExitCodes.Invalid, run.ExitCode));
        Assert.All(repeats, static run => Assert.Contains("already ingested", run.ErrorOutput, StringComparison.Ordinal));
        Assert.Equal(counts, await CountsAsync(fixture));
        Assert.Equal(4, Events(host.Logs, 2182).Count(static entry => Equals(entry.Properties["reason"], "duplicate")));
    }

    public static TheoryData<string> UnavailableStates() =>
        ["unverified-marker", "rules-row-missing", "rules-row-v2", "rules-text-row-missing", "rules-text-row-v2"];

    /// <summary>
    /// Without a verified marker, or the <c>rules</c> or <c>rules_text</c> row at version 1,
    /// the command exits <c>3</c>, fetches and writes nothing, and names the unavailable shape.
    /// A URL source, which stores no text, is refused without the <c>rules_text</c> shape too.
    /// </summary>
    [Theory]
    [MemberData(nameof(UnavailableStates))]
    public async Task RulesIngestIsUnavailableWithoutTheRulesOrRulesTextShape(string state)
    {
        await ResetAndMigrateAsync(fixture);
        if (state != "unverified-marker")
        {
            await SetShapeRowAsync(
                fixture,
                state.StartsWith("rules-text", StringComparison.Ordinal) ? RulesTextShape.ShapeName : RulesShape.ShapeName,
                state.EndsWith("-v2", StringComparison.Ordinal) ? "v2" : null,
                Cancellation);
        }

        var handler = new FakeRulesHandler { Body = Encoding.UTF8.GetBytes(RulesFixture) };
        await using var host = await PlaytestCommandHost.CreateAsync(fixture, guarded: state != "unverified-marker", handler: handler);
        host.WriteImport("rules.txt", RulesFixture);

        var fromFile = await host.RulesAsync("--file", "rules.txt");
        var fromUrl = await host.RulesAsync("--url", RulesUrl);

        Assert.Equal(PlaytestIngestExitCodes.Unavailable, fromFile.ExitCode);
        Assert.Equal(PlaytestIngestExitCodes.Unavailable, fromUrl.ExitCode);
        Assert.Empty(handler.Requests);
        Assert.Equal(new long[] { 0, 0, 0, 0, 0 }, await CountsAsync(fixture));
        Assert.All(Events(host.Logs, 2182), static entry => Assert.Equal("unavailable", entry.Properties["reason"]));
        Assert.Equal(2, Events(host.Logs, 2182).Count);
        var shape = state.StartsWith("rules-text", StringComparison.Ordinal) ? "the rules text shape is" : "the rules shape is";
        Assert.Contains(shape, fromFile.ErrorOutput, StringComparison.Ordinal);
        Assert.Contains(shape, fromUrl.ErrorOutput, StringComparison.Ordinal);
    }

    /// <summary>
    /// Only the <c>rules</c> and <c>rules_text</c> rows gate rules ingestion: a missing
    /// <c>decks</c> or <c>catalog</c> row leaves it available, and a file still stores its
    /// text.
    /// </summary>
    [Theory]
    [InlineData("decks")]
    [InlineData("catalog")]
    public async Task TheDeckAndCatalogShapesDoNotGateRulesIngest(string shape)
    {
        await ResetAndMigrateAsync(fixture);
        await SetShapeRowAsync(fixture, shape == "catalog" ? CatalogShapeVersion.ShapeName : shape, null, Cancellation);
        await using var host = await PlaytestCommandHost.CreateAsync(fixture);
        host.WriteImport("rules.txt", RulesFixture);

        Assert.Equal(PlaytestIngestExitCodes.Completed, (await host.RulesAsync("--file", "rules.txt")).ExitCode);
        Assert.Equal(5L, await CountAsync(fixture, "mtg_rule_texts"));
    }

    /// <summary>
    /// The web role that ran the ingest may only read and insert ruleset and rule text rows: an
    /// update or delete of any of the three tables is refused by the database.
    /// </summary>
    [Fact]
    public async Task TheWebRoleOnlyReadsAndInsertsRulesets()
    {
        await ResetAndMigrateAsync(fixture);
        await using var host = await PlaytestCommandHost.CreateAsync(fixture);
        host.WriteImport("rules.txt", RulesFixture);
        Assert.Equal(PlaytestIngestExitCodes.Completed, (await host.RulesAsync("--file", "rules.txt")).ExitCode);

        Assert.Null(await WebRoleSqlStateAsync(fixture, "SELECT count(*) FROM public.mtg_rulesets"));
        Assert.Null(await WebRoleSqlStateAsync(fixture, "SELECT count(*) FROM public.mtg_rule_texts"));
        foreach (var sql in new[]
                 {
                     "UPDATE public.mtg_rulesets SET status = 'failed'",
                     "DELETE FROM public.mtg_rulesets",
                     "UPDATE public.mtg_rule_entries SET title = NULL",
                     "DELETE FROM public.mtg_rule_entries",
                     "UPDATE public.mtg_rule_texts SET body = ''",
                     "DELETE FROM public.mtg_rule_texts"
                 })
        {
            Assert.Equal("42501", await WebRoleSqlStateAsync(fixture, sql));
        }
    }

    private static readonly string[][] UsageErrorArguments =
    [
        [],
        ["--file", "secret-name.txt", "--url", "https://secret.example.test/rules.txt"],
        ["--file"],
        ["--file", "secret-name.txt", "--file", "secret-other.txt"],
        ["--url", "secret-relative/rules.txt"],
        ["--file", "secret-name.txt", "--effective-date", "secret-17/04/2026"],
        ["--file", "secret-name.txt", "--rules-version", new string('s', 256)],
        ["--file", "secret-name.txt", "secret-positional"],
        ["--bogus=secret-value"]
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
        await ResetAndMigrateAsync(fixture);
        await using var host = await PlaytestCommandHost.CreateAsync(fixture);

        var run = await host.RulesAsync(arguments);

        Assert.Equal(PlaytestIngestExitCodes.Invalid, run.ExitCode);
        Assert.StartsWith(RulesIngestArguments.Command, run.ErrorOutput, StringComparison.Ordinal);
        Assert.DoesNotContain("secret", run.ErrorOutput, StringComparison.Ordinal);
        Assert.DoesNotContain("sssss", run.ErrorOutput, StringComparison.Ordinal);
        Assert.Equal(new long[] { 0, 0, 0, 0, 0 }, await CountsAsync(fixture));
    }

    /// <summary>
    /// Completed, failed, and refused runs each fire their event with the source kind, counts,
    /// or reason, and nothing captured (any log category, the output, or the error output)
    /// carries the body, the URL or its query, the host, or the file name.
    /// </summary>
    [Fact]
    public async Task EventsCarryCountsAndTokensButNoBodyUrlOrPath()
    {
        await ResetAndMigrateAsync(fixture);
        const string sentinelHeading = "Sentinelheadingtext";
        const string sentinelUrl = "https://sentinel-rules-host.example.test/sentinel-path/rules.txt?token=SentinelQueryValue";
        var body = RulesFixture.Replace("General", sentinelHeading, StringComparison.Ordinal);
        var handler = new FakeRulesHandler { Body = Encoding.UTF8.GetBytes(body) };
        await using var host = await PlaytestCommandHost.CreateAsync(fixture, handler: handler);
        host.WriteImport("sentinel-file-name.txt", "sentinel body without rules");

        CommandRun[] runs =
        [
            await host.RulesAsync("--url", sentinelUrl, "--rules-version", "sentinel-version-label"),
            await host.RulesAsync("--file", "sentinel-file-name.txt"),
            await host.RulesAsync("--url", "http://sentinel-rules-host.example.test/rules.txt?token=SentinelQueryValue"),
            await host.RulesAsync("--file", "../sentinel-escape.txt")
        ];

        Assert.Equal(
            [PlaytestIngestExitCodes.Completed, PlaytestIngestExitCodes.Failed, PlaytestIngestExitCodes.Invalid, PlaytestIngestExitCodes.Invalid],
            runs.Select(static run => run.ExitCode));
        var completed = Assert.Single(Events(host.Logs, 2180));
        Assert.Equal("url", completed.Properties["sourceKind"]);
        Assert.Equal(5, completed.Properties["ruleCount"]);
        Assert.Equal(2, completed.Properties["headingCount"]);
        Assert.Equal(0, completed.Properties["textRowCount"]);
        Assert.Equal("completed", completed.Properties["outcome"]);
        var failed = Assert.Single(Events(host.Logs, 2181));
        Assert.Equal("file", failed.Properties["sourceKind"]);
        Assert.Equal("parse_failed", failed.Properties["reason"]);
        Assert.Equal(["insecure_url", "path_refused"], Events(host.Logs, 2182).Select(static entry => entry.Properties["reason"]));
        AssertNothingCarries(
            host.Logs,
            runs,
            sentinelHeading,
            "sentinel-rules-host",
            "sentinel-path",
            "SentinelQueryValue",
            "sentinel-file-name",
            "sentinel-escape",
            "sentinel body",
            "sentinel-version-label",
            "synthetic rules exist",
            host.ImportDirectory.FullName);
    }

    /// <summary>Every stored text row in entry order, with its examples parsed from the stored JSON array.</summary>
    private async Task<IReadOnlyList<(Guid RulesetId, string Number, string Body, string[] Examples)>> TextRowsAsync()
    {
        var rows = await RowsAsync(
            fixture,
            """
            SELECT t.ruleset_id, t.number, t.body, t.examples::text AS examples
            FROM public.mtg_rule_texts AS t
            JOIN public.mtg_rule_entries AS e ON e.ruleset_id = t.ruleset_id AND e.number = t.number
            ORDER BY e.order_index
            """);
        return
        [
            .. rows.Select(static row => (
                (Guid)row["ruleset_id"]!,
                (string)row["number"]!,
                (string)row["body"]!,
                JsonSerializer.Deserialize<string[]>((string)row["examples"]!)!))
        ];
    }

    /// <summary>A digest of every ruleset and entry row, read as the cluster administrator.</summary>
    private Task<string> RulesetRowsDigestAsync() =>
        fixture.ScalarAdminAsync<string>(
            """
            SELECT md5(concat_ws('|',
                (SELECT string_agg(t::text, ',' ORDER BY t.id) FROM public.mtg_rulesets AS t),
                (SELECT string_agg(t::text, ',' ORDER BY t.id) FROM public.mtg_rule_entries AS t)))
            """,
            Cancellation);

    /// <summary>
    /// Waits until <paramref name="count"/> sessions wait for a lock on the text table that the
    /// holder's transaction keeps, which each run takes only at its insert.
    /// </summary>
    private static async Task WaitForWaitingInsertsAsync(NpgsqlConnection holder, NpgsqlTransaction transaction, int count)
    {
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(Cancellation);
        deadline.CancelAfter(TimeSpan.FromSeconds(30));
        while (true)
        {
            await using var command = new NpgsqlCommand(
                """
                SELECT count(*)::integer
                FROM pg_catalog.pg_locks
                WHERE relation = 'public.mtg_rule_texts'::regclass AND NOT granted
                """,
                holder,
                transaction);
            if ((int)(await command.ExecuteScalarAsync(deadline.Token))! >= count)
            {
                return;
            }

            await Task.Delay(25, deadline.Token);
        }
    }
}
