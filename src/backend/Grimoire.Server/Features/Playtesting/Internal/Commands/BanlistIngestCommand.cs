using System.Text.RegularExpressions;
using Grimoire.Server.Features.Catalog.Contracts;
using Grimoire.Server.Features.Playtesting.Internal.Banlists;
using Grimoire.Server.Features.Playtesting.Internal.Persistence;
using Grimoire.Server.Infrastructure.Diagnostics;
using Grimoire.Server.Infrastructure.Persistence.Database;
using Microsoft.Extensions.Options;

namespace Grimoire.Server.Features.Playtesting.Internal.Commands;

/// <summary>
/// The <c>banlist-ingest</c> one-shot command, run after the database guard has opened the
/// write gate. It answers the exit codes of <see cref="PlaytestIngestExitCodes"/>.
/// </summary>
internal interface IBanlistIngestCommand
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
    Task<int> RunAsync(BanlistIngestArguments arguments, TextWriter output, TextWriter errorOutput, CancellationToken cancellationToken);
}

/// <summary>
/// Ingests one <c>banlist-snapshot-v1</c> file from the import directory, as the web role:
/// <list type="number">
/// <item>the <c>rules</c>, <c>decks</c>, and <c>catalog</c> shapes must all be available, else
/// exit <c>3</c> with no catalog name read and no row written;</item>
/// <item>the file is confined and read (at most 10 MiB) and validated, with its defaults
/// applied and its fingerprint computed (<see cref="BanlistSnapshotFileReader"/>); a refusal
/// exits <c>2</c>;</item>
/// <item>each name is normalized (<see cref="BanlistNames.Normalize"/>), and every name of a
/// non-category entry is resolved in one Catalog lookup: one match <c>resolved</c>, none
/// <c>unresolved</c>, several <c>ambiguous</c>; a <c>category</c> restriction is never
/// looked up;</item>
/// <item>the insert-only writer stores the snapshot, its precomputed counts, and its entries in
/// one transaction; a repeated format and fingerprint exits <c>2</c> and adds no row.</item>
/// </list>
/// Events and output carry counts and tokens only, never a card name, the URI, or the path.
/// </summary>
internal sealed class BanlistIngestCommand(
    IPlaytestingAvailabilityProbe probe,
    ICatalogOracleNameLookup names,
    IBanlistSnapshotWriter writer,
    IOptions<PlaytestImportOptions> options,
    OneShotGuard guard,
    TimeProvider time,
    ILogger<BanlistIngestCommand> logger) : IBanlistIngestCommand
{
    public const string UnresolvedNotes = "No local Oracle card matched.";
    public const string AmbiguousNotes = "Multiple local Oracle cards matched.";
    public const string CategoryNotes = "Category entry does not resolve to one card.";

    public async Task<int> RunAsync(
        IReadOnlyList<string> arguments,
        TextWriter output,
        TextWriter errorOutput,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(arguments);
        ArgumentNullException.ThrowIfNull(errorOutput);

        if (!BanlistIngestArguments.TryParse(arguments, out var parsed, out var error))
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

        if (!BanlistIngestArguments.TryParse(arguments, out var parsed, out var error))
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
            return await UnavailableAsync(started, errorOutput, "the database guard refused the database", cancellationToken);
        }

        return await RunAsync(parsed!, output, errorOutput, cancellationToken);
    }

    public async Task<int> RunAsync(
        BanlistIngestArguments arguments,
        TextWriter output,
        TextWriter errorOutput,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(arguments);
        ArgumentNullException.ThrowIfNull(output);
        ArgumentNullException.ThrowIfNull(errorOutput);

        var started = time.GetTimestamp();
        var availability = await probe.ProbeAsync(cancellationToken);
        if (!availability.BanlistWritable)
        {
            return await UnavailableAsync(
                started,
                errorOutput,
                $"the rules shape is {PlaytestingStateTokens.ToToken(availability.Rules)}, " +
                $"the decks shape is {PlaytestingStateTokens.ToToken(availability.Decks)}, " +
                $"and the catalog shape is {PlaytestingStateTokens.ToToken(availability.Catalog)}",
                cancellationToken);
        }

        var read = await PlaytestImportFiles.ReadAsync(options.Value.ImportDirectory, arguments.File, cancellationToken);
        if (read.Bytes is null)
        {
            return await RefuseAsync(
                read.Refusal == PlaytestImportFileRefusal.TooLarge ? "invalid_input" : "path_refused",
                started,
                errorOutput,
                read.Message!,
                cancellationToken);
        }

        if (!BanlistSnapshotFileReader.TryRead(read.Bytes, out var file, out var invalid))
        {
            return await RefuseAsync("invalid_input", started, errorOutput, invalid, cancellationToken);
        }

        var normalized = file!.Entries.Select(static entry => BanlistNames.Normalize(entry.SourceName)).ToArray();
        if (Array.FindIndex(normalized, static name => name.Length == 0) is var blank and >= 0)
        {
            return await RefuseAsync(
                "invalid_input",
                started,
                errorOutput,
                $"entries[{blank}].sourceName must not be blank",
                cancellationToken);
        }

        var keys = file.Entries
            .Select(static (entry, index) => (entry, index))
            .Where(static pair => !IsCategory(pair.entry))
            .Select(pair => normalized[pair.index])
            .Distinct(StringComparer.Ordinal)
            .ToArray();
        IReadOnlyDictionary<string, IReadOnlyList<CatalogOracleNameMatch>> matches =
            new Dictionary<string, IReadOnlyList<CatalogOracleNameMatch>>(StringComparer.Ordinal);
        if (keys.Length > 0)
        {
            var lookup = await names.LookupAsync(keys, cancellationToken);
            if (lookup is not CatalogOracleNameLookupResult.Available available)
            {
                var state = ((CatalogOracleNameLookupResult.Unavailable)lookup).State;
                return await UnavailableAsync(started, errorOutput, $"the catalog is {CatalogStateTokens.ToToken(state)}", cancellationToken);
            }

            matches = available.MatchesByNameKey;
        }

        var entries = file.Entries
            .Select((entry, index) => Resolve(entry, normalized[index], matches))
            .ToArray();
        var draft = new BanlistSnapshotDraft(
            file.Format,
            file.SourceKind,
            file.SourceUri,
            file.StoredSourceVersion,
            file.Fingerprint,
            file.EffectiveDate,
            entries);

        var written = await writer.InsertAsync(draft, cancellationToken);
        if (written is not BanlistWriteResult.Stored stored)
        {
            return await RefuseAsync(
                "duplicate",
                started,
                errorOutput,
                "a snapshot with this format and source fingerprint was already ingested; no row was added",
                cancellationToken);
        }

        var unresolved = entries.Count(static entry => entry.ResolutionStatus == BanlistResolution.Unresolved);
        var ambiguous = entries.Count(static entry => entry.ResolutionStatus == BanlistResolution.Ambiguous);
        var category = entries.Count(static entry => entry.ResolutionStatus == BanlistResolution.Category);
        DiagnosticEvents.BanlistIngestCompleted(logger, stored.EntryCount, unresolved, ambiguous, category, Elapsed(started));
        await output.WriteLineAsync(
            $"Stored banlist snapshot {stored.SnapshotId}: {stored.EntryCount} entries, {unresolved} unresolved, " +
            $"{ambiguous} ambiguous, {category} category.",
            cancellationToken);
        return PlaytestIngestExitCodes.Completed;
    }

    private static bool IsCategory(BanlistFileEntry entry) =>
        string.Equals(entry.RestrictionKind, BanlistSnapshotFileReader.CategoryRestrictionKind, StringComparison.Ordinal);

    private static BanlistEntryDraft Resolve(
        BanlistFileEntry entry,
        string normalizedName,
        IReadOnlyDictionary<string, IReadOnlyList<CatalogOracleNameMatch>> matches)
    {
        (string Status, Guid? OracleCardId, string? Notes) resolution = IsCategory(entry)
            ? (BanlistResolution.Category, null, CategoryNotes)
            : (matches.TryGetValue(normalizedName, out var found) ? found : []) switch
            {
                [var single] => (BanlistResolution.Resolved, single.OracleCardId, null),
                [] => (BanlistResolution.Unresolved, null, UnresolvedNotes),
                _ => (BanlistResolution.Ambiguous, null, AmbiguousNotes)
            };

        return new BanlistEntryDraft(
            entry.SourceName,
            normalizedName,
            entry.RestrictionKind,
            entry.ConditionText,
            entry.Category,
            resolution.OracleCardId,
            resolution.Status,
            resolution.Notes);
    }

    private async Task<int> UnavailableAsync(long started, TextWriter errorOutput, string detail, CancellationToken cancellationToken)
    {
        DiagnosticEvents.BanlistIngestRefused(logger, "unavailable", Elapsed(started));
        await errorOutput.WriteLineAsync(
            $"{BanlistIngestArguments.Command}: {detail}; no banlist row was written.",
            cancellationToken);
        return PlaytestIngestExitCodes.Unavailable;
    }

    private async Task<int> RefuseAsync(string reason, long started, TextWriter errorOutput, string message, CancellationToken cancellationToken)
    {
        DiagnosticEvents.BanlistIngestRefused(logger, reason, Elapsed(started));
        await errorOutput.WriteLineAsync(
            $"{BanlistIngestArguments.Command}: {message}; nothing was written.",
            cancellationToken);
        return PlaytestIngestExitCodes.Invalid;
    }

    private double Elapsed(long started) => time.GetElapsedTime(started).TotalMilliseconds;
}

/// <summary>Banlist name normalization, shared by every entry.</summary>
internal static partial class BanlistNames
{
    /// <summary>
    /// Trims Unicode whitespace, case-folds with the Catalog's full Unicode lowercasing, and
    /// collapses each run of Unicode whitespace to one space: the key the Catalog name lookup
    /// expects.
    /// </summary>
    public static string Normalize(string name)
    {
        ArgumentNullException.ThrowIfNull(name);

        return Whitespace().Replace(TextCaseMapping.Downcase(name.Trim()), " ");
    }

    [GeneratedRegex(@"\s+", RegexOptions.CultureInvariant)]
    private static partial Regex Whitespace();
}
