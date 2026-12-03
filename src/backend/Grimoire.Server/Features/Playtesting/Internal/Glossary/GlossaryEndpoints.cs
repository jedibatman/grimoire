using System.Text.Json.Nodes;
using Grimoire.GameRules.Glossary;
using Grimoire.Server.Features.Accounts.Contracts;
using Grimoire.Server.Http;
using Microsoft.AspNetCore.WebUtilities;
using Microsoft.OpenApi;

namespace Grimoire.Server.Features.Playtesting.Internal.Glossary;

/// <summary>
/// <c>/app-api/rules/mtg/mechanics</c> and <c>/{id}</c>, the mechanic glossary's only surface
/// (add-mechanic-glossary design Decision 9). There is no bearer glossary route: nothing is mapped
/// under <c>/api/v1</c>, and no operation joins the public document.
/// <list type="bullet">
/// <item><b>Pipeline.</b> Both operations are behind the session-only
/// <see cref="AccountsPolicies.AuthenticatedUser"/> policy, so a bearer token without a session
/// gets the <c>401</c> before any handler runs, and carry the app-api request protection, which a
/// safe method passes. Failures are Problem Details with the app-api instance.</item>
/// <item><b>Order.</b> The session policy, then query validation (<c>400</c>, the catalog list's
/// validation shape), then the reads. The rules, rules text, card rules support, and catalog
/// states never refuse a request: each is reported in the body.</item>
/// <item><b>Identifiers.</b> <c>{id}</c> binds as a string and is matched against the derived
/// identifiers only, so an unknown or malformed one answers the one <c>404</c>
/// <c>mechanic-not-found</c> with the rules state.</item>
/// </list>
/// The handlers log nothing. Routes are literal under the prefix, so they outrank the
/// <c>/app-api/{**path}</c> fallback.
/// </summary>
internal static class GlossaryEndpoints
{
    public const string Prefix = "/app-api/rules/mtg/mechanics";
    public const string IdentifierRouteValue = "id";
    public const string QueryKey = "q";
    public const string KindKey = "kind";
    public const string EngineStatusKey = "engine_status";

    private const string ProblemContentType = "application/problem+json";

    private const string IdentifierDescription =
        "A mechanic identifier of the edition read, such as flying. Any other value is mechanic-not-found.";

    public static void Map(IEndpointRouteBuilder endpoints)
    {
        ArgumentNullException.ThrowIfNull(endpoints);

        var group = endpoints
            .MapGroup(Prefix)
            .RequireAuthorization(AccountsPolicies.AuthenticatedUser)
            .RequireAppApiRequestProtection()
            .WithTags(OpenApiDocuments.PlaytestsTag);

        group
            .MapGet(string.Empty, ListAsync)
            .WithName("ListGlossaryMechanics")
            .WithSummary("List the keyword abilities and keyword actions of the latest rules edition")
            .Produces<GlossaryListResponse>(StatusCodes.Status200OK)
            .ProducesValidationProblem()
            .WithProblemTypes(StatusCodes.Status400BadRequest, ProblemTypes.Validation)
            .ProducesSessionFailures()
            .AddOpenApiOperationTransformer(static (operation, _, _) =>
            {
                DescribeListParameters(operation);
                return Task.CompletedTask;
            });

        group
            .MapGet("/{id}", GetAsync)
            .WithName("GetGlossaryMechanic")
            .WithSummary("Read one mechanic: its rules, engine support, coverage, and example cards")
            .Produces<GlossaryDetailResponse>(StatusCodes.Status200OK)
            .Produces<GlossaryNotFoundProblem>(StatusCodes.Status404NotFound, ProblemContentType)
            .WithProblemTypes(StatusCodes.Status404NotFound, GlossaryProblemTypes.MechanicNotFound)
            .ProducesSessionFailures()
            .AddOpenApiOperationTransformer(static (operation, _, _) =>
            {
                foreach (var parameter in (operation.Parameters ?? []).OfType<OpenApiParameter>())
                {
                    if (parameter.Name == IdentifierRouteValue)
                    {
                        parameter.Description = IdentifierDescription;
                    }
                }

                return Task.CompletedTask;
            });
    }

    private static async Task<IResult> ListAsync(HttpContext context, CancellationToken cancellationToken)
    {
        var binding = BindList(context.Request.QueryString);
        if (binding.Query is not { } query)
        {
            return GlossaryAnswers.Invalid(binding.RefusedKey!, binding.Message!);
        }

        return TypedResults.Ok(await Reads(context).ListAsync(query, cancellationToken));
    }

    private static async Task<IResult> GetAsync(HttpContext context, string id, CancellationToken cancellationToken)
    {
        return await Reads(context).GetAsync(id, cancellationToken) switch
        {
            GlossaryDetailRead.Found found => TypedResults.Ok(found.Response),
            GlossaryDetailRead.NotFound notFound => GlossaryAnswers.MechanicNotFound(notFound.RulesState),
            var other => throw new InvalidOperationException($"Unknown glossary detail read {other.GetType().Name}."),
        };
    }

    /// <summary>
    /// Binds <c>q</c>, <c>kind</c>, and <c>engine_status</c>; other keys are ignored. An empty value
    /// is no filter. <c>q</c> is refused when longer than the library's bound after trimming; a
    /// kind or engine status outside its tokens, or any of the three keys given twice, is refused
    /// under that key. The first refusal in key order answers.
    /// </summary>
    internal static GlossaryListBinding BindList(QueryString queryString)
    {
        var queries = new List<string>(1);
        var kinds = new List<string>(1);
        var statuses = new List<string>(1);
        foreach (var pair in new QueryStringEnumerable(queryString.Value))
        {
            var name = pair.DecodeName().Span;
            if (name.SequenceEqual(QueryKey))
            {
                queries.Add(pair.DecodeValue().ToString());
            }
            else if (name.SequenceEqual(KindKey))
            {
                kinds.Add(pair.DecodeValue().ToString());
            }
            else if (name.SequenceEqual(EngineStatusKey))
            {
                statuses.Add(pair.DecodeValue().ToString());
            }
        }

        if (queries.Count > 1 || !MechanicGlossary.IsQueryValid(queries.FirstOrDefault()))
        {
            return GlossaryListBinding.Refuse(QueryKey, GlossaryFailureText.QueryTooLong);
        }

        if (!TryParse(kinds, static value => GlossaryNames.NameOf(value), out MechanicKind? kind))
        {
            return GlossaryListBinding.Refuse(KindKey, GlossaryFailureText.InvalidKind);
        }

        if (!TryParse(statuses, static value => GlossaryNames.NameOf(value), out MechanicEngineStatus? status))
        {
            return GlossaryListBinding.Refuse(EngineStatusKey, GlossaryFailureText.InvalidEngineStatus);
        }

        var trimmed = queries.FirstOrDefault()?.Trim();
        return new GlossaryListBinding(
            new GlossaryListQuery(string.IsNullOrEmpty(trimmed) ? null : trimmed, kind, status),
            null,
            null);
    }

    /// <summary>No value or an empty one is no filter; one value must be a token; two values are refused.</summary>
    private static bool TryParse<TEnum>(List<string> values, Func<TEnum, string> nameOf, out TEnum? parsed)
        where TEnum : struct, Enum
    {
        parsed = null;
        if (values.Count > 1)
        {
            return false;
        }

        if (values is not [{ Length: > 0 } given])
        {
            return true;
        }

        foreach (var value in Enum.GetValues<TEnum>())
        {
            if (string.Equals(nameOf(value), given, StringComparison.Ordinal))
            {
                parsed = value;
                return true;
            }
        }

        return false;
    }

    private static GlossaryReadService Reads(HttpContext context) =>
        context.RequestServices.GetRequiredService<GlossaryReadService>();

    /// <summary>The session <c>401</c> and the identity gate's <c>503</c>, which no glossary data state causes.</summary>
    private static RouteHandlerBuilder ProducesSessionFailures(this RouteHandlerBuilder builder) =>
        builder
            .ProducesProblem(StatusCodes.Status401Unauthorized, ProblemContentType)
            .ProducesProblem(StatusCodes.Status503ServiceUnavailable, ProblemContentType)
            .WithProblemTypes(StatusCodes.Status401Unauthorized, ProblemTypes.Unauthenticated)
            .WithProblemTypes(StatusCodes.Status503ServiceUnavailable, ProblemTypes.IdentityUnavailable);

    /// <summary>The handler reads the raw query string, so the generator sees no parameter; these are the documented ones.</summary>
    private static void DescribeListParameters(OpenApiOperation operation)
    {
        operation.Parameters ??= [];
        operation.Parameters.Add(new OpenApiParameter
        {
            Name = QueryKey,
            In = ParameterLocation.Query,
            Description =
                "Search text, trimmed, matched against mechanic names, catalog keywords, rule numbers, and rule text. " +
                $"Leave empty for none. More than {MechanicGlossary.MaxQueryCodePoints} characters (Unicode code points) " +
                "after trimming, or the key repeated, is a 400.",
            Schema = new OpenApiSchema { Type = JsonSchemaType.String }
        });
        operation.Parameters.Add(TokenParameter(
            KindKey,
            "keyword_ability or keyword_action. Leave empty for both. Any other value, or the key repeated, is a 400.",
            Enum.GetValues<MechanicKind>().Select(static value => GlossaryNames.NameOf(value))));
        operation.Parameters.Add(TokenParameter(
            EngineStatusKey,
            "implemented, partial, no_capability_needed, or not_implemented. Leave empty for any. " +
            "Any other value, or the key repeated, is a 400.",
            Enum.GetValues<MechanicEngineStatus>().Select(static value => GlossaryNames.NameOf(value))));
    }

    private static OpenApiParameter TokenParameter(string name, string description, IEnumerable<string> tokens) =>
        new()
        {
            Name = name,
            In = ParameterLocation.Query,
            Description = description,
            Schema = new OpenApiSchema
            {
                Type = JsonSchemaType.String,
                Enum = [.. tokens.Select(static token => (JsonNode)JsonValue.Create(token)!)]
            }
        };
}

/// <summary>A bound list query, or the key and fixed message of the first refusal.</summary>
internal sealed record GlossaryListBinding(GlossaryListQuery? Query, string? RefusedKey, string? Message)
{
    public static GlossaryListBinding Refuse(string key, string message) => new(null, key, message);
}
