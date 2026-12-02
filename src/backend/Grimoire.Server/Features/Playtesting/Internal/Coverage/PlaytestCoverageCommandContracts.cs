using System.Collections.Immutable;
using System.Diagnostics;
using Grimoire.Server.Infrastructure.Diagnostics;
using Grimoire.Server.Infrastructure.Persistence;
using Grimoire.Server.Infrastructure.Persistence.Database;

namespace Grimoire.Server.Features.Playtesting.Internal.Coverage;

/// <summary>
/// The parsed arguments of the read-only <c>playtest-coverage</c> mode: one selected table or
/// the Commander-legal catalog, and whether stdout carries the report JSON. Usage errors name
/// only the command and the flag, never a value.
/// </summary>
internal abstract record PlaytestCoverageArguments
{
    public const string Command = "playtest-coverage";
    public const string UserEmailFlag = "--user-email";
    public const string HumanDeckIdFlag = "--human-deck-id";
    public const string OpponentDeckIdFlag = "--opponent-deck-id";
    public const string CommanderCatalogFlag = "--commander-catalog";

    /// <summary>The bare flag the operator wrapper forwards in place of <c>--json &lt;path&gt;</c>.</summary>
    public const string JsonFlag = "--json";

    public const int OpponentCount = 3;

    private PlaytestCoverageArguments(bool json)
    {
        Json = json;
    }

    /// <summary>
    /// With <c>--json</c>, stdout carries only the report JSON and the compact summary goes
    /// to stderr; without it, stdout carries the compact summary.
    /// </summary>
    public bool Json { get; }

    /// <summary>
    /// A selected table. The opponent identifiers stay as given, in order, so the same
    /// request checks as a start reports a malformed one.
    /// </summary>
    public sealed record SelectedTable(
        string UserEmail,
        Guid HumanDeckId,
        ImmutableArray<string> OpponentDeckIds,
        bool Json) : PlaytestCoverageArguments(Json);

    /// <summary>Every Oracle card whose stored Commander legality is legal.</summary>
    public sealed record CommanderCatalog(bool Json) : PlaytestCoverageArguments(Json);

    /// <summary>
    /// Parses <c>--user-email &lt;e&gt; --human-deck-id &lt;id&gt; --opponent-deck-id &lt;id&gt;</c>
    /// three times, or <c>--commander-catalog</c>, either with an optional bare <c>--json</c>.
    /// Flags match case-insensitively and take <c>--flag value</c> or <c>--flag=value</c>.
    /// </summary>
    public static bool TryParse(
        IReadOnlyList<string> arguments,
        out PlaytestCoverageArguments? parsed,
        out string? error)
    {
        ArgumentNullException.ThrowIfNull(arguments);
        parsed = null;
        error = null;

        string? email = null;
        string? humanDeckId = null;
        var opponents = ImmutableArray.CreateBuilder<string>();
        var catalog = false;
        var json = false;

        for (var index = 0; index < arguments.Count; index++)
        {
            var argument = arguments[index];
            var separator = argument.IndexOf('=', StringComparison.Ordinal);
            var flag = separator < 0 ? argument : argument[..separator];

            if (Is(flag, CommanderCatalogFlag) || Is(flag, JsonFlag))
            {
                if (separator >= 0)
                {
                    return Fail($"{flag.ToLowerInvariant()} takes no value.", out error);
                }

                if (Is(flag, CommanderCatalogFlag) ? catalog : json)
                {
                    return Fail($"{flag.ToLowerInvariant()} may appear once.", out error);
                }

                if (Is(flag, CommanderCatalogFlag))
                {
                    catalog = true;
                }
                else
                {
                    json = true;
                }

                continue;
            }

            var known = Is(flag, UserEmailFlag) || Is(flag, HumanDeckIdFlag) || Is(flag, OpponentDeckIdFlag);
            if (!known)
            {
                return Fail($"{Command} takes {UserEmailFlag}, {HumanDeckIdFlag}, {OpponentDeckIdFlag}, {CommanderCatalogFlag}, and {JsonFlag} only.", out error);
            }

            string? value;
            if (separator >= 0)
            {
                value = argument[(separator + 1)..];
            }
            else if (index + 1 < arguments.Count && !arguments[index + 1].StartsWith('-'))
            {
                value = arguments[++index];
            }
            else
            {
                value = null;
            }

            var name = flag.ToLowerInvariant();
            if (string.IsNullOrWhiteSpace(value))
            {
                return Fail($"{name} needs a value.", out error);
            }

            if (Is(flag, OpponentDeckIdFlag))
            {
                opponents.Add(value);
            }
            else if ((Is(flag, UserEmailFlag) ? email : humanDeckId) is not null)
            {
                return Fail($"{name} may appear once.", out error);
            }
            else if (Is(flag, UserEmailFlag))
            {
                email = value;
            }
            else
            {
                humanDeckId = value;
            }
        }

        var tableFlags = email is not null || humanDeckId is not null || opponents.Count > 0;
        if (catalog)
        {
            if (tableFlags)
            {
                return Fail($"{CommanderCatalogFlag} takes no table flags.", out error);
            }

            parsed = new CommanderCatalog(json);
            return true;
        }

        if (email is null || humanDeckId is null)
        {
            return Fail($"{Command} needs {UserEmailFlag} and {HumanDeckIdFlag}, or {CommanderCatalogFlag}.", out error);
        }

        if (!Guid.TryParse(humanDeckId, out var deckId))
        {
            return Fail($"{HumanDeckIdFlag} must be a deck identifier.", out error);
        }

        if (opponents.Count != OpponentCount)
        {
            return Fail($"{OpponentDeckIdFlag} must appear exactly {OpponentCount} times.", out error);
        }

        parsed = new SelectedTable(email.Trim(), deckId, opponents.ToImmutable(), json);
        return true;
    }

    private static bool Is(string flag, string expected) =>
        string.Equals(flag, expected, StringComparison.OrdinalIgnoreCase);

    private static bool Fail(string message, out string? error)
    {
        error = message;
        return false;
    }
}

/// <summary>
/// The <c>playtest-coverage</c> mode, run behind the one-shot guard with read-only database
/// sessions. Exit codes: <c>0</c> the report was printed; <c>2</c> the table request was
/// refused (no user with that email, the human deck not found, or an opponent check failed);
/// <c>3</c> a dependency (the <c>decks</c>, <c>catalog</c>, or <c>rules</c> shape) is
/// unavailable. It writes no database row and no file.
/// </summary>
internal interface IPlaytestCoverageCommand
{
    Task<int> RunAsync(
        PlaytestCoverageArguments arguments,
        TextWriter standardOutput,
        TextWriter standardError,
        CancellationToken cancellationToken);
}

/// <summary>
/// The <see cref="PlaytestCoverageModeCommand"/> the composition root runs: it parses the
/// mode's arguments before touching the database (exit <c>2</c>), runs the one-shot guard
/// (exit <c>3</c> when it refuses the database), and hands the parsed arguments to
/// <see cref="IPlaytestCoverageCommand"/>. The composition root loads the process's card
/// support before it invokes the runner, so the runner reads no Catalog contract itself.
/// </summary>
internal sealed class PlaytestCoverageModeRunner(
    OneShotGuard guard,
    IServiceProvider services,
    ILogger<PlaytestCoverageModeRunner> logger)
{
    public async Task<int> RunAsync(
        IReadOnlyList<string> arguments,
        TextWriter standardOutput,
        TextWriter standardError,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(standardError);
        var started = Stopwatch.GetTimestamp();
        if (!PlaytestCoverageArguments.TryParse(arguments, out var parsed, out var error))
        {
            await standardError.WriteLineAsync($"{PlaytestCoverageArguments.Command}: {error}".AsMemory(), cancellationToken);
            return 2;
        }

        try
        {
            await guard.RunAsync(cancellationToken);
        }
        catch (DatabaseRefusedException)
        {
            DiagnosticEvents.PlaytestCoverageRefused(
                logger,
                parsed is PlaytestCoverageArguments.CommanderCatalog ? "catalog" : "table",
                "unavailable",
                Stopwatch.GetElapsedTime(started).TotalMilliseconds);
            await standardError.WriteLineAsync($"{PlaytestCoverageArguments.Command}: the database is unavailable.".AsMemory(), cancellationToken);
            return 3;
        }

        return await services
            .GetRequiredService<IPlaytestCoverageCommand>()
            .RunAsync(parsed!, standardOutput, standardError, cancellationToken);
    }
}
