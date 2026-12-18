using System.Text.Json.Serialization;
using Grimoire.Server.Features.Accounts.Contracts;
using Grimoire.Server.Features.Collection.Contracts;
using Grimoire.Server.Http;
using Grimoire.Server.Infrastructure.Diagnostics;

namespace Grimoire.Server.Features.Collection.Internal.Http;

/// <summary>Fixed Problem Details <c>type</c> URNs and members of the browser collection transport.</summary>
internal static class CollectionProblemTypes
{
    public const string Unavailable = "urn:grimoire:problem:collection-unavailable";
    public const string CardNotFound = "urn:grimoire:problem:collection-card-not-found";
    public const string Conflict = "urn:grimoire:problem:collection-conflict";
    public const string ImportStale = "urn:grimoire:problem:collection-import-stale";
    public const string ImportIncomplete = "urn:grimoire:problem:collection-import-incomplete";

    /// <summary>
    /// The <c>/app-api/{**path}</c> fallback's <c>404</c> type, which answers a route whose
    /// format the registry does not list (<c>Http/BoundaryFallbacks.cs</c>).
    /// </summary>
    public const string FallbackNotFound = "https://www.rfc-editor.org/rfc/rfc9110#section-15.5.5";

    /// <summary>The incomplete-import member carrying the rebuilt preview.</summary>
    public const string PreviewMember = "preview";

    /// <summary>The collection-unavailable member carrying the state token.</summary>
    public const string StateMember = "collectionState";
}

/// <summary>The fixed failure texts. None carries caller input, an identifier, or a data value.</summary>
internal static class CollectionFailureText
{
    /// <summary>The <c>/api/v1</c> collection <c>503</c> detail.</summary>
    public const string UnavailableDetail = "The collection is unavailable. Run the migrate step.";

    /// <summary>The status message for a body, cast, or identifier failure.</summary>
    public const string BadRequestDetail = "Bad Request";

    public const string UnavailableTitle = "The collection is unavailable.";
    public const string CardNotFoundTitle = "The collection card was not found.";
    public const string ConflictTitle = "The collection changed while saving. Try again.";
    public const string InvalidRequestTitle = "The collection request is invalid.";

    /// <summary>The browser's field message for a body without a <c>card</c> object.</summary>
    public const string InvalidCardMessage = "is invalid";

    public const string ImportStaleTitle = "The preview is out of date. Preview the file again.";
    public const string ImportIncompleteTitle = "The collection import is incomplete.";
    public const string InvalidImportTitle = "The collection import request is invalid.";
    public const string PayloadTooLargeTitle = "The request body is too large.";

    /// <summary>The import field message for a missing, null, or whitespace-only member.</summary>
    public const string Blank = "can't be blank";

    /// <summary>The import field message for a member that names no valid value.</summary>
    public const string InvalidMember = "is invalid";

    public const string TooManyFiles = "Upload one file at a time.";
}

/// <summary>
/// One transport's answers. Both transports share every check and the collection
/// services; only these answers differ.
/// </summary>
internal abstract class CollectionTransport
{
    /// <summary><c>/api/v1/cards/**</c>: the public <c>errors</c> envelope.</summary>
    public static CollectionTransport Public { get; } = new PublicTransport();

    /// <summary><c>/app-api/collection/cards/**</c>: Problem Details.</summary>
    public static CollectionTransport Browser { get; } = new BrowserTransport();

    /// <summary>The diagnostic transport token.</summary>
    public abstract string Token { get; }

    public abstract IResult Unavailable(CollectionState state);

    /// <summary>A non-JSON <c>Content-Type</c>.</summary>
    public abstract IResult UnsupportedMediaType();

    /// <summary>
    /// A body that is not valid JSON, not a top-level object, or has no <c>card</c> member;
    /// or a present <c>card</c> that is <c>null</c> or not an object where the order reaches it.
    /// </summary>
    public abstract IResult BadBody();

    /// <summary>An identifier that is not a 36-character hyphenated UUID.</summary>
    public abstract IResult MalformedIdentifier();

    public abstract IResult CardNotFound();

    public abstract IResult Conflict();

    public abstract IResult Invalid(IReadOnlyDictionary<string, IReadOnlyList<string>> errors);

    private sealed class PublicTransport : CollectionTransport
    {
        public override string Token => DiagnosticEvents.CollectionPublicTransport;

        public override IResult Unavailable(CollectionState state) =>
            new EnvelopeResult(static context =>
                PublicApiFailures.WriteServiceUnavailableAsync(context, CollectionFailureText.UnavailableDetail));

        public override IResult UnsupportedMediaType() =>
            new EnvelopeResult(static context => PublicApiFailures.WriteUnsupportedMediaTypeAsync(context));

        public override IResult BadBody() =>
            new EnvelopeResult(static context =>
                PublicApiFailures.WriteBadRequestAsync(context, CollectionFailureText.BadRequestDetail));

        // A malformed identifier answers the same status message as a bad body.
        public override IResult MalformedIdentifier() => BadBody();

        public override IResult CardNotFound() =>
            new EnvelopeResult(static context => PublicApiFailures.WriteNotFoundAsync(context));

        public override IResult Conflict() =>
            new EnvelopeResult(static context => PublicApiFailures.WriteConflictAsync(context));

        public override IResult Invalid(IReadOnlyDictionary<string, IReadOnlyList<string>> errors) =>
            new EnvelopeResult(context => PublicApiFailures.WriteUnprocessableEntityAsync(context, errors));
    }

    private sealed class BrowserTransport : CollectionTransport
    {
        public override string Token => DiagnosticEvents.CollectionBrowserTransport;

        public override IResult Unavailable(CollectionState state) =>
            ProblemResults.Problem(
                StatusCodes.Status503ServiceUnavailable,
                CollectionFailureText.UnavailableTitle,
                CollectionProblemTypes.Unavailable,
                ProblemDetailsInstances.AppApi,
                new Dictionary<string, object?>(StringComparer.Ordinal)
                {
                    [CollectionProblemTypes.StateMember] = CollectionStateTokens.ToToken(state)
                });

        // The browser client always sends JSON; any other body cannot hold a card.
        public override IResult UnsupportedMediaType() => BadBody();

        public override IResult BadBody() =>
            Invalid(new Dictionary<string, IReadOnlyList<string>>(StringComparer.Ordinal)
            {
                [CollectionCardBody.CardMember] = [CollectionFailureText.InvalidCardMessage]
            });

        // A malformed identifier names no copy the caller owns.
        public override IResult MalformedIdentifier() => CardNotFound();

        public override IResult CardNotFound() =>
            ProblemResults.Problem(
                StatusCodes.Status404NotFound,
                CollectionFailureText.CardNotFoundTitle,
                CollectionProblemTypes.CardNotFound,
                ProblemDetailsInstances.AppApi);

        public override IResult Conflict() =>
            ProblemResults.Problem(
                StatusCodes.Status409Conflict,
                CollectionFailureText.ConflictTitle,
                CollectionProblemTypes.Conflict,
                ProblemDetailsInstances.AppApi);

        public override IResult Invalid(IReadOnlyDictionary<string, IReadOnlyList<string>> errors) =>
            ProblemResults.ValidationProblem(
                errors.ToDictionary(static entry => entry.Key, static entry => entry.Value.ToArray(), StringComparer.Ordinal),
                CollectionFailureText.InvalidRequestTitle,
                ProblemTypes.Validation,
                ProblemDetailsInstances.AppApi);
    }

    private sealed class EnvelopeResult(Func<HttpContext, Task> write) : IResult
    {
        public Task ExecuteAsync(HttpContext httpContext)
        {
            ArgumentNullException.ThrowIfNull(httpContext);

            return write(httpContext);
        }
    }
}

/// <summary>
/// Documents the browser collection <c>503</c> body in the application document. The
/// runtime body is written by the shared Problem Details service with the same members.
/// The identity-unavailable <c>503</c> carries only the first five, so
/// <c>collectionState</c> is optional rather than nullable.
/// </summary>
internal sealed record CollectionUnavailableProblem(
    string Type,
    string Title,
    int Status,
    string Instance,
    string TraceId)
{
    /// <summary>Present only on the collection <c>503</c>.</summary>
    public CollectionUnavailableStateToken CollectionState { get; init; }
}

/// <summary>The collection states that refuse reads and writes.</summary>
[JsonConverter(typeof(JsonStringEnumConverter<CollectionUnavailableStateToken>))]
internal enum CollectionUnavailableStateToken
{
    [JsonStringEnumMemberName(CollectionStateTokens.Absent)]
    Absent,

    [JsonStringEnumMemberName(CollectionStateTokens.Incompatible)]
    Incompatible
}
