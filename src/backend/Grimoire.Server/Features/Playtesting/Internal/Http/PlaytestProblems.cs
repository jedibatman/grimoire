namespace Grimoire.Server.Features.Playtesting.Internal.Http;

/// <summary>
/// Fixed Problem Details <c>type</c> URNs and members of the <c>/app-api/playtests/**</c>
/// routes. The shared <c>deck-not-found</c>, <c>decks-unavailable</c>, <c>validation</c>,
/// <c>antiforgery</c>, <c>unauthenticated</c>, <c>principal-changed</c>, and
/// <c>payload-too-large</c> types also apply.
/// </summary>
internal static class PlaytestProblemTypes
{
    /// <summary>
    /// <c>404</c>: an unknown, expired, deleted, evicted, or foreign session, or a malformed
    /// identifier, with one body for all of them.
    /// </summary>
    public const string SessionNotFound = "urn:grimoire:problem:playtest-session-not-found";

    /// <summary><c>422</c>: a start on a blocked table, with the <see cref="ReadinessMember"/> member.</summary>
    public const string NotReady = "urn:grimoire:problem:playtest-not-ready";

    /// <summary><c>409</c>: the pre-action freshness check removed the session; <see cref="StaleDeckIdsMember"/>.</summary>
    public const string Stale = "urn:grimoire:problem:playtest-stale";

    /// <summary><c>409</c>: an expected hash mismatch or a gate timeout; <see cref="CurrentMember"/> holds the current read model.</summary>
    public const string StateConflict = "urn:grimoire:problem:playtest-state-conflict";

    /// <summary><c>409</c>: a command identifier reused with a different body.</summary>
    public const string CommandReused = "urn:grimoire:problem:playtest-command-reused";

    /// <summary><c>422</c>: an unknown action, a rejected choice, or a rules error; <see cref="ReasonMember"/> holds the code.</summary>
    public const string ActionRejected = "urn:grimoire:problem:playtest-action-rejected";

    /// <summary><c>503</c>: the global session cap, with <c>Retry-After</c>.</summary>
    public const string Capacity = "urn:grimoire:problem:playtest-capacity";

    /// <summary><c>503</c>: the rules shape is missing or mismatched; <see cref="StateMember"/> is <c>absent</c> or <c>incompatible</c>.</summary>
    public const string Unavailable = "urn:grimoire:problem:playtest-unavailable";

    /// <summary>The not-ready member carrying the readiness report.</summary>
    public const string ReadinessMember = "readiness";

    /// <summary>The stale member carrying the stale deck identifiers, sorted.</summary>
    public const string StaleDeckIdsMember = "staleDeckIds";

    /// <summary>The state-conflict member carrying the current read model.</summary>
    public const string CurrentMember = "current";

    /// <summary>The action-rejected member carrying the reason code.</summary>
    public const string ReasonMember = "reason";

    /// <summary>The unavailable member carrying the state token.</summary>
    public const string StateMember = "playtestState";

    /// <summary>The continue command's reason when nothing waits on an AI seat after a budget stop.</summary>
    public const string NothingToAdvance = "nothing_to_advance";

    /// <summary>The seconds a capacity answer asks the browser to wait.</summary>
    public const int CapacityRetryAfterSeconds = 60;
}
