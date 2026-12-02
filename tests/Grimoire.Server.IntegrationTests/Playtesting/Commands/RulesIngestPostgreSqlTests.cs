using System.Net;
using System.Text;
using Grimoire.Server.Features.Catalog.Contracts;
using Grimoire.Server.Features.Playtesting.Internal.Commands;
using Grimoire.Server.Features.Playtesting.Internal.Persistence;
using Grimoire.Server.IntegrationTests.Persistence;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Time.Testing;
using static Grimoire.Server.IntegrationTests.Playtesting.Commands.PlaytestCommandsTestSupport;
using static Grimoire.Server.IntegrationTests.Playtesting.Persistence.PlaytestingPersistenceTestSupport;

namespace Grimoire.Server.IntegrationTests.Playtesting.Commands;

/// <summary>
/// <c>rules-ingest</c> as the web role behind a verified marker: file and offline HTTPS URL
/// sources, provenance and structural entries without rule bodies, failed provenance, the
/// HTTPS-only, 30-second, and 10 MiB fetch limits, path confinement, duplicates, the
/// defaults, the unavailable exit, the insert-only grants, and its events.
/// </summary>
[Collection(PlaytestCommandsPostgreSqlTestGroup.Name)]
public sealed class RulesIngestPostgreSqlTests(PostgreSqlFixture fixture)
{
    private const string RulesUrl = "https://rules.example.test/MagicCompRules.txt";

    /// <summary>
    /// A rules file in the import directory stores one completed ruleset with the given version
    /// and date, its counts, the digest of the bytes, and the structural entries in source
    /// order, and no rule body anywhere; readiness then reads it as the latest ruleset.
    /// </summary>
    [Fact]
    public async Task AFileStoresProvenanceAndStructuralEntriesWithoutRuleBodies()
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
        Assert.Equal(new long[] { 0, 0, 0, 0 }, await CountsAsync(fixture));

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
        Assert.Equal(new long[] { 0, 0, 0, 0 }, await CountsAsync(fixture));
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
        Assert.Equal(new long[] { 0, 0, 0, 0 }, await CountsAsync(fixture));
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
        Assert.Equal(new long[] { 0, 0, 0, 0 }, await CountsAsync(fixture));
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
            Assert.Equal(new long[] { 0, 0, 0, 0 }, await CountsAsync(fixture));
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
        Assert.Equal(new long[] { 0, 0, 0, 0 }, await CountsAsync(fixture));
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
        Assert.Equal(new long[] { 0, 0, 0, 0 }, await CountsAsync(fixture));
        Assert.Equal("path_refused", Assert.Single(Events(host.Logs, 2182)).Properties["reason"]);
        Assert.Empty(Events(host.Logs, 2181));
    }

    public static TheoryData<string, string> UnstorableSources() => new()
    {
        { "nul-heading", "100. Gen\u0000eral\n100.1. A rule.\n" },
        { "long-number", new string('1', 256) + ". Heading\n" + new string('1', 256) + ".1. A rule.\n" }
    };

    /// <summary>
    /// A source the parser accepts but whose entries PostgreSQL cannot store (a NUL in a
    /// heading, or a rule number over 255 characters) stores failed provenance with the
    /// bounded summary and no entries, logs the failed event, and exits <c>1</c>.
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
        Assert.Equal("parse_failed", Assert.Single(Events(host.Logs, 2181)).Properties["reason"]);
        Assert.Empty(Events(host.Logs, 2182));
    }

    /// <summary>
    /// A source whose digest and parser version are stored is refused with exit <c>2</c> and no
    /// new row, whether it comes again from the file, from a URL with the same bytes, or as a
    /// repeated failed source; another version label does not make it new.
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

    public static TheoryData<string> UnavailableStates() => ["unverified-marker", "rules-row-missing", "rules-row-v2"];

    /// <summary>
    /// Without a verified marker or the <c>rules</c> row at version 1 the command exits
    /// <c>3</c>, fetches and writes nothing. The deck and catalog rows do not gate rulesets.
    /// </summary>
    [Theory]
    [MemberData(nameof(UnavailableStates))]
    public async Task RulesIngestIsUnavailableWithoutTheRulesShape(string state)
    {
        await ResetAndMigrateAsync(fixture);
        if (state != "unverified-marker")
        {
            await SetShapeRowAsync(fixture, RulesShape.ShapeName, state == "rules-row-v2" ? "v2" : null, Cancellation);
        }

        var handler = new FakeRulesHandler { Body = Encoding.UTF8.GetBytes(RulesFixture) };
        await using var host = await PlaytestCommandHost.CreateAsync(fixture, guarded: state != "unverified-marker", handler: handler);
        host.WriteImport("rules.txt", RulesFixture);

        var fromFile = await host.RulesAsync("--file", "rules.txt");
        var fromUrl = await host.RulesAsync("--url", RulesUrl);

        Assert.Equal(PlaytestIngestExitCodes.Unavailable, fromFile.ExitCode);
        Assert.Equal(PlaytestIngestExitCodes.Unavailable, fromUrl.ExitCode);
        Assert.Empty(handler.Requests);
        Assert.Equal(new long[] { 0, 0, 0, 0 }, await CountsAsync(fixture));
        Assert.All(Events(host.Logs, 2182), static entry => Assert.Equal("unavailable", entry.Properties["reason"]));
        Assert.Equal(2, Events(host.Logs, 2182).Count);
    }

    /// <summary>A missing <c>decks</c> or <c>catalog</c> row leaves rules ingestion available.</summary>
    [Theory]
    [InlineData("decks")]
    [InlineData("catalog")]
    public async Task OnlyTheRulesShapeGatesRulesIngest(string shape)
    {
        await ResetAndMigrateAsync(fixture);
        await SetShapeRowAsync(fixture, shape == "catalog" ? CatalogShapeVersion.ShapeName : shape, null, Cancellation);
        await using var host = await PlaytestCommandHost.CreateAsync(fixture);
        host.WriteImport("rules.txt", RulesFixture);

        Assert.Equal(PlaytestIngestExitCodes.Completed, (await host.RulesAsync("--file", "rules.txt")).ExitCode);
    }

    /// <summary>
    /// The web role that ran the ingest may only read and insert ruleset rows: an update or
    /// delete of either table is refused by the database.
    /// </summary>
    [Fact]
    public async Task TheWebRoleOnlyReadsAndInsertsRulesets()
    {
        await ResetAndMigrateAsync(fixture);
        await using var host = await PlaytestCommandHost.CreateAsync(fixture);
        host.WriteImport("rules.txt", RulesFixture);
        Assert.Equal(PlaytestIngestExitCodes.Completed, (await host.RulesAsync("--file", "rules.txt")).ExitCode);

        Assert.Null(await WebRoleSqlStateAsync(fixture, "SELECT count(*) FROM public.mtg_rulesets"));
        foreach (var sql in new[]
                 {
                     "UPDATE public.mtg_rulesets SET status = 'failed'",
                     "DELETE FROM public.mtg_rulesets",
                     "UPDATE public.mtg_rule_entries SET title = NULL",
                     "DELETE FROM public.mtg_rule_entries"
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
        Assert.Equal(new long[] { 0, 0, 0, 0 }, await CountsAsync(fixture));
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
}
