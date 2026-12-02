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
    public const string FormatNotFound = "urn:grimoire:problem:catalog-format-not-found";
    public const string RulesSupportUnavailable = "urn:grimoire:problem:rules-support-unavailable";

    /// <summary>The catalog-unavailable member carrying the state token.</summary>
    public const string StateMember = "catalogState";

    /// <summary>The catalog-unavailable member carrying the fixed reason token.</summary>
    public const string ReasonMember = "catalogReason";

    /// <summary>The rules-support-unavailable member carrying the fixed reason token.</summary>
    public const string RulesSupportReasonMember = "reason";
}

/// <summary>
/// The fixed failure texts. None carries caller input, an identifier, or a data value.
/// </summary>
internal static class CatalogFailureText
{
    /// <summary>The <c>/api/v1</c> catalog <c>503</c> detail: the steps that make the catalog available.</summary>
    public const string UnavailableDetail =
        "The MTG catalog is unavailable. Run the migrate step, then the catalog bootstrap.";

    public const string UnavailableTitle = "The catalog is unavailable.";
    public const string CardNotFoundTitle = "The catalog card was not found.";
    public const string PrintNotFoundTitle = "The catalog print was not found.";
    public const string InvalidRequestTitle = "The catalog request is invalid.";
    public const string FormatNotFoundTitle = "The catalog format was not found.";
    public const string RulesSupportUnavailableTitle = "Rules support is unavailable.";

    /// <summary>The <c>/api/v1</c> rules support <c>503</c> detail; <c>errors.reason</c> names the cause.</summary>
    public const string RulesSupportUnavailableDetail =
        "Rules support is unavailable. errors.reason names the cause.";

    public const string InvalidRulesSupportStatus =
        "The status must be covered, verified, not_supported, stale, or not_assessed, and appear at most once.";

    public static readonly string InvalidRulesSupportBlocker =
        $"The blocker must be a kind:code key of at most {CatalogSearchRequest.MaximumQueryCodePoints} characters " +
        "whose kind is capability, keyword, production, characteristic, catalog, or reason and whose code is not empty, " +
        "and appear at most once.";

    public const string RulesSupportBlockerNeedsNotSupported =
        "A blocker filters only not_supported cards, so it needs the status to be absent, empty, or not_supported.";

    public const string MalformedIdentifier =
        "The catalog identifier must be a UUID in its 36-character hyphenated form.";

    public static readonly string QueryTooLong =
        $"Search text must be at most {CatalogSearchRequest.MaximumQueryCodePoints} characters after trimming.";
}

/// <summary>
/// One transport's failure answers. The two transports share every check and the read
/// service; only these answers differ.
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

    /// <summary>Rules support is unavailable for the fixed <paramref name="reason"/> token.</summary>
    public abstract IResult RulesSupportUnavailable(string reason);

    /// <summary>The format key is not one of the thirteen legality keys.</summary>
    public abstract IResult FormatNotFound();

    /// <summary>A refused query parameter, named by <paramref name="key"/>, with a fixed <paramref name="message"/>.</summary>
    public abstract IResult InvalidParameter(string key, string message);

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

        public override IResult RulesSupportUnavailable(string reason) =>
            new EnvelopeResult(context =>
                PublicApiFailures.WriteServiceUnavailableAsync(context, CatalogFailureText.RulesSupportUnavailableDetail, reason));

        public override IResult FormatNotFound() =>
            new EnvelopeResult(static context => PublicApiFailures.WriteNotFoundAsync(context));

        public override IResult InvalidParameter(string key, string message) =>
            new EnvelopeResult(context => PublicApiFailures.WriteBadRequestAsync(context, message));
    }

    private sealed class BrowserTransport : CatalogTransport
    {
        public override IResult Unavailable(CatalogState state, string reason) =>
            ProblemResults.Problem(
                StatusCodes.Status503ServiceUnavailable,
                CatalogFailureText.UnavailableTitle,
                CatalogProblemTypes.Unavailable,
                ProblemDetailsInstances.AppApi,
                new Dictionary<string, object?>(StringComparer.Ordinal)
                {
                    [CatalogProblemTypes.StateMember] = CatalogStateTokens.ToToken(state),
                    [CatalogProblemTypes.ReasonMember] = reason
                });

        public override IResult CardNotFound() =>
            ProblemResults.Problem(
                StatusCodes.Status404NotFound,
                CatalogFailureText.CardNotFoundTitle,
                CatalogProblemTypes.CardNotFound,
                ProblemDetailsInstances.AppApi);

        public override IResult PrintNotFound() =>
            ProblemResults.Problem(
                StatusCodes.Status404NotFound,
                CatalogFailureText.PrintNotFoundTitle,
                CatalogProblemTypes.PrintNotFound,
                ProblemDetailsInstances.AppApi);

        public override IResult MalformedIdentifier() =>
            Validation(CatalogEndpoints.IdentifierRouteValue, CatalogFailureText.MalformedIdentifier);

        public override IResult QueryTooLong() =>
            Validation(CatalogParameterBinder.QueryKey, CatalogFailureText.QueryTooLong);

        public override IResult RulesSupportUnavailable(string reason) =>
            ProblemResults.Problem(
                StatusCodes.Status503ServiceUnavailable,
                CatalogFailureText.RulesSupportUnavailableTitle,
                CatalogProblemTypes.RulesSupportUnavailable,
                ProblemDetailsInstances.AppApi,
                new Dictionary<string, object?>(StringComparer.Ordinal)
                {
                    [CatalogProblemTypes.RulesSupportReasonMember] = reason
                });

        public override IResult FormatNotFound() =>
            ProblemResults.Problem(
                StatusCodes.Status404NotFound,
                CatalogFailureText.FormatNotFoundTitle,
                CatalogProblemTypes.FormatNotFound,
                ProblemDetailsInstances.AppApi);

        public override IResult InvalidParameter(string key, string message) => Validation(key, message);

        private static IResult Validation(string key, string message) =>
            ProblemResults.ValidationProblem(
                new Dictionary<string, string[]>(StringComparer.Ordinal) { [key] = [message] },
                CatalogFailureText.InvalidRequestTitle,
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
