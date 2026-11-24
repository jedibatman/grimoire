using Grimoire.Server.Features.Decks.Contracts;
using Grimoire.Server.Features.Decks.Internal.Import.Preview;
using Grimoire.Server.Http;

namespace Grimoire.Server.Features.Decks.Internal.Http;

/// <summary>The fixed Problem Details <c>type</c> URNs and members of <c>/app-api/decks/**</c>.</summary>
internal static class DeckProblemTypes
{
    /// <summary><c>503</c>: the deck feature is unavailable; carries <see cref="StateMember"/>.</summary>
    public const string Unavailable = "urn:grimoire:problem:decks-unavailable";

    /// <summary><c>404</c>: a missing deck, another owner's deck, or a malformed deck identifier, indistinguishably.</summary>
    public const string DeckNotFound = "urn:grimoire:problem:deck-not-found";

    /// <summary><c>404</c>: an entry or commander identifier that names nothing in the addressed owned deck.</summary>
    public const string ItemNotFound = "urn:grimoire:problem:deck-item-not-found";

    /// <summary><c>409</c>: an import apply or create-with-import found the deck or catalog changed.</summary>
    public const string ImportStale = "urn:grimoire:problem:deck-import-stale";

    /// <summary><c>422</c>: the rebuilt or create-time preview is incomplete; carries <see cref="PreviewMember"/>.</summary>
    public const string ImportIncomplete = "urn:grimoire:problem:deck-import-incomplete";

    /// <summary><c>409</c>: a manual mutation's single deadlock retry deadlocked again.</summary>
    public const string Conflict = "urn:grimoire:problem:deck-conflict";

    /// <summary>The <c>decks-unavailable</c> member carrying the state token.</summary>
    public const string StateMember = "decksState";

    /// <summary>The <c>deck-import-incomplete</c> member carrying the incomplete preview.</summary>
    public const string PreviewMember = "preview";
}

/// <summary>The fixed failure texts. None carries caller input, an identifier, or a data value.</summary>
internal static class DeckFailureText
{
    public const string UnavailableTitle = "Decks are unavailable.";
    public const string DeckNotFoundTitle = "The deck was not found.";
    public const string ItemNotFoundTitle = "The card is no longer in the deck.";
    public const string ImportStaleTitle = "The deck or catalog changed since the preview. Import the deck list again.";
    public const string ImportIncompleteTitle = "The deck import is incomplete.";
    public const string ConflictTitle = "The deck changed while saving. Try again.";
    public const string InvalidRequestTitle = "The deck request is invalid.";
    public const string PayloadTooLargeTitle = "The request body is too large.";

    /// <summary>A required member is absent or null.</summary>
    public const string Required = "can't be blank";

    /// <summary>A member has the wrong JSON type or a malformed value.</summary>
    public const string Invalid = "is invalid";

    /// <summary>The body is not one JSON object.</summary>
    public const string BodyNotObject = "must be a JSON object";

    /// <summary>The mode is absent or not exactly one of the three tokens.</summary>
    public const string InvalidMode =
        "must be " + DeckImportModeTokens.MergeAdd + ", " + DeckImportModeTokens.ReplaceTouchedSections + ", or " +
        DeckImportModeTokens.ReplaceAll;

    /// <summary>No <c>file</c> part.</summary>
    public const string NoFile = "Choose a .txt, .dec, .deck, or .list deck-list file.";

    /// <summary>Two or more <c>file</c> parts.</summary>
    public const string TooManyFiles = "Upload one deck-list file at a time.";

    /// <summary>A <c>file</c> part whose name has no accepted extension.</summary>
    public const string UnsupportedFile = "Upload a .txt, .dec, .deck, or .list deck-list file.";
}

/// <summary>The browser answers of <c>/app-api/decks/**</c>, each a Problem Details body with the app-api instance.</summary>
internal static class DeckAnswers
{
    /// <summary>The validation-key member for a body that is not one JSON object.</summary>
    public const string BodyMember = "body";

    public static IResult Unavailable(DecksState state) =>
        ProblemResults.Problem(
            StatusCodes.Status503ServiceUnavailable,
            DeckFailureText.UnavailableTitle,
            DeckProblemTypes.Unavailable,
            ProblemDetailsInstances.AppApi,
            new Dictionary<string, object?>(StringComparer.Ordinal)
            {
                [DeckProblemTypes.StateMember] = DeckWireTokens.UnavailableState(state)
            });

    public static IResult DeckNotFound() =>
        ProblemResults.Problem(
            StatusCodes.Status404NotFound,
            DeckFailureText.DeckNotFoundTitle,
            DeckProblemTypes.DeckNotFound,
            ProblemDetailsInstances.AppApi);

    public static IResult ItemNotFound() =>
        ProblemResults.Problem(
            StatusCodes.Status404NotFound,
            DeckFailureText.ItemNotFoundTitle,
            DeckProblemTypes.ItemNotFound,
            ProblemDetailsInstances.AppApi);

    public static IResult ImportStale() =>
        ProblemResults.Problem(
            StatusCodes.Status409Conflict,
            DeckFailureText.ImportStaleTitle,
            DeckProblemTypes.ImportStale,
            ProblemDetailsInstances.AppApi);

    public static IResult ImportIncomplete(DeckImportPreview preview) =>
        ProblemResults.Problem(
            StatusCodes.Status422UnprocessableEntity,
            DeckFailureText.ImportIncompleteTitle,
            DeckProblemTypes.ImportIncomplete,
            ProblemDetailsInstances.AppApi,
            new Dictionary<string, object?>(StringComparer.Ordinal)
            {
                [DeckProblemTypes.PreviewMember] = DeckImportPreviewResponse.From(preview)
            });

    public static IResult Conflict() =>
        ProblemResults.Problem(
            StatusCodes.Status409Conflict,
            DeckFailureText.ConflictTitle,
            DeckProblemTypes.Conflict,
            ProblemDetailsInstances.AppApi);

    public static IResult PayloadTooLarge() =>
        ProblemResults.Problem(
            StatusCodes.Status413PayloadTooLarge,
            DeckFailureText.PayloadTooLargeTitle,
            ProblemTypes.PayloadTooLarge,
            ProblemDetailsInstances.AppApi);

    /// <summary>The existing validation Problem, keyed by the camelCase request member.</summary>
    public static IResult Invalid(IReadOnlyDictionary<string, IReadOnlyList<string>> errors) =>
        ProblemResults.ValidationProblem(
            errors.ToDictionary(static entry => entry.Key, static entry => entry.Value.ToArray(), StringComparer.Ordinal),
            DeckFailureText.InvalidRequestTitle,
            ProblemTypes.Validation,
            ProblemDetailsInstances.AppApi);
}

/// <summary>
/// Documents the deck <c>503</c> body in the application document. The identity-unavailable
/// <c>503</c> carries only the first five members, so <see cref="DecksState"/> is optional.
/// </summary>
internal sealed record DecksUnavailableProblem(
    string Type,
    string Title,
    int Status,
    string Instance,
    string TraceId)
{
    /// <summary>Present only on the deck <c>503</c>.</summary>
    public DecksUnavailableStateToken DecksState { get; init; }
}

/// <summary>Documents the <c>deck-import-incomplete</c> <c>422</c> body, which carries the incomplete preview.</summary>
internal sealed record DeckImportIncompleteProblem(
    string Type,
    string Title,
    int Status,
    string Instance,
    string TraceId,
    DeckImportPreviewResponse Preview);
