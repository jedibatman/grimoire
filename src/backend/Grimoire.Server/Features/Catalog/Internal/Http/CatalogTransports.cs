using Grimoire.Server.Features.Accounts.Contracts;
using Grimoire.Server.Features.Catalog.Contracts;
using Grimoire.Server.Http;

namespace Grimoire.Server.Features.Catalog.Internal.Http;

/// <summary>Fixed Problem Details <c>type</c> URNs and members of the browser catalog transport.</summary>
internal static class CatalogProblemTypes
{
    public const string Unavailable = "urn:grimoire:problem:catalog-unavailable";
    public const string CardNotFound = "urn:grimoire:problem:catalog-card-not-found";
    public const string PrintNotFound = "urn:grimoire:problem:catalog-print-not-found";

    /// <summary>The catalog-unavailable member carrying the state token.</summary>
    public const string StateMember = "catalogState";

    /// <summary>The catalog-unavailable member carrying the fixed reason token.</summary>
    public const string ReasonMember = "catalogReason";
}

/// <summary>
/// The fixed failure texts. None carries caller input, an identifier, or a data value.
/// </summary>
internal static class CatalogFailureText
{
    /// <summary>The <c>/api/v1</c> catalog <c>503</c> detail: the target action, not a Phoenix command.</summary>
    public const string UnavailableDetail =
        "The MTG catalog is unavailable. Run the target catalog inspection after the legacy catalog is ready.";

    public const string UnavailableTitle = "The catalog is unavailable.";
    public const string CardNotFoundTitle = "The catalog card was not found.";
    public const string PrintNotFoundTitle = "The catalog print was not found.";
    public const string InvalidRequestTitle = "The catalog request is invalid.";

    public const string MalformedIdentifier =
        "The catalog identifier must be a UUID in its 36-character hyphenated form.";

    public static readonly string QueryTooLong =
        $"Search text must be at most {CatalogSearchRequest.MaximumQueryCodePoints} characters after trimming.";
}

/// <summary>
/// One transport's failure answers. The two transports share every check and the read
/// service; only these answers differ (design Decision 6).
/// </summary>
internal abstract class CatalogTransport
{
    /// <summary><c>/api/v1/catalog/mtg/**</c>: the public <c>errors</c> envelope.</summary>
    public static CatalogTransport Public { get; } = new PublicTransport();

    /// <summary><c>/app-api/catalog/mtg/**</c>: Problem Details.</summary>
    public static CatalogTransport Browser { get; } = new BrowserTransport();

    public abstract IResult Unavailable(CatalogState state, string reason);

    public abstract IResult CardNotFound();

    public abstract IResult PrintNotFound();

    public abstract IResult MalformedIdentifier();

    public abstract IResult QueryTooLong();

    private sealed class PublicTransport : CatalogTransport
    {
        public override IResult Unavailable(CatalogState state, string reason) =>
            new EnvelopeResult(static context =>
                PublicApiFailures.WriteServiceUnavailableAsync(context, CatalogFailureText.UnavailableDetail));

        public override IResult CardNotFound() =>
            new EnvelopeResult(static context => PublicApiFailures.WriteNotFoundAsync(context));

        public override IResult PrintNotFound() =>
            new EnvelopeResult(static context => PublicApiFailures.WriteNotFoundAsync(context));

        public override IResult MalformedIdentifier() =>
            new EnvelopeResult(static context =>
                PublicApiFailures.WriteBadRequestAsync(context, CatalogFailureText.MalformedIdentifier));

        public override IResult QueryTooLong() =>
            new EnvelopeResult(static context =>
                PublicApiFailures.WriteBadRequestAsync(context, CatalogFailureText.QueryTooLong));
    }

    private sealed class BrowserTransport : CatalogTransport
    {
        public override IResult Unavailable(CatalogState state, string reason) =>
            TargetProblemResults.Problem(
                StatusCodes.Status503ServiceUnavailable,
                CatalogFailureText.UnavailableTitle,
                CatalogProblemTypes.Unavailable,
                ProblemDetailsInstances.TargetApi,
                new Dictionary<string, object?>(StringComparer.Ordinal)
                {
                    [CatalogProblemTypes.StateMember] = CatalogStateTokens.ToToken(state),
                    [CatalogProblemTypes.ReasonMember] = reason
                });

        public override IResult CardNotFound() =>
            TargetProblemResults.Problem(
                StatusCodes.Status404NotFound,
                CatalogFailureText.CardNotFoundTitle,
                CatalogProblemTypes.CardNotFound,
                ProblemDetailsInstances.TargetApi);

        public override IResult PrintNotFound() =>
            TargetProblemResults.Problem(
                StatusCodes.Status404NotFound,
                CatalogFailureText.PrintNotFoundTitle,
                CatalogProblemTypes.PrintNotFound,
                ProblemDetailsInstances.TargetApi);

        public override IResult MalformedIdentifier() =>
            Validation(CatalogEndpoints.IdentifierRouteValue, CatalogFailureText.MalformedIdentifier);

        public override IResult QueryTooLong() =>
            Validation(CatalogParameterBinder.QueryKey, CatalogFailureText.QueryTooLong);

        private static IResult Validation(string key, string message) =>
            TargetProblemResults.ValidationProblem(
                new Dictionary<string, string[]>(StringComparer.Ordinal) { [key] = [message] },
                CatalogFailureText.InvalidRequestTitle,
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
