using Grimoire.GameRules.Glossary;
using Grimoire.Server.Http;

namespace Grimoire.Server.Features.Playtesting.Internal.Glossary;

/// <summary>
/// Fixed Problem Details <c>type</c> URNs and members of the <c>/app-api/rules/mtg/mechanics</c>
/// routes. The shared <c>validation</c>, <c>unauthenticated</c>, and <c>identity-unavailable</c>
/// types also apply. No glossary operation answers <c>503</c> for its own data.
/// </summary>
internal static class GlossaryProblemTypes
{
    /// <summary>
    /// <c>404</c>: an identifier that names no mechanic of the edition read, including a malformed
    /// one and any identifier while the rules state is not <c>available</c>; carries
    /// <see cref="RulesStateMember"/>.
    /// </summary>
    public const string MechanicNotFound = "urn:grimoire:problem:mechanic-not-found";

    /// <summary>The not-found member carrying the rules state token.</summary>
    public const string RulesStateMember = "rulesState";
}

/// <summary>The fixed failure texts. None carries caller input, an identifier, or rule text.</summary>
internal static class GlossaryFailureText
{
    public const string MechanicNotFoundTitle = "The mechanic was not found.";
    public const string InvalidRequestTitle = "The glossary request is invalid.";

    public static readonly string QueryTooLong =
        $"Search text must be at most {MechanicGlossary.MaxQueryCodePoints} characters after trimming, given once.";

    public const string InvalidKind = "kind must be keyword_ability or keyword_action, given once.";

    public const string InvalidEngineStatus =
        "engine_status must be implemented, partial, no_capability_needed, or not_implemented, given once.";
}

/// <summary>The browser answers of the glossary routes, each a Problem Details body with the app-api instance.</summary>
internal static class GlossaryAnswers
{
    /// <summary>The one answer for an unknown or malformed identifier, with the rules state of the edition read.</summary>
    public static IResult MechanicNotFound(GlossaryRulesState rulesState) =>
        ProblemResults.Problem(
            StatusCodes.Status404NotFound,
            GlossaryFailureText.MechanicNotFoundTitle,
            GlossaryProblemTypes.MechanicNotFound,
            ProblemDetailsInstances.AppApi,
            new Dictionary<string, object?>(StringComparer.Ordinal)
            {
                [GlossaryProblemTypes.RulesStateMember] = GlossaryNames.NameOf(rulesState),
            });

    /// <summary>The existing validation Problem, keyed by the refused query key, as the catalog list answers it.</summary>
    public static IResult Invalid(string key, string message) =>
        ProblemResults.ValidationProblem(
            new Dictionary<string, string[]>(StringComparer.Ordinal) { [key] = [message] },
            GlossaryFailureText.InvalidRequestTitle,
            ProblemTypes.Validation,
            ProblemDetailsInstances.AppApi);
}

/// <summary>Documents the <c>mechanic-not-found</c> <c>404</c> of the application document.</summary>
internal sealed record GlossaryNotFoundProblem(
    string Type,
    string Title,
    int Status,
    string Instance,
    string TraceId,
    GlossaryRulesStateToken RulesState);
