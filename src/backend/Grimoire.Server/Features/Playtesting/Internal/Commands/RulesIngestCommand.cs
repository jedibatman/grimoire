using System.Collections.Immutable;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Grimoire.GameRules.Provenance;
using Grimoire.Server.Features.Playtesting.Internal.Persistence;
using Grimoire.Server.Infrastructure.Diagnostics;
using Grimoire.Server.Infrastructure.Persistence.Database;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using Npgsql;

namespace Grimoire.Server.Features.Playtesting.Internal.Commands;

/// <summary>
/// The <c>rules-ingest</c> one-shot command, run after the database guard has opened the write
/// gate. It answers the exit codes of <see cref="PlaytestIngestExitCodes"/>.
/// </summary>
internal interface IRulesIngestCommand
{
    /// <summary>Parses the mode's own arguments and runs; a usage error exits <c>2</c> before anything else.</summary>
    Task<int> RunAsync(IReadOnlyList<string> arguments, TextWriter output, TextWriter errorOutput, CancellationToken cancellationToken);

    /// <summary>
    /// The mode's whole run: parses the arguments (a usage error exits <c>2</c> before the
    /// database is touched), runs the one-shot guard (a refused database exits <c>3</c>), then
    /// runs with the parsed arguments.
    /// </summary>
    Task<int> RunModeAsync(IReadOnlyList<string> arguments, TextWriter output, TextWriter errorOutput, CancellationToken cancellationToken);

    /// <summary>Runs with parsed arguments.</summary>
    Task<int> RunAsync(RulesIngestArguments arguments, TextWriter output, TextWriter errorOutput, CancellationToken cancellationToken);
}

/// <summary>
/// Ingests one comprehensive rules source, from a file in the import directory or an HTTPS URL,
/// as the web role:
/// <list type="number">
/// <item>the <c>rules</c> and <c>rules_text</c> shapes must be available, else exit <c>3</c>
/// with nothing read;</item>
/// <item>the source is read (confined, at most 10 MiB) or fetched (HTTPS only, 30 seconds,
/// 10 MiB, no user information); a refusal or a fetch that stops exits <c>2</c>, logs the refused event, and
/// writes nothing;</item>
/// <item>the SHA-256 of the bytes received is the source digest, and the rules version falls
/// back to it;</item>
/// <item>a digest already stored with this parser version exits <c>2</c> and adds no row,
/// except that a file whose digest and parser version match a completed ruleset with no text
/// row (one fetched by URL) adds that ruleset's text rows in one transaction, changes nothing
/// else, and exits <c>0</c>; a concurrent run that added them first makes this one a
/// duplicate;</item>
/// <item>the source is parsed by <see cref="RulesetStructureParser"/>, and the provenance,
/// the structural entries, and, for a file only, one text row per entry are inserted with one
/// <c>SaveChanges</c>, so in one transaction: completed exits <c>0</c>, and a source with no
/// rule entry, or with a rule entry, text, or example PostgreSQL cannot store, stores failed
/// provenance without entries or text and exits <c>1</c>.</item>
/// </list>
/// The parser skips a table of contents and keeps the first remaining line of each rule
/// number, so each number is stored once. Events and output carry counts and tokens only,
/// never the body, rule text, an example, the URL, or the path.
/// </summary>
internal sealed class RulesIngestCommand(
    IPlaytestingAvailabilityProbe probe,
    IDbContextFactory<PlaytestingDbContext> contexts,
    RulesSourceFetcher fetcher,
    IOptions<PlaytestImportOptions> options,
    OneShotGuard guard,
    TimeProvider time,
    ILogger<RulesIngestCommand> logger) : IRulesIngestCommand
{
    public const string CompletedStatus = "completed";
    public const string FailedStatus = "failed";

    /// <summary>The bounded error summary of a source with no rule entry.</summary>
    public const string NoRuleEntries = "no_rule_entries";

    /// <summary>
    /// The bounded error summary of a source with a rule entry PostgreSQL cannot store: a
    /// number or parent over <see cref="MaxShortText"/> characters, or a NUL character or
    /// unpaired surrogate in a number, parent, heading, rule text, or example.
    /// </summary>
    public const string UnstorableRuleEntry = "unstorable_rule_entry";

    /// <summary>The length of the <c>character varying(255)</c> rule number columns.</summary>
    public const int MaxShortText = 255;

    /// <summary>The unique index that refuses a repeated source.</summary>
    public const string SourceIndex = "mtg_rulesets_source_sha256_parser_version_index";

    /// <summary>The unique index that refuses a second set of text rows for one ruleset.</summary>
    public const string TextIndex = "mtg_rule_texts_ruleset_id_number_index";

    public async Task<int> RunAsync(
        IReadOnlyList<string> arguments,
        TextWriter output,
        TextWriter errorOutput,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(arguments);
        ArgumentNullException.ThrowIfNull(errorOutput);

        if (!RulesIngestArguments.TryParse(arguments, out var parsed, out var error))
        {
            await errorOutput.WriteLineAsync(error, cancellationToken);
            return PlaytestIngestExitCodes.Invalid;
        }

        return await RunAsync(parsed!, output, errorOutput, cancellationToken);
    }

    public async Task<int> RunModeAsync(
        IReadOnlyList<string> arguments,
        TextWriter output,
        TextWriter errorOutput,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(arguments);
        ArgumentNullException.ThrowIfNull(errorOutput);

        if (!RulesIngestArguments.TryParse(arguments, out var parsed, out var error))
        {
            await errorOutput.WriteLineAsync(error, cancellationToken);
            return PlaytestIngestExitCodes.Invalid;
        }

        var started = time.GetTimestamp();
        try
        {
            await guard.RunAsync(cancellationToken);
        }
        catch (DatabaseRefusedException)
        {
            // The guard has already logged the database refusal.
            DiagnosticEvents.RulesIngestRefused(logger, parsed!.SourceKind, "unavailable", Elapsed(started));
            await errorOutput.WriteLineAsync(
                $"{RulesIngestArguments.Command}: the database guard refused the database; nothing was read or written.",
                cancellationToken);
            return PlaytestIngestExitCodes.Unavailable;
        }

        return await RunAsync(parsed!, output, errorOutput, cancellationToken);
    }

    public async Task<int> RunAsync(
        RulesIngestArguments arguments,
        TextWriter output,
        TextWriter errorOutput,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(arguments);
        ArgumentNullException.ThrowIfNull(output);
        ArgumentNullException.ThrowIfNull(errorOutput);

        var started = time.GetTimestamp();
        var sourceKind = arguments.SourceKind;

        var availability = await probe.ProbeAsync(cancellationToken);
        if (!availability.RulesTextAvailable)
        {
            var (shape, state) = availability.RulesAvailable
                ? ("rules text", availability.RulesText)
                : ("rules", availability.Rules);
            DiagnosticEvents.RulesIngestRefused(logger, sourceKind, "unavailable", Elapsed(started));
            await errorOutput.WriteLineAsync(
                $"{RulesIngestArguments.Command}: the {shape} shape is {PlaytestingStateTokens.ToToken(state)}; nothing was read or written.",
                cancellationToken);
            return PlaytestIngestExitCodes.Unavailable;
        }

        byte[] body;
        string sourceUri;
        if (arguments.Url is { } url)
        {
            if (!string.Equals(url.Scheme, Uri.UriSchemeHttps, StringComparison.OrdinalIgnoreCase))
            {
                DiagnosticEvents.RulesIngestRefused(logger, sourceKind, RulesFetchResult.InsecureUrl, Elapsed(started));
                await errorOutput.WriteLineAsync(
                    $"{RulesIngestArguments.Command}: {RulesIngestArguments.UrlOption} must be an https URL; nothing was written.",
                    cancellationToken);
                return PlaytestIngestExitCodes.Invalid;
            }

            if (url.UserInfo.Length > 0)
            {
                DiagnosticEvents.RulesIngestRefused(logger, sourceKind, "invalid_input", Elapsed(started));
                await errorOutput.WriteLineAsync(
                    $"{RulesIngestArguments.Command}: {RulesIngestArguments.UrlOption} must not carry user information; nothing was written.",
                    cancellationToken);
                return PlaytestIngestExitCodes.Invalid;
            }

            var fetched = await fetcher.FetchAsync(url, cancellationToken);
            if (fetched.Body is null)
            {
                // A fetch that stops stores nothing, so it is a refusal; the failed event is
                // only for stored failed provenance.
                var failure = fetched.Failure!;
                DiagnosticEvents.RulesIngestRefused(logger, sourceKind, failure, Elapsed(started));
                await errorOutput.WriteLineAsync(
                    $"{RulesIngestArguments.Command}: {FetchMessage(failure)}; nothing was written.",
                    cancellationToken);
                return PlaytestIngestExitCodes.Invalid;
            }

            body = fetched.Body;
            sourceUri = url.OriginalString;
        }
        else
        {
            var file = await PlaytestImportFiles.ReadAsync(options.Value.ImportDirectory, arguments.File!, cancellationToken);
            if (file.Bytes is null)
            {
                DiagnosticEvents.RulesIngestRefused(
                    logger,
                    sourceKind,
                    file.Refusal == PlaytestImportFileRefusal.TooLarge ? "invalid_input" : "path_refused",
                    Elapsed(started));
                await errorOutput.WriteLineAsync(
                    $"{RulesIngestArguments.Command}: {file.Message}; nothing was written.",
                    cancellationToken);
                return PlaytestIngestExitCodes.Invalid;
            }

            body = file.Bytes;
            sourceUri = file.RelativePath!;
        }

        var sourceSha256 = Convert.ToHexStringLower(SHA256.HashData(body));
        var parserVersion = RulesetStructureParser.Version;

        var storesText = arguments.File is not null;
        await using var context = await contexts.CreateDbContextAsync(cancellationToken);
        var stored = await context.Rulesets
            .AsNoTracking()
            .Where(ruleset => ruleset.SourceSha256 == sourceSha256 && ruleset.ParserVersion == parserVersion)
            .Select(static ruleset => new { ruleset.Id, ruleset.Status, ruleset.RuleCount, ruleset.HeadingCount })
            .FirstOrDefaultAsync(cancellationToken);
        if (stored is not null)
        {
            var fillsIn = storesText &&
                stored.Status == CompletedStatus &&
                !await context.RuleTexts.AsNoTracking().AnyAsync(text => text.RulesetId == stored.Id, cancellationToken);
            if (!fillsIn)
            {
                return await DuplicateAsync(sourceKind, started, errorOutput, cancellationToken);
            }

            return await AddTextAsync(
                context,
                stored.Id,
                stored.RuleCount,
                stored.HeadingCount,
                body,
                sourceKind,
                started,
                output,
                errorOutput,
                cancellationToken);
        }

        var parsed = RulesetStructureParser.TryParse(Decode(body), out var parsedEntries);
        var entries = parsed ? FirstOfEachNumber(parsedEntries) : [];
        var errorSummary = !parsed ? NoRuleEntries : entries.TrueForAll(IsStorable) ? null : UnstorableRuleEntry;
        if (errorSummary is not null)
        {
            // Failed provenance records the received source, never its entries or text.
            entries = [];
        }

        var now = StorageNow();
        var ruleset = new RulesetRow
        {
            Id = Guid.CreateVersion7(),
            RulesVersion = arguments.RulesVersion ?? sourceSha256,
            EffectiveDate = arguments.EffectiveDate,
            SourceKind = sourceKind,
            SourceUri = sourceUri,
            SourceSha256 = sourceSha256,
            ParserVersion = parserVersion,
            Status = errorSummary is null ? CompletedStatus : FailedStatus,
            RuleCount = entries.Count,
            HeadingCount = entries.Count(static entry => entry.Title is not null),
            ErrorSummary = errorSummary,
            IngestedAt = now,
            InsertedAt = now,
            UpdatedAt = now
        };
        context.Rulesets.Add(ruleset);
        foreach (var entry in entries)
        {
            context.RuleEntries.Add(new RuleEntryRow
            {
                Id = Guid.CreateVersion7(),
                RulesetId = ruleset.Id,
                Number = entry.Number,
                ParentNumber = entry.ParentNumber,
                Title = entry.Title,
                Depth = checked((int)entry.Depth),
                OrderIndex = checked((int)entry.OrderIndex),
                EntryDigest = entry.EntryDigest,
                InsertedAt = now,
                UpdatedAt = now
            });
        }

        var textRowCount = 0;
        if (storesText)
        {
            textRowCount = AddTextRows(context, ruleset.Id, entries, now);
        }

        try
        {
            await context.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateException exception) when (exception.InnerException is PostgresException
        {
            SqlState: PostgresErrorCodes.UniqueViolation,
            ConstraintName: SourceIndex
        })
        {
            return await DuplicateAsync(sourceKind, started, errorOutput, cancellationToken);
        }

        if (errorSummary is not null)
        {
            DiagnosticEvents.RulesIngestFailed(logger, sourceKind, "parse_failed", Elapsed(started));
            var problem = errorSummary == NoRuleEntries
                ? "the source has no rule entry"
                : "the source has a rule entry that cannot be stored";
            await errorOutput.WriteLineAsync(
                $"{RulesIngestArguments.Command}: {problem}; failed provenance {ruleset.Id} was stored.",
                cancellationToken);
            return PlaytestIngestExitCodes.Failed;
        }

        DiagnosticEvents.RulesIngestCompleted(
            logger,
            sourceKind,
            ruleset.RuleCount,
            ruleset.HeadingCount,
            textRowCount,
            textAdded: false,
            Elapsed(started));
        await output.WriteLineAsync(
            $"Stored completed ruleset {ruleset.Id}: {ruleset.RuleCount} rules, {ruleset.HeadingCount} headings, {textRowCount} text rows, parser {parserVersion}.",
            cancellationToken);
        return PlaytestIngestExitCodes.Completed;
    }

    /// <summary>
    /// Adds the text rows of a completed ruleset that has none, from a file whose bytes and
    /// parser version are the ruleset's, so the parse gives the entries already stored. It
    /// inserts text rows only, in one transaction. A concurrent run that added them first
    /// makes this one a duplicate through the unique <see cref="TextIndex"/>.
    /// </summary>
    private async Task<int> AddTextAsync(
        PlaytestingDbContext context,
        Guid rulesetId,
        int ruleCount,
        int headingCount,
        byte[] body,
        string sourceKind,
        long started,
        TextWriter output,
        TextWriter errorOutput,
        CancellationToken cancellationToken)
    {
        // A completed ruleset passed the same parse and storability checks under this parser
        // version, so the same bytes give its entries again. A parse that does not is not that
        // ruleset's source, and is refused like any other repeated source.
        var entries = RulesetStructureParser.TryParse(Decode(body), out var parsedEntries)
            ? FirstOfEachNumber(parsedEntries)
            : [];
        if (entries.Count == 0 || entries.Count != ruleCount || !entries.TrueForAll(IsStorable))
        {
            return await DuplicateAsync(sourceKind, started, errorOutput, cancellationToken);
        }

        var textRowCount = AddTextRows(context, rulesetId, entries, StorageNow());

        try
        {
            await context.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateException exception) when (exception.InnerException is PostgresException
        {
            SqlState: PostgresErrorCodes.UniqueViolation,
            ConstraintName: TextIndex
        })
        {
            return await DuplicateAsync(sourceKind, started, errorOutput, cancellationToken);
        }

        DiagnosticEvents.RulesIngestCompleted(
            logger,
            sourceKind,
            ruleCount,
            headingCount,
            textRowCount,
            textAdded: true,
            Elapsed(started));
        await output.WriteLineAsync(
            $"Added rule text to completed ruleset {rulesetId}: {textRowCount} text rows, parser {RulesetStructureParser.Version}.",
            cancellationToken);
        return PlaytestIngestExitCodes.Completed;
    }

    /// <summary>
    /// One text row per entry, with its examples as a JSON array; answers the count. The ids
    /// rise with the entry order, because EF Core orders a save's inserts by key and version 7
    /// ids made in the same millisecond are not ordered. Two concurrent fill-ins then insert
    /// the same numbers in the same order, so the later one waits on the unique index and
    /// fails as a duplicate instead of deadlocking.
    /// </summary>
    private static int AddTextRows(
        PlaytestingDbContext context,
        Guid rulesetId,
        List<RulesetRuleEntry> entries,
        DateTime now)
    {
        var ids = new Guid[entries.Count];
        for (var index = 0; index < ids.Length; index++)
        {
            ids[index] = Guid.CreateVersion7();
        }

        Array.Sort(ids);
        for (var index = 0; index < entries.Count; index++)
        {
            var entry = entries[index];
            context.RuleTexts.Add(new RuleTextRow
            {
                Id = ids[index],
                RulesetId = rulesetId,
                Number = entry.Number,
                Body = entry.Body,
                Examples = JsonSerializer.Serialize(entry.Examples),
                InsertedAt = now
            });
        }

        return entries.Count;
    }

    /// <summary>The body as UTF-8 text, without a leading byte order mark.</summary>
    private static string Decode(byte[] body)
    {
        ReadOnlySpan<byte> bytes = body;
        if (bytes.StartsWith(Encoding.UTF8.Preamble))
        {
            bytes = bytes[Encoding.UTF8.Preamble.Length..];
        }

        return Encoding.UTF8.GetString(bytes);
    }

    /// <summary>Whether PostgreSQL can store the entry's number, parent, heading, text, and every example.</summary>
    private static bool IsStorable(RulesetRuleEntry entry) =>
        IsStorableShortText(entry.Number) &&
        (entry.ParentNumber is null || IsStorableShortText(entry.ParentNumber)) &&
        (entry.Title is null || PlaytestIngestText.IsStorable(entry.Title)) &&
        PlaytestIngestText.IsStorable(entry.Body) &&
        entry.Examples.All(PlaytestIngestText.IsStorable);

    private static bool IsStorableShortText(string value) =>
        value.Length <= MaxShortText && PlaytestIngestText.IsStorable(value);

    /// <summary>The parsed entries in source order, keeping only the first line of each rule number.</summary>
    private static List<RulesetRuleEntry> FirstOfEachNumber(ImmutableArray<RulesetRuleEntry> entries)
    {
        var seen = new HashSet<string>(StringComparer.Ordinal);
        return [.. entries.Where(entry => seen.Add(entry.Number))];
    }

    private async Task<int> DuplicateAsync(string sourceKind, long started, TextWriter errorOutput, CancellationToken cancellationToken)
    {
        DiagnosticEvents.RulesIngestRefused(logger, sourceKind, "duplicate", Elapsed(started));
        await errorOutput.WriteLineAsync(
            $"{RulesIngestArguments.Command}: this source was already ingested with parser {RulesetStructureParser.Version}; no row was added.",
            cancellationToken);
        return PlaytestIngestExitCodes.Invalid;
    }

    private static string FetchMessage(string failure) => failure switch
    {
        RulesFetchResult.InsecureUrl => "the URL redirected away from https",
        RulesFetchResult.FetchTimeout => "the URL did not answer in full within 30 seconds",
        RulesFetchResult.ResponseTooLarge => "the URL answered more than 10 MiB",
        RulesFetchResult.HttpStatus => "the URL answered an unsuccessful status",
        _ => "the URL could not be fetched"
    };

    /// <summary>Now in UTC at whole seconds, unspecified kind, as the <c>timestamp(0)</c> columns store it.</summary>
    private DateTime StorageNow()
    {
        var ticks = time.GetUtcNow().UtcTicks;
        return new DateTime(ticks - (ticks % TimeSpan.TicksPerSecond), DateTimeKind.Unspecified);
    }

    private double Elapsed(long started) => time.GetElapsedTime(started).TotalMilliseconds;
}
