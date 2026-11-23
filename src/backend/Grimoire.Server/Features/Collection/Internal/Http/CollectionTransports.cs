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

    /// <summary>The collection-unavailable member carrying the state token.</summary>
    public const string StateMember = "collectionState";
}

/// <summary>The fixed failure texts. None carries caller input, an identifier, or a data value.</summary>
internal static class CollectionFailureText
{
    /// <summary>The <c>/api/v1</c> collection <c>503</c> detail.</summary>
    public const string UnavailableDetail = "The target collection is unavailable. Run the target migrate step.";

    /// <summary>Phoenix's status message for a body, cast, or identifier failure.</summary>
    public const string BadRequestDetail = "Bad Request";

    public const string UnavailableTitle = "The collection is unavailable.";
    public const string CardNotFoundTitle = "The collection card was not found.";
    public const string ConflictTitle = "The collection changed while saving. Try again.";
    public const string InvalidRequestTitle = "The collection request is invalid.";

    /// <summary>The browser's field message for a body without a <c>card</c> object.</summary>
    public const string InvalidCardMessage = "is invalid";
}

/// <summary>
/// One transport's answers. Both transports share every check and the collection
/// services; only these answers differ (design Decision 7).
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
        public override string Token => TargetDiagnosticEvents.CollectionPublicTransport;

        public override IResult Unavailable(CollectionState state) =>
            new EnvelopeResult(static context =>
                PublicApiFailures.WriteServiceUnavailableAsync(context, CollectionFailureText.UnavailableDetail));

        public override IResult UnsupportedMediaType() =>
            new EnvelopeResult(static context => PublicApiFailures.WriteUnsupportedMediaTypeAsync(context));

        public override IResult BadBody() =>
            new EnvelopeResult(static context =>
                PublicApiFailures.WriteBadRequestAsync(context, CollectionFailureText.BadRequestDetail));

        // Phoenix answers its UUID cast error with the same status message.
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
        public override string Token => TargetDiagnosticEvents.CollectionBrowserTransport;

        public override IResult Unavailable(CollectionState state) =>
            TargetProblemResults.Problem(
                StatusCodes.Status503ServiceUnavailable,
                CollectionFailureText.UnavailableTitle,
                CollectionProblemTypes.Unavailable,
                ProblemDetailsInstances.TargetApi,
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
            TargetProblemResults.Problem(
                StatusCodes.Status404NotFound,
                CollectionFailureText.CardNotFoundTitle,
                CollectionProblemTypes.CardNotFound,
                ProblemDetailsInstances.TargetApi);

        public override IResult Conflict() =>
            TargetProblemResults.Problem(
                StatusCodes.Status409Conflict,
                CollectionFailureText.ConflictTitle,
                CollectionProblemTypes.Conflict,
                ProblemDetailsInstances.TargetApi);

        public override IResult Invalid(IReadOnlyDictionary<string, IReadOnlyList<string>> errors) =>
            TargetProblemResults.ValidationProblem(
                errors.ToDictionary(static entry => entry.Key, static entry => entry.Value.ToArray(), StringComparer.Ordinal),
                CollectionFailureText.InvalidRequestTitle,
                ProblemTypes.Validation,
                ProblemDetailsInstances.TargetApi);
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
