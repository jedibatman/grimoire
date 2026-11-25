using System.Text.Json.Serialization;
using Grimoire.Server.Features.Accounts.Contracts;
using Grimoire.Server.Features.Playtesting.Internal.Game;
using Grimoire.Server.Features.Playtesting.Internal.Readiness;
using Grimoire.Server.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.OpenApi;

namespace Grimoire.Server.Features.Playtesting.Internal.Http;

/// <summary>
/// <c>/app-api/playtests/**</c>, the browser's only playtest surface. There is no bearer playtest API.
/// <list type="bullet">
/// <item><b>Pipeline.</b> Every operation is behind the session-only
/// <see cref="AccountsPolicies.AuthenticatedUser"/> policy, so a bearer token without a session
/// gets the <c>401</c> before any handler runs. Unsafe methods pass the expected-user and
/// antiforgery filters. Failures are Problem Details with the app-api instance.</item>
/// <item><b>Order.</b> The rules shape first (<c>503</c> <c>playtest-unavailable</c>); then a
/// route deck identifier, where a malformed one answers <c>404</c> <c>deck-not-found</c> without
/// reading the body or calling readiness; then, for a body, the 16 KiB limit (<c>413</c>) and
/// request syntax (<c>400</c>), where an invalid opponent list first asks whether the route deck
/// is the owner's, so an unknown or foreign one still answers the <c>404</c> before any opponent
/// check; then the operation. A session identifier goes to the store as sent, so a malformed,
/// unknown, expired, ended, or foreign one answers the one <c>404</c> by the same path.</item>
/// <item><b>Owner.</b> Every call passes the session user's identifier; no request names an
/// owner, a seat, an actor, or a viewer. The server always acts as <c>p1</c>.</item>
/// <item><b>Read model.</b> Every session body is built from the <c>p1</c> projection alone
/// (<see cref="PlaytestSessionResponse"/>).</item>
/// <item><b>Redaction.</b> The handlers log nothing themselves; the transport and readiness
/// emit the playtest events with tokens, counts, and elapsed times.</item>
/// </list>
/// All routes are literal under the prefix, so they outrank the <c>/app-api/{**path}</c>
/// fallback, and identifiers bind as strings, so a malformed one is answered here.
/// </summary>
internal static class PlaytestEndpoints
{
    public const string Prefix = "/app-api/playtests";
    public const string DeckRouteValue = "deckId";
    public const string SessionRouteValue = "sessionId";

    /// <summary>The playtests tag of the application document.</summary>
    public const string PlaytestsTag = OpenApiDocuments.PlaytestsTag;

    private const string JsonContentType = "application/json";
    private const string ProblemContentType = "application/problem+json";

    private const string DeckIdentifierDescription =
        "Deck UUID, in its 36-character hyphenated form. Any other value is deck-not-found.";

    private const string SessionIdentifierDescription =
        "The opaque session handle from the start response. Any unknown, ended, or foreign value is playtest-session-not-found.";

    public static void Map(IEndpointRouteBuilder endpoints)
    {
        ArgumentNullException.ThrowIfNull(endpoints);

        var group = endpoints
            .MapGroup(Prefix)
            .RequireAuthorization(AccountsPolicies.AuthenticatedUser)
            .RequireAppApiRequestProtection()
            .WithTags(PlaytestsTag);

        group
            .MapGet("/decks/{deckId}", SetupAsync)
            .WithName("GetPlaytestSetup")
            .WithSummary("Read the playtest setup of a deck: whether it is supported, and the opponent candidates")
            .Produces<PlaytestSetupResponse>(StatusCodes.Status200OK)
            .ProducesSafeFailures()
            .ProducesNotFound(PlaytestSharedProblemTypes.DeckNotFound)
            .ProducesDecksUnavailable()
            .DescribesIdentifiers();

        group
            .MapPost("/decks/{deckId}/readiness", ReadinessAsync)
            .WithName("CheckPlaytestReadiness")
            .WithSummary("Check whether a four-seat table of this deck and three opponents is ready, without starting it")
            .WithBodyLimit()
            .DescribesJsonBody<PlaytestTableRequestBody>()
            .Produces<PlaytestReadinessResponse>(StatusCodes.Status200OK)
            .ProducesUnsafeFailures()
            .ProducesNotFound(PlaytestSharedProblemTypes.DeckNotFound)
            .ProducesDecksUnavailable()
            .ProducesCatalogUnavailable()
            .DescribesIdentifiers();

        group
            .MapPost("/decks/{deckId}/sessions", StartAsync)
            .WithName("StartPlaytestSession")
            .WithSummary("Start a playtest of this deck against three AI opponents")
            .WithBodyLimit()
            .DescribesJsonBody<PlaytestTableRequestBody>()
            .Produces<PlaytestSessionResponse>(StatusCodes.Status201Created)
            .ProducesUnsafeFailures()
            .ProducesNotFound(PlaytestSharedProblemTypes.DeckNotFound)
            .ProducesUnprocessable(PlaytestProblemTypes.NotReady)
            .ProducesDecksUnavailable()
            .ProducesCatalogUnavailable()
            .WithProblemTypes(StatusCodes.Status503ServiceUnavailable, PlaytestProblemTypes.Capacity)
            .DescribesIdentifiers();

        group
            .MapGet("/sessions/{sessionId}", ReadAsync)
            .WithName("GetPlaytestSession")
            .WithSummary("Read the current table of a playtest")
            .Produces<PlaytestSessionResponse>(StatusCodes.Status200OK)
            .ProducesSafeFailures()
            .ProducesNotFound(PlaytestProblemTypes.SessionNotFound)
            .DescribesIdentifiers();

        group
            .MapPost("/sessions/{sessionId}/actions", ActAsync)
            .WithName("ApplyPlaytestAction")
            .WithSummary("Take one of the human seat's legal actions, then let the AI seats act")
            .WithBodyLimit()
            .DescribesJsonBody<PlaytestActionRequestBody>()
            .Produces<PlaytestCommandResponse>(StatusCodes.Status200OK)
            .ProducesUnsafeFailures()
            .ProducesNotFound(PlaytestProblemTypes.SessionNotFound)
            .ProducesDecksUnavailable()
            .ProducesCommandConflicts()
            .ProducesUnprocessable(PlaytestProblemTypes.ActionRejected)
            .DescribesIdentifiers();

        group
            .MapPost("/sessions/{sessionId}/advance", AdvanceAsync)
            .WithName("AdvancePlaytestSession")
            .WithSummary("Let the AI seats continue after they used their whole step budget")
            .WithBodyLimit()
            .DescribesJsonBody<PlaytestAdvanceRequestBody>()
            .Produces<PlaytestCommandResponse>(StatusCodes.Status200OK)
            .ProducesUnsafeFailures()
            .ProducesNotFound(PlaytestProblemTypes.SessionNotFound)
            .ProducesDecksUnavailable()
            .ProducesCommandConflicts()
            .ProducesUnprocessable(PlaytestProblemTypes.ActionRejected)
            .DescribesIdentifiers();

        group
            .MapDelete("/sessions/{sessionId}", DeleteAsync)
            .WithName("DeletePlaytestSession")
            .WithSummary("End a playtest")
            .Produces(StatusCodes.Status204NoContent)
            .ProducesUnsafeFailures(validation: false)
            .ProducesNotFound(PlaytestProblemTypes.SessionNotFound)
            .DescribesIdentifiers();
    }

    private static async Task<IResult> SetupAsync(HttpContext context, string deckId, CancellationToken cancellationToken)
    {
        var transport = Transport(context);
        if (await transport.RulesUnavailableAsync(PlaytestRoutes.Setup, cancellationToken) is { } rules)
        {
            return PlaytestAnswers.Unavailable(rules);
        }

        if (PlaytestRequestBodies.Identifier(deckId) is not { } id)
        {
            return PlaytestAnswers.DeckNotFound();
        }

        return await transport.ReadSetupAsync(OwnerId(context), id, cancellationToken) switch
        {
            PlaytestSetupRead.Available available => TypedResults.Ok(PlaytestSetupResponse.From(available.Setup)),
            PlaytestSetupRead.DeckNotFound => PlaytestAnswers.DeckNotFound(),
            PlaytestSetupRead.DecksUnavailable unavailable => PlaytestAnswers.DecksUnavailable(unavailable.State),
            PlaytestSetupRead.RulesUnavailable unavailable => PlaytestAnswers.Unavailable(unavailable.State),
            _ => throw new InvalidOperationException("Unknown playtest setup read."),
        };
    }

    private static async Task<IResult> ReadinessAsync(HttpContext context, string deckId, CancellationToken cancellationToken)
    {
        var transport = Transport(context);
        if (await transport.RulesUnavailableAsync(PlaytestRoutes.Readiness, cancellationToken) is { } rules)
        {
            return PlaytestAnswers.Unavailable(rules);
        }

        if (PlaytestRequestBodies.Identifier(deckId) is not { } id)
        {
            transport.MalformedDeck(PlaytestRoutes.Readiness);
            return PlaytestAnswers.DeckNotFound();
        }

        var (refusal, body) = await ReadTableAsync(context, PlaytestRoutes.Readiness, id, cancellationToken);
        if (refusal is not null)
        {
            return refusal;
        }

        var preparation = await transport.CheckReadinessAsync(OwnerId(context), id, body!, cancellationToken);
        return preparation is PlaytestPreparation.Prepared prepared
            ? TypedResults.Ok(PlaytestReadinessResponse.From(prepared.Report))
            : Refused(preparation);
    }

    private static async Task<IResult> StartAsync(HttpContext context, string deckId, CancellationToken cancellationToken)
    {
        var transport = Transport(context);
        if (await transport.RulesUnavailableAsync(PlaytestRoutes.Start, cancellationToken) is { } rules)
        {
            return PlaytestAnswers.Unavailable(rules);
        }

        if (PlaytestRequestBodies.Identifier(deckId) is not { } id)
        {
            transport.MalformedDeck(PlaytestRoutes.Start);
            return PlaytestAnswers.DeckNotFound();
        }

        var (refusal, body) = await ReadTableAsync(context, PlaytestRoutes.Start, id, cancellationToken);
        if (refusal is not null)
        {
            return refusal;
        }

        return await transport.StartAsync(OwnerId(context), id, body!, cancellationToken) switch
        {
            // No Location header: the handle never appears in a URL the browser could keep.
            PlaytestStartOutcome.Started started => TypedResults.Created(
                (string?)null,
                Session(transport, started.Session.SessionId, started.Session.State)),
            PlaytestStartOutcome.NotReady notReady => PlaytestAnswers.NotReady(PlaytestReadinessResponse.From(notReady.Report)),
            PlaytestStartOutcome.Capacity capacity => PlaytestAnswers.Capacity(context, capacity.RetryAfter),
            PlaytestStartOutcome.Refused refused => Refused(refused.Preparation),
            _ => throw new InvalidOperationException("Unknown playtest start outcome."),
        };
    }

    private static async Task<IResult> ReadAsync(HttpContext context, string sessionId, CancellationToken cancellationToken)
    {
        var transport = Transport(context);
        if (await transport.RulesUnavailableAsync(PlaytestRoutes.Read, cancellationToken) is { } rules)
        {
            return PlaytestAnswers.Unavailable(rules);
        }

        return transport.Find(OwnerId(context), sessionId) is { } snapshot
            ? TypedResults.Ok(Session(transport, snapshot.SessionId, snapshot.State))
            : PlaytestAnswers.SessionNotFound();
    }

    private static async Task<IResult> ActAsync(HttpContext context, string sessionId, CancellationToken cancellationToken)
    {
        var transport = Transport(context);
        if (await transport.RulesUnavailableAsync(PlaytestRoutes.Action, cancellationToken) is { } rules)
        {
            return PlaytestAnswers.Unavailable(rules);
        }

        var (refusal, root) = await ReadObjectAsync(context, cancellationToken);
        if (refusal is not null)
        {
            return refusal;
        }

        var errors = new Dictionary<string, List<string>>(StringComparer.Ordinal);
        if (PlaytestRequestBodies.Action(root!.Value, errors) is not { } command)
        {
            return PlaytestAnswers.Invalid(PlaytestRequestBodies.Freeze(errors));
        }

        return Command(transport, sessionId, await transport.ActAsync(OwnerId(context), sessionId, command, cancellationToken));
    }

    private static async Task<IResult> AdvanceAsync(HttpContext context, string sessionId, CancellationToken cancellationToken)
    {
        var transport = Transport(context);
        if (await transport.RulesUnavailableAsync(PlaytestRoutes.Advance, cancellationToken) is { } rules)
        {
            return PlaytestAnswers.Unavailable(rules);
        }

        var (refusal, root) = await ReadObjectAsync(context, cancellationToken);
        if (refusal is not null)
        {
            return refusal;
        }

        var errors = new Dictionary<string, List<string>>(StringComparer.Ordinal);
        if (PlaytestRequestBodies.Advance(root!.Value, errors) is not { } command)
        {
            return PlaytestAnswers.Invalid(PlaytestRequestBodies.Freeze(errors));
        }

        return Command(transport, sessionId, await transport.AdvanceAsync(OwnerId(context), sessionId, command, cancellationToken));
    }

    private static async Task<IResult> DeleteAsync(HttpContext context, string sessionId, CancellationToken cancellationToken)
    {
        var transport = Transport(context);
        if (await transport.RulesUnavailableAsync(PlaytestRoutes.Delete, cancellationToken) is { } rules)
        {
            return PlaytestAnswers.Unavailable(rules);
        }

        return transport.Delete(OwnerId(context), sessionId)
            ? TypedResults.NoContent()
            : PlaytestAnswers.SessionNotFound();
    }

    /// <summary>The answer of an action or continue. Only a live session's own handle is echoed.</summary>
    private static IResult Command(PlaytestTransport transport, string sessionId, PlaytestCommandAnswer answer) => answer switch
    {
        PlaytestCommandAnswer.Applied applied => TypedResults.Ok(new PlaytestCommandResponse(
            Session(transport, sessionId, applied.State),
            applied.StopReason,
            applied.AiSteps,
            false,
            applied.AiFailureReason)),
        PlaytestCommandAnswer.Replayed replayed => TypedResults.Ok(new PlaytestCommandResponse(
            Session(transport, sessionId, replayed.State),
            replayed.State.LastStopReason,
            0,
            true,
            null)),
        PlaytestCommandAnswer.Rejected rejected => PlaytestAnswers.ActionRejected(rejected.Reason),
        PlaytestCommandAnswer.Conflict conflict => PlaytestAnswers.StateConflict(Session(transport, sessionId, conflict.Current)),
        PlaytestCommandAnswer.Reused => PlaytestAnswers.CommandReused(),
        PlaytestCommandAnswer.Stale stale => PlaytestAnswers.Stale(stale.StaleDeckIds),
        PlaytestCommandAnswer.DecksUnavailable unavailable => PlaytestAnswers.DecksUnavailable(unavailable.State),
        PlaytestCommandAnswer.NotFound => PlaytestAnswers.SessionNotFound(),
        _ => throw new InvalidOperationException("Unknown playtest command answer."),
    };

    /// <summary>A preparation that did not evaluate a table.</summary>
    private static IResult Refused(PlaytestPreparation preparation) => preparation switch
    {
        PlaytestPreparation.DeckNotFound => PlaytestAnswers.DeckNotFound(),
        PlaytestPreparation.RequestInvalid invalid => PlaytestAnswers.InvalidOpponents(invalid.Message),
        PlaytestPreparation.DecksUnavailable unavailable => PlaytestAnswers.DecksUnavailable(unavailable.State),
        PlaytestPreparation.CatalogUnavailable unavailable => PlaytestAnswers.CatalogUnavailable(unavailable.State),
        PlaytestPreparation.RulesUnavailable unavailable => PlaytestAnswers.Unavailable(unavailable.State),
        _ => throw new InvalidOperationException("Unknown playtest preparation refusal."),
    };

    private static PlaytestSessionResponse Session(PlaytestTransport transport, string sessionId, PlaytestSessionState state) =>
        PlaytestSessionResponse.From(sessionId, transport.View(state), state.Table.Assignments);

    /// <summary>
    /// The 413 or body syntax <c>400</c>, then the opponent list. An invalid list is answered only
    /// after the route deck is known to be the owner's: an unknown or foreign deck is the
    /// <c>404</c>, which comes before any opponent check.
    /// </summary>
    private static async Task<(IResult? Refusal, PlaytestTableBody? Body)> ReadTableAsync(
        HttpContext context,
        string route,
        Guid deckId,
        CancellationToken cancellationToken)
    {
        var (refusal, root) = await ReadObjectAsync(context, cancellationToken);
        if (refusal is not null)
        {
            return (refusal, null);
        }

        var errors = new Dictionary<string, List<string>>(StringComparer.Ordinal);
        if (PlaytestRequestBodies.Table(root!.Value, errors) is { } body)
        {
            return (null, body);
        }

        return await Transport(context).DeckNotFoundAsync(route, OwnerId(context), deckId, cancellationToken)
            ? (PlaytestAnswers.DeckNotFound(), null)
            : (PlaytestAnswers.Invalid(PlaytestRequestBodies.Freeze(errors)), null);
    }

    /// <summary>The 16 KiB limit, then one JSON object: the <c>413</c>, or the <c>400</c> keyed <c>body</c>.</summary>
    private static async Task<(IResult? Refusal, System.Text.Json.JsonElement? Root)> ReadObjectAsync(
        HttpContext context,
        CancellationToken cancellationToken)
    {
        var read = await PlaytestRequestBodies.ReadAsync(context.Request, cancellationToken);
        if (read.TooLarge)
        {
            return (PlaytestAnswers.PayloadTooLarge(), null);
        }

        return read.Root is { } root ? (null, root) : (PlaytestAnswers.Invalid(read.Errors), null);
    }

    private static Guid OwnerId(HttpContext context) =>
        context.RequestServices.GetRequiredService<ICurrentUserAccessor>().GetRequired().UserId;

    private static PlaytestTransport Transport(HttpContext context) =>
        context.RequestServices.GetRequiredService<PlaytestTransport>();

    private static RouteHandlerBuilder WithBodyLimit(this RouteHandlerBuilder builder) =>
        builder
            .WithMetadata(new RequestSizeLimitAttribute(PlaytestRequestBodies.MaxBodyBytes))
            .ProducesProblem(StatusCodes.Status413PayloadTooLarge, ProblemContentType)
            .WithProblemTypes(StatusCodes.Status413PayloadTooLarge, ProblemTypes.PayloadTooLarge);

    /// <summary>The session <c>401</c> and the rules or identity <c>503</c>.</summary>
    private static RouteHandlerBuilder ProducesSafeFailures(this RouteHandlerBuilder builder) =>
        builder
            .ProducesProblem(StatusCodes.Status401Unauthorized, ProblemContentType)
            .Produces<PlaytestUnavailableProblem>(StatusCodes.Status503ServiceUnavailable, ProblemContentType)
            .WithProblemTypes(StatusCodes.Status401Unauthorized, ProblemTypes.Unauthenticated)
            .WithProblemTypes(
                StatusCodes.Status503ServiceUnavailable,
                PlaytestProblemTypes.Unavailable,
                ProblemTypes.IdentityUnavailable);

    /// <summary>
    /// The safe failures plus the antiforgery <c>400</c> of an unsafe method and, for a method
    /// with a body, the field-validation <c>400</c>, and the principal-changed <c>409</c>.
    /// </summary>
    private static RouteHandlerBuilder ProducesUnsafeFailures(this RouteHandlerBuilder builder, bool validation = true)
    {
        string[] badRequestTypes = validation ? [ProblemTypes.Validation, ProblemTypes.Antiforgery] : [ProblemTypes.Antiforgery];
        if (validation)
        {
            builder.ProducesValidationProblem();
        }

        return builder
            .ProducesProblem(StatusCodes.Status400BadRequest, ProblemContentType)
            .Produces<PlaytestConflictProblem>(StatusCodes.Status409Conflict, ProblemContentType)
            .ProducesSafeFailures()
            .WithProblemTypes(StatusCodes.Status400BadRequest, badRequestTypes)
            .WithProblemTypes(StatusCodes.Status409Conflict, ProblemTypes.PrincipalChanged);
    }

    private static RouteHandlerBuilder ProducesNotFound(this RouteHandlerBuilder builder, params string[] types) =>
        builder
            .Produces<PlaytestProblem>(StatusCodes.Status404NotFound, ProblemContentType)
            .WithProblemTypes(StatusCodes.Status404NotFound, types);

    /// <summary>The command <c>409</c>s beside the principal-changed one.</summary>
    private static RouteHandlerBuilder ProducesCommandConflicts(this RouteHandlerBuilder builder) =>
        builder.WithProblemTypes(
            StatusCodes.Status409Conflict,
            PlaytestProblemTypes.Stale,
            PlaytestProblemTypes.StateConflict,
            PlaytestProblemTypes.CommandReused);

    private static RouteHandlerBuilder ProducesUnprocessable(this RouteHandlerBuilder builder, string type) =>
        builder
            .Produces<PlaytestUnprocessableProblem>(StatusCodes.Status422UnprocessableEntity, ProblemContentType)
            .WithProblemTypes(StatusCodes.Status422UnprocessableEntity, type);

    /// <summary>A Decks contract answered unavailable: setup, readiness, start, and the freshness check of a command.</summary>
    private static RouteHandlerBuilder ProducesDecksUnavailable(this RouteHandlerBuilder builder) =>
        builder.WithProblemTypes(StatusCodes.Status503ServiceUnavailable, PlaytestSharedProblemTypes.DecksUnavailable);

    private static RouteHandlerBuilder ProducesCatalogUnavailable(this RouteHandlerBuilder builder) =>
        builder.WithProblemTypes(StatusCodes.Status503ServiceUnavailable, PlaytestSharedProblemTypes.CatalogUnavailable);

    /// <summary>Describes the deck and session route values.</summary>
    private static RouteHandlerBuilder DescribesIdentifiers(this RouteHandlerBuilder builder) =>
        builder.AddOpenApiOperationTransformer(static (operation, _, _) =>
        {
            foreach (var parameter in (operation.Parameters ?? []).OfType<OpenApiParameter>())
            {
                parameter.Description = parameter.Name switch
                {
                    DeckRouteValue => DeckIdentifierDescription,
                    SessionRouteValue => SessionIdentifierDescription,
                    _ => parameter.Description,
                };
            }

            return Task.CompletedTask;
        });

    /// <summary>
    /// Documents a required JSON body of <typeparamref name="TBody"/> without <c>Accepts</c>
    /// metadata, which would also make routing match only JSON requests, so a request with
    /// another media type would reach the fallback instead of the handler that answers it.
    /// </summary>
    private static RouteHandlerBuilder DescribesJsonBody<TBody>(this RouteHandlerBuilder builder) =>
        builder.AddOpenApiOperationTransformer(static async (operation, context, cancellationToken) =>
        {
            var document = context.Document ?? throw new InvalidOperationException("The operation has no document.");
            var id = typeof(TBody).Name;
            var schema = await context.GetOrCreateSchemaAsync(typeof(TBody), null, cancellationToken);
            document.AddComponent<IOpenApiSchema>(id, schema);
            operation.RequestBody = new OpenApiRequestBody
            {
                Required = true,
                Content = new Dictionary<string, IOpenApiMediaType>(StringComparer.Ordinal)
                {
                    [JsonContentType] = new OpenApiMediaType { Schema = new OpenApiSchemaReference(id, document) },
                },
            };
        });
}

// The documented request bodies. The handlers read bodies by hand (PlaytestRequestBodies); these
// records only describe them in the application document.

/// <summary>A readiness check or a start: the three opponent decks, in seat order <c>p2</c> to <c>p4</c>.</summary>
internal sealed record PlaytestTableRequestBody(IReadOnlyList<string> OpponentDeckIds);

/// <summary>
/// An action: a fresh <c>commandId</c> per intent (a retry reuses it), the <c>stateHash</c> the
/// action was chosen from, one of <c>legalActions[].id</c>, and the choices its inputs declare.
/// </summary>
internal sealed record PlaytestActionRequestBody(
    Guid CommandId,
    string ExpectedStateHash,
    string ActionId,
    PlaytestChoicesRequestBody? Choices);

/// <summary>
/// The choices an action's published inputs may declare; any other member is rejected.
/// <c>attackers</c> and <c>blockers</c> each send published option values, at most one row per
/// creature. <c>objectIds</c> sends the published hand cards a mulligan puts on the bottom, each
/// once, exactly as many as are owed.
/// </summary>
internal sealed record PlaytestChoicesRequestBody(
    string? TargetObjectId,
    string? TargetPlayerId,
    bool? ScryBottom,
    bool? PayLife,
    long? XValue,
    string? ManaColor,
    string? RevealCardId,
    string? LibraryCardId,
    IReadOnlyList<PlaytestAttackRowRequestBody>? Attackers,
    IReadOnlyList<PlaytestBlockRowRequestBody>? Blockers,
    IReadOnlyList<string>? ObjectIds);

/// <summary>One attack row, as the declare-attackers option's value publishes it.</summary>
internal sealed record PlaytestAttackRowRequestBody(
    [property: JsonPropertyName("attacker_id")] string AttackerId,
    [property: JsonPropertyName("defending_player_id")] string DefendingPlayerId);

/// <summary>One block row, as the declare-blockers option's value publishes it.</summary>
internal sealed record PlaytestBlockRowRequestBody(
    [property: JsonPropertyName("blocker_id")] string BlockerId,
    [property: JsonPropertyName("attacker_id")] string AttackerId);

/// <summary>A continue after <c>budget_exhausted</c>.</summary>
internal sealed record PlaytestAdvanceRequestBody(Guid CommandId, string ExpectedStateHash);
