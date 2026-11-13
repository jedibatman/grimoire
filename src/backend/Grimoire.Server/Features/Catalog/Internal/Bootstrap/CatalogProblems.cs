using Grimoire.Server.Http;

namespace Grimoire.Server.Features.Catalog.Internal.Bootstrap;

/// <summary>
/// RFC 9457 responses for the bootstrap catalog endpoints. Every member is fixed
/// or allowlisted; no caller input, data value, or SQL reaches a problem body.
/// </summary>
internal static class CatalogProblems
{
    public const string UnavailableType = "urn:grimoire:problem:catalog-unavailable";
    public const string CardNotFoundType = "urn:grimoire:problem:catalog-card-not-found";
    public const string CatalogStateMember = "catalogState";

    public static IResult Validation(IDictionary<string, string[]> errors)
    {
        return TargetProblemResults.ValidationProblem(
            errors,
            title: "The catalog request is invalid.",
            type: ProblemTypes.Validation,
            instance: ProblemDetailsInstances.TargetApi);
    }

    public static IResult Unavailable(string catalogState)
    {
        return TargetProblemResults.Problem(
            statusCode: StatusCodes.Status503ServiceUnavailable,
            title: "The catalog is unavailable.",
            type: UnavailableType,
            instance: ProblemDetailsInstances.TargetApi,
            extensions: new Dictionary<string, object?>(StringComparer.Ordinal)
            {
                [CatalogStateMember] = catalogState
            });
    }

    public static IResult CardNotFound()
    {
        return TargetProblemResults.Problem(
            statusCode: StatusCodes.Status404NotFound,
            title: "The catalog card was not found.",
            type: CardNotFoundType,
            instance: ProblemDetailsInstances.TargetApi);
    }
}
