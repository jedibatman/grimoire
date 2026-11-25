using System.Globalization;
using Grimoire.Server.Features.Catalog.Contracts;
using Grimoire.Server.Features.Decks.Contracts;
using Grimoire.Server.Features.Playtesting.Internal.Persistence;
using Grimoire.Server.Http;

namespace Grimoire.Server.Features.Playtesting.Internal.Http;

/// <summary>
/// The shared Problem types a playtest route also answers. Decks and Catalog own these URNs and
/// members; their constants are internal to those features, so the values are repeated here.
/// </summary>
internal static class PlaytestSharedProblemTypes
{
    /// <summary><c>404</c>: a missing, foreign, or malformed route deck, indistinguishably.</summary>
    public const string DeckNotFound = "urn:grimoire:problem:deck-not-found";

    /// <summary><c>503</c>: a Decks contract answered unavailable; carries <see cref="DecksStateMember"/>.</summary>
    public const string DecksUnavailable = "urn:grimoire:problem:decks-unavailable";

    /// <summary><c>503</c>: the catalog facts could not be read; carries <see cref="CatalogStateMember"/>.</summary>
    public const string CatalogUnavailable = "urn:grimoire:problem:catalog-unavailable";

    public const string DecksStateMember = "decksState";
    public const string CatalogStateMember = "catalogState";
}

/// <summary>The fixed failure texts. None carries caller input, an identifier, or a data value.</summary>
internal static class PlaytestFailureText
{
    public const string SessionNotFoundTitle = "This playtest has ended. Check readiness and start again.";
    public const string NotReadyTitle = "The playtest table is not ready.";
    public const string StaleTitle = "A selected deck changed. Check readiness and start again.";
    public const string StateConflictTitle = "The playtest moved on. Review the table and try again.";
    public const string CommandReusedTitle = "This command was already used for another request.";
    public const string ActionRejectedTitle = "The action was rejected.";
    public const string CapacityTitle = "Too many playtests are running. Try again later.";
    public const string UnavailableTitle = "Playtesting is unavailable.";
    public const string DeckNotFoundTitle = "The deck was not found.";
    public const string DecksUnavailableTitle = "Decks are unavailable.";
    public const string CatalogUnavailableTitle = "The catalog is unavailable.";
    public const string InvalidRequestTitle = "The playtest request is invalid.";
    public const string PayloadTooLargeTitle = "The request body is too large.";
}

/// <summary>The browser answers of <c>/app-api/playtests/**</c>, each a Problem Details body with the app-api instance.</summary>
internal static class PlaytestAnswers
{
    /// <summary>
    /// The one answer for an unknown, expired, deleted, evicted, foreign, or malformed session:
    /// the same status, type, title, and members in every case.
    /// </summary>
    public static IResult SessionNotFound() =>
        Problem(StatusCodes.Status404NotFound, PlaytestFailureText.SessionNotFoundTitle, PlaytestProblemTypes.SessionNotFound);

    public static IResult NotReady(PlaytestReadinessResponse readiness) =>
        Problem(
            StatusCodes.Status422UnprocessableEntity,
            PlaytestFailureText.NotReadyTitle,
            PlaytestProblemTypes.NotReady,
            PlaytestProblemTypes.ReadinessMember,
            readiness);

    /// <summary>The stale deck identifiers, sorted, as the freshness check gives them.</summary>
    public static IResult Stale(IReadOnlyList<Guid> staleDeckIds) =>
        Problem(
            StatusCodes.Status409Conflict,
            PlaytestFailureText.StaleTitle,
            PlaytestProblemTypes.Stale,
            PlaytestProblemTypes.StaleDeckIdsMember,
            staleDeckIds);

    public static IResult StateConflict(PlaytestSessionResponse current) =>
        Problem(
            StatusCodes.Status409Conflict,
            PlaytestFailureText.StateConflictTitle,
            PlaytestProblemTypes.StateConflict,
            PlaytestProblemTypes.CurrentMember,
            current);

    public static IResult CommandReused() =>
        Problem(StatusCodes.Status409Conflict, PlaytestFailureText.CommandReusedTitle, PlaytestProblemTypes.CommandReused);

    /// <summary>The reason is a closed code: a rules error code or <c>nothing_to_advance</c>.</summary>
    public static IResult ActionRejected(string reason) =>
        Problem(
            StatusCodes.Status422UnprocessableEntity,
            PlaytestFailureText.ActionRejectedTitle,
            PlaytestProblemTypes.ActionRejected,
            PlaytestProblemTypes.ReasonMember,
            reason);

    /// <summary>The global cap, with <c>Retry-After</c> in whole seconds and never below the design's 60.</summary>
    public static IResult Capacity(HttpContext context, TimeSpan retryAfter)
    {
        ArgumentNullException.ThrowIfNull(context);
        var seconds = Math.Max(PlaytestProblemTypes.CapacityRetryAfterSeconds, (int)Math.Ceiling(retryAfter.TotalSeconds));
        context.Response.Headers.RetryAfter = seconds.ToString(CultureInfo.InvariantCulture);
        return Problem(StatusCodes.Status503ServiceUnavailable, PlaytestFailureText.CapacityTitle, PlaytestProblemTypes.Capacity);
    }

    public static IResult Unavailable(PlaytestingState state) =>
        Problem(
            StatusCodes.Status503ServiceUnavailable,
            PlaytestFailureText.UnavailableTitle,
            PlaytestProblemTypes.Unavailable,
            PlaytestProblemTypes.StateMember,
            PlaytestingStateTokens.ToToken(state));

    public static IResult DeckNotFound() =>
        Problem(StatusCodes.Status404NotFound, PlaytestFailureText.DeckNotFoundTitle, PlaytestSharedProblemTypes.DeckNotFound);

    public static IResult DecksUnavailable(DecksState state) =>
        Problem(
            StatusCodes.Status503ServiceUnavailable,
            PlaytestFailureText.DecksUnavailableTitle,
            PlaytestSharedProblemTypes.DecksUnavailable,
            PlaytestSharedProblemTypes.DecksStateMember,
            DecksStateTokens.ToToken(state));

    public static IResult CatalogUnavailable(CatalogState state) =>
        Problem(
            StatusCodes.Status503ServiceUnavailable,
            PlaytestFailureText.CatalogUnavailableTitle,
            PlaytestSharedProblemTypes.CatalogUnavailable,
            PlaytestSharedProblemTypes.CatalogStateMember,
            CatalogStateTokens.ToToken(state));

    public static IResult PayloadTooLarge() =>
        Problem(StatusCodes.Status413PayloadTooLarge, PlaytestFailureText.PayloadTooLargeTitle, ProblemTypes.PayloadTooLarge);

    /// <summary>The existing validation Problem, keyed by the camelCase request member.</summary>
    public static IResult Invalid(IReadOnlyDictionary<string, IReadOnlyList<string>> errors)
    {
        ArgumentNullException.ThrowIfNull(errors);
        return ProblemResults.ValidationProblem(
            errors.ToDictionary(static entry => entry.Key, static entry => entry.Value.ToArray(), StringComparer.Ordinal),
            PlaytestFailureText.InvalidRequestTitle,
            ProblemTypes.Validation,
            ProblemDetailsInstances.AppApi);
    }

    /// <summary>One opponent-request refusal, keyed <c>opponentDeckIds</c> with the readiness message.</summary>
    public static IResult InvalidOpponents(string message) =>
        Invalid(new Dictionary<string, IReadOnlyList<string>>(StringComparer.Ordinal)
        {
            [PlaytestRequestFields.OpponentDeckIds] = [message],
        });

    private static IResult Problem(int status, string title, string type) =>
        ProblemResults.Problem(status, title, type, ProblemDetailsInstances.AppApi);

    private static IResult Problem(int status, string title, string type, string member, object value) =>
        ProblemResults.Problem(
            status,
            title,
            type,
            ProblemDetailsInstances.AppApi,
            new Dictionary<string, object?>(StringComparer.Ordinal) { [member] = value });
}

// The documented Problem bodies of the application document. The identity-unavailable 503 and
// the shared 503s carry only the first five members, so every extra member is optional.

/// <summary>Documents a playtest <c>404</c>, <c>409</c> without a member, and the shared bodies.</summary>
internal sealed record PlaytestProblem(string Type, string Title, int Status, string Instance, string TraceId);

/// <summary>Documents the <c>playtest-not-ready</c> <c>422</c> and the <c>playtest-action-rejected</c> <c>422</c>.</summary>
internal sealed record PlaytestUnprocessableProblem(string Type, string Title, int Status, string Instance, string TraceId)
{
    /// <summary>Present only on <c>playtest-not-ready</c>: the blocked table's report.</summary>
    public PlaytestReadinessResponse? Readiness { get; init; }

    /// <summary>Present only on <c>playtest-action-rejected</c>: the rules error code or <c>nothing_to_advance</c>.</summary>
    public string? Reason { get; init; }
}

/// <summary>Documents the <c>409</c> bodies: <c>playtest-stale</c>, <c>playtest-state-conflict</c>, <c>playtest-command-reused</c>, and <c>principal-changed</c>.</summary>
internal sealed record PlaytestConflictProblem(string Type, string Title, int Status, string Instance, string TraceId)
{
    /// <summary>Present only on <c>playtest-stale</c>: the changed decks, sorted.</summary>
    public IReadOnlyList<Guid>? StaleDeckIds { get; init; }

    /// <summary>Present only on <c>playtest-state-conflict</c>: the current read model.</summary>
    public PlaytestSessionResponse? Current { get; init; }
}

/// <summary>Documents the <c>503</c> bodies; each state member is present only on its own type.</summary>
internal sealed record PlaytestUnavailableProblem(string Type, string Title, int Status, string Instance, string TraceId)
{
    /// <summary><c>playtest-unavailable</c>: <c>absent</c> or <c>incompatible</c>.</summary>
    public string? PlaytestState { get; init; }

    /// <summary><c>decks-unavailable</c>: <c>absent</c> or <c>incompatible</c>.</summary>
    public string? DecksState { get; init; }

    /// <summary><c>catalog-unavailable</c>: <c>absent</c> or <c>incompatible</c>.</summary>
    public string? CatalogState { get; init; }
}
