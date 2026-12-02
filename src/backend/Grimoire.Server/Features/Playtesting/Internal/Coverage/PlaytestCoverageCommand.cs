using System.Collections.Immutable;
using System.Diagnostics;
using Grimoire.GameRules.Canonical;
using Grimoire.Server.Features.Accounts.Contracts;
using Grimoire.Server.Features.Catalog.Contracts;
using Grimoire.Server.Features.Decks.Contracts;
using Grimoire.Server.Features.Playtesting.Internal.Adapter;
using Grimoire.Server.Features.Playtesting.Internal.Persistence;
using Grimoire.Server.Features.Playtesting.Internal.Readiness;
using Grimoire.Server.Infrastructure.Diagnostics;

namespace Grimoire.Server.Features.Playtesting.Internal.Coverage;

/// <summary>The exit codes of the <c>playtest-coverage</c> mode.</summary>
internal static class PlaytestCoverageExitCodes
{
    /// <summary>The report was printed.</summary>
    public const int Completed = 0;

    /// <summary>A usage error, or a refused table request.</summary>
    public const int Refused = 2;

    /// <summary>The database, or the <c>decks</c>, <c>catalog</c>, or <c>rules</c> shape, is unavailable.</summary>
    public const int Unavailable = 3;
}

/// <summary>The mode and refusal tokens of the <c>2190</c>–<c>2191</c> events.</summary>
internal static class PlaytestCoverageTokens
{
    public const string TableMode = "table";
    public const string CatalogMode = "catalog";

    /// <summary>No user has the given email.</summary>
    public const string InvalidInput = "invalid_input";

    /// <summary>The human deck is missing or not the user's.</summary>
    public const string DeckNotFound = "deck_not_found";

    /// <summary>One of the opponent checks failed.</summary>
    public const string OpponentsInvalid = "opponents_invalid";

    /// <summary>A dependency could not be read.</summary>
    public const string Unavailable = "unavailable";
}

/// <summary>
/// The read-only <c>playtest-coverage</c> command, run after the one-shot guard with read-only
/// database sessions. It writes no row and no file: the report goes to standard output and
/// everything else to standard error.
/// </summary>
/// <remarks>
/// <para>
/// Selected-table mode finds the user by email through the Accounts directory, derives the seed
/// from the deck identifiers with <see cref="PlaytestFingerprints.CoverageSeedTag"/>, and runs
/// the same preparation as a start (<see cref="IPlaytestReadiness.PrepareAsync"/>), so the
/// request checks, the readiness report, and the table are a start's. No game is played, so the
/// seed need not be secret; it is still never printed or logged.
/// </para>
/// <para>
/// Catalog mode streams every Commander-legal Oracle card through
/// <see cref="ICatalogCommanderLegalCards"/>, maps each card as the adapter does, decides its
/// support in batches through <see cref="ICardCapabilitySupport.Decide"/>, and computes one
/// capability version over every card. <c>Program</c> loads the support manifest before the
/// command runs.
/// </para>
/// <para>
/// Both modes report outcomes through events <c>2190</c> and <c>2191</c>. In table mode, event
/// <c>2190</c>'s <c>cardCount</c> is the table's distinct cards while its <c>unsupportedCount</c>
/// is the per-seat sum the summary prints, so a card in several decks counts once in the first
/// and once per deck in the second, and <c>unsupportedCount</c> can exceed <c>cardCount</c>. The
/// table mode also reports a prepared or refused preparation through the readiness events on
/// the <c>playtest_coverage</c> route. No event carries an email, a deck or card, a seed, or a
/// fingerprint.
/// </para>
/// </remarks>
internal sealed class PlaytestCoverageCommand(
    IAccountAccessDirectory accounts,
    IPlaytestReadiness readiness,
    ICatalogCommanderLegalCards catalogCards,
    IPlaytestAdapter adapter,
    ICardCapabilitySupport capabilitySupport,
    ILogger<PlaytestCoverageCommand> logger) : IPlaytestCoverageCommand
{
    private const string Prefix = PlaytestCoverageArguments.Command + ": ";

    /// <summary>
    /// The selected table's seed: the coverage seed tag over the human deck identifier and the
    /// opponent identifiers in request order, each in its hyphenated lowercase form when it is
    /// one, else as sent.
    /// </summary>
    public static string SeedFor(Guid humanDeckId, ImmutableArray<string> opponentDeckIds) =>
        CanonicalHash.Compute(
            PlaytestFingerprints.CoverageSeedTag,
            [
                PlaytestDeckMapping.Text(humanDeckId),
                .. (opponentDeckIds.IsDefault ? ImmutableArray<string>.Empty : opponentDeckIds).Select(static id =>
                    (RulesValue)(Guid.TryParseExact(id, "D", out var parsed) ? PlaytestDeckMapping.Text(parsed) : id)),
            ]);

    public Task<int> RunAsync(
        PlaytestCoverageArguments arguments,
        TextWriter standardOutput,
        TextWriter standardError,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(arguments);
        ArgumentNullException.ThrowIfNull(standardOutput);
        ArgumentNullException.ThrowIfNull(standardError);
        return arguments switch
        {
            PlaytestCoverageArguments.SelectedTable table => RunTableAsync(table, standardOutput, standardError, cancellationToken),
            PlaytestCoverageArguments.CommanderCatalog catalog => RunCatalogAsync(catalog, standardOutput, standardError, cancellationToken),
            // Never the arguments themselves: they print the email and the deck identifiers.
            _ => throw new ArgumentOutOfRangeException(nameof(arguments)),
        };
    }

    private async Task<int> RunTableAsync(
        PlaytestCoverageArguments.SelectedTable arguments,
        TextWriter standardOutput,
        TextWriter standardError,
        CancellationToken cancellationToken)
    {
        var started = Stopwatch.GetTimestamp();
        var user = await accounts.FindByEmailAsync(arguments.UserEmail, cancellationToken);
        if (user is null)
        {
            return await RefuseAsync(
                PlaytestCoverageTokens.TableMode,
                PlaytestCoverageTokens.InvalidInput,
                PlaytestCoverageExitCodes.Refused,
                "no user has that email.",
                started,
                standardError,
                cancellationToken);
        }

        var request = new PlaytestTableRequest(arguments.HumanDeckId, arguments.OpponentDeckIds);
        var preparation = await readiness.PrepareAsync(
            user.UserId,
            request,
            SeedFor(arguments.HumanDeckId, arguments.OpponentDeckIds),
            cancellationToken);

        switch (preparation)
        {
            case PlaytestPreparation.Prepared prepared:
                PlaytestReadinessDiagnostics.Preparation(logger, PlaytestReadinessDiagnostics.CoverageRoute, prepared, Elapsed(started));
                var coverage = PlaytestCoverageReports.ForTable(prepared);
                await WriteAsync(
                    arguments.Json ? target => PlaytestCoverageOutput.WriteJson(coverage, target) : null,
                    PlaytestCoverageOutput.Summary(coverage),
                    standardOutput,
                    standardError,
                    cancellationToken);
                DiagnosticEvents.PlaytestCoverageCompleted(
                    logger,
                    PlaytestCoverageTokens.TableMode,
                    coverage.CardCount,
                    coverage.UnsupportedCardCount,
                    coverage.RequirementGroupCount,
                    Elapsed(started));
                return PlaytestCoverageExitCodes.Completed;

            case PlaytestPreparation.DeckNotFound:
                PlaytestReadinessDiagnostics.Preparation(logger, PlaytestReadinessDiagnostics.CoverageRoute, preparation, Elapsed(started));
                return await RefuseAsync(
                    PlaytestCoverageTokens.TableMode,
                    PlaytestCoverageTokens.DeckNotFound,
                    PlaytestCoverageExitCodes.Refused,
                    "the human deck was not found for that user.",
                    started,
                    standardError,
                    cancellationToken);

            case PlaytestPreparation.RequestInvalid invalid:
                PlaytestReadinessDiagnostics.Preparation(logger, PlaytestReadinessDiagnostics.CoverageRoute, preparation, Elapsed(started));
                return await RefuseAsync(
                    PlaytestCoverageTokens.TableMode,
                    PlaytestCoverageTokens.OpponentsInvalid,
                    PlaytestCoverageExitCodes.Refused,
                    invalid.Message,
                    started,
                    standardError,
                    cancellationToken);

            case PlaytestPreparation.DecksUnavailable decks:
                return await UnavailableAsync(
                    PlaytestCoverageTokens.TableMode,
                    PlaytestReadinessDiagnostics.DecksDependency,
                    DecksStateTokens.ToToken(decks.State),
                    started,
                    standardError,
                    cancellationToken);

            case PlaytestPreparation.CatalogUnavailable catalog:
                return await UnavailableAsync(
                    PlaytestCoverageTokens.TableMode,
                    PlaytestReadinessDiagnostics.CatalogDependency,
                    CatalogStateTokens.ToToken(catalog.State),
                    started,
                    standardError,
                    cancellationToken);

            case PlaytestPreparation.RulesUnavailable rules:
                return await UnavailableAsync(
                    PlaytestCoverageTokens.TableMode,
                    PlaytestReadinessDiagnostics.RulesDependency,
                    PlaytestingStateTokens.ToToken(rules.State),
                    started,
                    standardError,
                    cancellationToken);

            default:
                throw new InvalidOperationException("Unknown preparation result.");
        }
    }

    private async Task<int> RunCatalogAsync(
        PlaytestCoverageArguments.CommanderCatalog arguments,
        TextWriter standardOutput,
        TextWriter standardError,
        CancellationToken cancellationToken)
    {
        var started = Stopwatch.GetTimestamp();
        var builder = new PlaytestCatalogCoverageBuilder(capabilitySupport);
        var result = await catalogCards.ReadAsync(
            (facts, _) =>
            {
                builder.Add(adapter.MapFacts(facts));
                return ValueTask.CompletedTask;
            },
            cancellationToken);

        switch (result)
        {
            case CatalogCommanderLegalCardsResult.Completed:
                var coverage = builder.Build();
                await WriteAsync(
                    arguments.Json ? target => PlaytestCoverageOutput.WriteJson(coverage, target) : null,
                    PlaytestCoverageOutput.Summary(coverage),
                    standardOutput,
                    standardError,
                    cancellationToken);
                DiagnosticEvents.PlaytestCoverageCompleted(
                    logger,
                    PlaytestCoverageTokens.CatalogMode,
                    coverage.CardCount,
                    coverage.UnsupportedCards.Length,
                    coverage.RequirementGroups.Length,
                    Elapsed(started));
                return PlaytestCoverageExitCodes.Completed;

            case CatalogCommanderLegalCardsResult.Unavailable unavailable:
                return await UnavailableAsync(
                    PlaytestCoverageTokens.CatalogMode,
                    PlaytestReadinessDiagnostics.CatalogDependency,
                    CatalogStateTokens.ToToken(unavailable.State),
                    started,
                    standardError,
                    cancellationToken);

            default:
                throw new InvalidOperationException("Unknown catalog stream result.");
        }
    }

    /// <summary>
    /// With <c>--json</c> (<paramref name="writeReport"/> set), standard output carries only the
    /// report JSON, written in chunks as it is serialized and ended with a line break, and the
    /// summary goes to standard error; without it, no JSON is built and standard output carries
    /// the summary.
    /// </summary>
    private static async Task WriteAsync(
        Action<TextWriter>? writeReport,
        ImmutableArray<string> summary,
        TextWriter standardOutput,
        TextWriter standardError,
        CancellationToken cancellationToken)
    {
        if (writeReport is not null)
        {
            writeReport(standardOutput);
            await standardOutput.WriteLineAsync(ReadOnlyMemory<char>.Empty, cancellationToken);
        }

        var summaryWriter = writeReport is not null ? standardError : standardOutput;
        foreach (var line in summary)
        {
            await summaryWriter.WriteLineAsync(line.AsMemory(), cancellationToken);
        }

        await standardOutput.FlushAsync(cancellationToken);
        await standardError.FlushAsync(cancellationToken);
    }

    private Task<int> UnavailableAsync(
        string mode,
        string dependency,
        string state,
        long started,
        TextWriter standardError,
        CancellationToken cancellationToken) =>
        RefuseAsync(
            mode,
            PlaytestCoverageTokens.Unavailable,
            PlaytestCoverageExitCodes.Unavailable,
            $"the {dependency} dependency is {state}.",
            started,
            standardError,
            cancellationToken);

    private async Task<int> RefuseAsync(
        string mode,
        string reason,
        int exitCode,
        string message,
        long started,
        TextWriter standardError,
        CancellationToken cancellationToken)
    {
        DiagnosticEvents.PlaytestCoverageRefused(logger, mode, reason, Elapsed(started));
        await standardError.WriteLineAsync((Prefix + message).AsMemory(), cancellationToken);
        return exitCode;
    }

    private static double Elapsed(long started) => Stopwatch.GetElapsedTime(started).TotalMilliseconds;
}
