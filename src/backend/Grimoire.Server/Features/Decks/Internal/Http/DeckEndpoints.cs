using Grimoire.Server.Features.Accounts.Contracts;
using Grimoire.Server.Features.Decks.Internal.Construction;
using Grimoire.Server.Features.Decks.Internal.Import.Preview;
using Grimoire.Server.Features.Decks.Internal.Persistence;
using Grimoire.Server.Http;
using Grimoire.Server.Infrastructure.Diagnostics;
using Microsoft.AspNetCore.Mvc;
using Microsoft.OpenApi;

namespace Grimoire.Server.Features.Decks.Internal.Http;

/// <summary>
/// <c>/app-api/decks/**</c>, the browser's only deck surface. There is no bearer deck API.
/// <list type="bullet">
/// <item><b>Pipeline.</b> Every operation is behind the session-only
/// <see cref="AccountsPolicies.AuthenticatedUser"/> policy, so a bearer token without a
/// session gets the <c>401</c> before any handler runs. Unsafe methods pass the
/// expected-user and antiforgery filters. Failures are Problem Details with the app-api
/// instance; the application document lists each operation, and the public document none.</item>
/// <item><b>Order.</b> The deck availability gate first (<c>503</c>
/// <c>decks-unavailable</c>); then, for a body, the 512 KiB limit (<c>413</c>) and request
/// syntax (<c>400</c>); then the deck identifier, where a malformed one answers
/// <c>404</c> <c>deck-not-found</c> without calling a service; then the service, which
/// decides ownership, items, and values. Syntax comes before the identifier, so a malformed
/// and a well-formed unknown identifier answer the same.</item>
/// <item><b>Owner.</b> Every service call passes the session user's identifier; nothing in a
/// request names an owner.</item>
/// <item><b>Redaction.</b> The transport logs nothing itself. The gate emits the
/// deck-unavailable event, and the services emit the construction and import events with
/// tokens and counts only.</item>
/// </list>
/// All routes are literal under the prefix, so they outrank the <c>/app-api/{**path}</c>
/// fallback, and identifiers bind as strings, so a malformed one is answered here.
/// </summary>
internal static class DeckEndpoints
{
    public const string Prefix = "/app-api/decks";
    public const string DecksTag = "Decks";
    public const string DeckRouteValue = "id";
    public const string EntryRouteValue = "entryId";
    public const string CommanderRouteValue = "commanderId";

    private const int UuidLength = 36;
    private const string JsonContentType = "application/json";
    private const string ProblemContentType = "application/problem+json";
    private const string MultipartContentType = "multipart/form-data";
    private const string QuantityMember = "quantity";

    private const string DeckIdentifierDescription =
        "Deck UUID, in its 36-character hyphenated form. Any other value is deck-not-found.";

    private const string ItemIdentifierDescription =
        "UUID, in its 36-character hyphenated form. Any other value is deck-item-not-found.";

    public static void Map(IEndpointRouteBuilder endpoints)
    {
        ArgumentNullException.ThrowIfNull(endpoints);

        var group = endpoints
            .MapGroup(Prefix)
            .RequireAuthorization(AccountsPolicies.AuthenticatedUser)
            .RequireAppApiRequestProtection()
            .WithTags(DecksTag);

        group
            .MapGet("", ListAsync)
            .WithName("ListDecks")
            .WithSummary("List the signed-in user's decks, most recently updated first")
            .Produces<DeckListResponse>(StatusCodes.Status200OK)
            .ProducesSafeFailures();

        group
            .MapPost("", CreateAsync)
            .WithName("CreateDeck")
            .WithSummary("Create a deck, optionally importing a deck list in replace_all mode")
            .WithBodyLimit()
            .DescribesJsonBody<DeckCreateRequestBody>()
            .Produces<DeckWorkspaceResponse>(StatusCodes.Status201Created)
            .ProducesUnsafeFailures()
            .ProducesConflicts(DeckProblemTypes.Conflict, DeckProblemTypes.ImportStale)
            .ProducesImportIncomplete()
            .DescribesExactIntegers();

        group
            .MapGet("/{id}", GetAsync)
            .WithName("GetDeck")
            .WithSummary("Read one deck's workspace")
            .Produces<DeckWorkspaceResponse>(StatusCodes.Status200OK)
            .ProducesSafeFailures()
            .ProducesNotFound(DeckProblemTypes.DeckNotFound)
            .DescribesIdentifiers();

        group
            .MapPatch("/{id}", UpdateAsync)
            .WithName("UpdateDeck")
            .WithSummary("Update a deck's name, format, or notes")
            .WithBodyLimit()
            .DescribesJsonBody<DeckMetadataRequestBody>()
            .Produces<DeckWorkspaceResponse>(StatusCodes.Status200OK)
            .ProducesUnsafeFailures()
            .ProducesNotFound(DeckProblemTypes.DeckNotFound)
            .ProducesConflicts(DeckProblemTypes.Conflict)
            .DescribesIdentifiers();

        group
            .MapDelete("/{id}", DeleteAsync)
            .WithName("DeleteDeck")
            .WithSummary("Delete a deck with its entries and commanders")
            .Produces(StatusCodes.Status204NoContent)
            .ProducesUnsafeFailures(validation: false)
            .ProducesNotFound(DeckProblemTypes.DeckNotFound)
            .ProducesConflicts(DeckProblemTypes.Conflict)
            .DescribesIdentifiers();

        group
            .MapPut("/{id}/entries", PutEntryAsync)
            .WithName("PutDeckEntry")
            .WithSummary("Add an entry, or replace the quantity of the entry with the same section, Oracle card, and print")
            .WithBodyLimit()
            .DescribesJsonBody<DeckEntryPutRequestBody>()
            .Produces<DeckWorkspaceResponse>(StatusCodes.Status200OK)
            .ProducesUnsafeFailures()
            .ProducesNotFound(DeckProblemTypes.DeckNotFound)
            .ProducesConflicts(DeckProblemTypes.Conflict)
            .DescribesIdentifiers();

        group
            .MapPatch("/{id}/entries/{entryId}", SetEntryQuantityAsync)
            .WithName("UpdateDeckEntry")
            .WithSummary("Change an entry's quantity; zero removes the entry")
            .WithBodyLimit()
            .DescribesJsonBody<DeckEntryQuantityRequestBody>()
            .Produces<DeckWorkspaceResponse>(StatusCodes.Status200OK)
            .ProducesUnsafeFailures()
            .ProducesNotFound(DeckProblemTypes.DeckNotFound, DeckProblemTypes.ItemNotFound)
            .ProducesConflicts(DeckProblemTypes.Conflict)
            .DescribesIdentifiers();

        group
            .MapDelete("/{id}/entries/{entryId}", RemoveEntryAsync)
            .WithName("RemoveDeckEntry")
            .WithSummary("Remove an entry")
            .Produces<DeckWorkspaceResponse>(StatusCodes.Status200OK)
            .ProducesUnsafeFailures(validation: false)
            .ProducesNotFound(DeckProblemTypes.DeckNotFound, DeckProblemTypes.ItemNotFound)
            .ProducesConflicts(DeckProblemTypes.Conflict)
            .DescribesIdentifiers();

        group
            .MapPost("/{id}/commanders", DesignateCommanderAsync)
            .WithName("DesignateDeckCommander")
            .WithSummary("Designate a commander, removing that card's entries")
            .WithBodyLimit()
            .DescribesJsonBody<DeckCommanderRequestBody>()
            .Produces<DeckWorkspaceResponse>(StatusCodes.Status200OK)
            .ProducesUnsafeFailures()
            .ProducesNotFound(DeckProblemTypes.DeckNotFound)
            .ProducesConflicts(DeckProblemTypes.Conflict)
            .DescribesIdentifiers();

        group
            .MapDelete("/{id}/commanders/{commanderId}", RemoveCommanderAsync)
            .WithName("RemoveDeckCommander")
            .WithSummary("Remove a commander designation")
            .Produces<DeckWorkspaceResponse>(StatusCodes.Status200OK)
            .ProducesUnsafeFailures(validation: false)
            .ProducesNotFound(DeckProblemTypes.DeckNotFound, DeckProblemTypes.ItemNotFound)
            .ProducesConflicts(DeckProblemTypes.Conflict)
            .DescribesIdentifiers();

        group
            .MapPost("/{id}/import/preview", PreviewTextAsync)
            .WithName("PreviewDeckImport")
            .WithSummary("Preview pasted deck-list text without changing the deck")
            .WithBodyLimit()
            .DescribesJsonBody<DeckImportPreviewRequestBody>()
            .Produces<DeckImportPreviewResponse>(StatusCodes.Status200OK)
            .ProducesUnsafeFailures()
            .ProducesNotFound(DeckProblemTypes.DeckNotFound)
            .DescribesIdentifiers()
            .DescribesExactIntegers();

        group
            .MapPost("/{id}/import/preview-file", PreviewFileAsync)
            .WithName("PreviewDeckImportFile")
            .WithSummary("Preview one uploaded .txt, .dec, .deck, or .list deck-list file without changing the deck")
            .WithBodyLimit()
            .DescribesUploadBody()
            .Produces<DeckImportPreviewResponse>(StatusCodes.Status200OK)
            .ProducesUnsafeFailures()
            .ProducesNotFound(DeckProblemTypes.DeckNotFound)
            .DescribesIdentifiers()
            .DescribesExactIntegers();

        group
            .MapPost("/{id}/import/apply", ApplyAsync)
            .WithName("ApplyDeckImport")
            .WithSummary("Apply a held preview after rebuilding and verifying it")
            .WithBodyLimit()
            .DescribesJsonBody<DeckImportApplyRequestBody>()
            .Produces<DeckImportApplyResponse>(StatusCodes.Status200OK)
            .ProducesUnsafeFailures()
            .ProducesNotFound(DeckProblemTypes.DeckNotFound)
            .ProducesConflicts(DeckProblemTypes.ImportStale)
            .ProducesImportIncomplete()
            .DescribesIdentifiers()
            .DescribesExactIntegers();
    }

    /// <summary>Only the 36-character hyphenated UUID form, in either case.</summary>
    internal static Guid? BindIdentifier(string? value) =>
        value is { Length: UuidLength } && Guid.TryParseExact(value, "D", out var id) ? id : null;

    private static async Task<IResult> ListAsync(HttpContext context, CancellationToken cancellationToken)
    {
        if (await GateAsync(context, cancellationToken) is { } refusal)
        {
            return refusal;
        }

        var decks = await Workspaces(context).ListAsync(OwnerId(context), cancellationToken);
        return TypedResults.Ok(new DeckListResponse([.. decks.Select(DeckSummaryResponse.From)]));
    }

    private static async Task<IResult> CreateAsync(HttpContext context, CancellationToken cancellationToken)
    {
        if (await GateAsync(context, cancellationToken) is { } refusal)
        {
            return refusal;
        }

        var (bodyRefusal, members) = await ReadJsonAsync(context, cancellationToken);
        if (bodyRefusal is not null)
        {
            return bodyRefusal;
        }

        var request = new DeckCreateRequest(
            members.OptionalText(DeckRequestFields.Name),
            members.OptionalString(DeckRequestFields.Format),
            members.OptionalText(DeckRequestFields.Notes),
            members.OptionalString(DeckRequestFields.ImportText));
        if (!members.Errors.IsEmpty)
        {
            return DeckAnswers.Invalid(members.Errors.ToDictionary());
        }

        return Answer(await Construction(context).CreateAsync(OwnerId(context), request, cancellationToken));
    }

    private static async Task<IResult> GetAsync(HttpContext context, string id, CancellationToken cancellationToken)
    {
        if (await GateAsync(context, cancellationToken) is { } refusal)
        {
            return refusal;
        }

        if (BindIdentifier(id) is not { } deckId)
        {
            return DeckAnswers.DeckNotFound();
        }

        return await Workspaces(context).ReadAsync(OwnerId(context), deckId, cancellationToken) is { } workspace
            ? TypedResults.Ok(DeckWorkspaceResponse.From(workspace))
            : DeckAnswers.DeckNotFound();
    }

    private static async Task<IResult> UpdateAsync(HttpContext context, string id, CancellationToken cancellationToken)
    {
        if (await GateAsync(context, cancellationToken) is { } refusal)
        {
            return refusal;
        }

        var (bodyRefusal, members) = await ReadJsonAsync(context, cancellationToken);
        if (bodyRefusal is not null)
        {
            return bodyRefusal;
        }

        var change = new DeckMetadataChange(
            members.OptionalText(DeckRequestFields.Name),
            members.OptionalString(DeckRequestFields.Format),
            members.OptionalText(DeckRequestFields.Notes));
        if (!members.Errors.IsEmpty)
        {
            return DeckAnswers.Invalid(members.Errors.ToDictionary());
        }

        if (BindIdentifier(id) is not { } deckId)
        {
            return DeckAnswers.DeckNotFound();
        }

        return Answer(await Construction(context).UpdateMetadataAsync(OwnerId(context), deckId, change, cancellationToken));
    }

    private static async Task<IResult> DeleteAsync(HttpContext context, string id, CancellationToken cancellationToken)
    {
        if (await GateAsync(context, cancellationToken) is { } refusal)
        {
            return refusal;
        }

        if (BindIdentifier(id) is not { } deckId)
        {
            return DeckAnswers.DeckNotFound();
        }

        return Answer(await Construction(context).DeleteAsync(OwnerId(context), deckId, cancellationToken));
    }

    private static async Task<IResult> PutEntryAsync(HttpContext context, string id, CancellationToken cancellationToken)
    {
        if (await GateAsync(context, cancellationToken) is { } refusal)
        {
            return refusal;
        }

        var (bodyRefusal, members) = await ReadJsonAsync(context, cancellationToken);
        if (bodyRefusal is not null)
        {
            return bodyRefusal;
        }

        var section = members.OptionalString(DeckRequestFields.Section);
        var oracleCardId = members.RequiredGuid(DeckRequestFields.OracleCardId);
        var catalogPrintId = members.OptionalGuid(DeckRequestFields.CatalogPrintId);
        var quantity = members.RequiredInteger(DeckRequestFields.Quantity);
        if (!members.Errors.IsEmpty || oracleCardId is null || quantity is null)
        {
            return DeckAnswers.Invalid(members.Errors.ToDictionary());
        }

        if (BindIdentifier(id) is not { } deckId)
        {
            return DeckAnswers.DeckNotFound();
        }

        var entry = new DeckEntryPut(section, oracleCardId.Value, catalogPrintId, quantity.Value);
        return Answer(await Construction(context).PutEntryAsync(OwnerId(context), deckId, entry, cancellationToken));
    }

    private static async Task<IResult> SetEntryQuantityAsync(
        HttpContext context,
        string id,
        string entryId,
        CancellationToken cancellationToken)
    {
        if (await GateAsync(context, cancellationToken) is { } refusal)
        {
            return refusal;
        }

        var (bodyRefusal, members) = await ReadJsonAsync(context, cancellationToken);
        if (bodyRefusal is not null)
        {
            return bodyRefusal;
        }

        var quantity = members.RequiredInteger(DeckRequestFields.Quantity);
        if (!members.Errors.IsEmpty || quantity is null)
        {
            return DeckAnswers.Invalid(members.Errors.ToDictionary());
        }

        if (BindIdentifier(id) is not { } deckId)
        {
            return DeckAnswers.DeckNotFound();
        }

        // A malformed entry identifier goes on as null: the service answers it after the deck lock.
        return Answer(await Construction(context).SetEntryQuantityAsync(
            OwnerId(context),
            deckId,
            BindIdentifier(entryId),
            quantity.Value,
            cancellationToken));
    }

    private static async Task<IResult> RemoveEntryAsync(
        HttpContext context,
        string id,
        string entryId,
        CancellationToken cancellationToken)
    {
        if (await GateAsync(context, cancellationToken) is { } refusal)
        {
            return refusal;
        }

        if (BindIdentifier(id) is not { } deckId)
        {
            return DeckAnswers.DeckNotFound();
        }

        return Answer(await Construction(context).RemoveEntryAsync(
            OwnerId(context),
            deckId,
            BindIdentifier(entryId),
            cancellationToken));
    }

    private static async Task<IResult> DesignateCommanderAsync(HttpContext context, string id, CancellationToken cancellationToken)
    {
        if (await GateAsync(context, cancellationToken) is { } refusal)
        {
            return refusal;
        }

        var (bodyRefusal, members) = await ReadJsonAsync(context, cancellationToken);
        if (bodyRefusal is not null)
        {
            return bodyRefusal;
        }

        var oracleCardId = members.RequiredGuid(DeckRequestFields.OracleCardId);
        var catalogPrintId = members.OptionalGuid(DeckRequestFields.CatalogPrintId);
        var role = members.OptionalString(DeckRequestFields.Role);
        if (!members.Errors.IsEmpty || oracleCardId is null)
        {
            return DeckAnswers.Invalid(members.Errors.ToDictionary());
        }

        if (BindIdentifier(id) is not { } deckId)
        {
            return DeckAnswers.DeckNotFound();
        }

        var designation = new DeckCommanderDesignation(oracleCardId.Value, catalogPrintId, role);
        return Answer(await Construction(context).DesignateCommanderAsync(OwnerId(context), deckId, designation, cancellationToken));
    }

    private static async Task<IResult> RemoveCommanderAsync(
        HttpContext context,
        string id,
        string commanderId,
        CancellationToken cancellationToken)
    {
        if (await GateAsync(context, cancellationToken) is { } refusal)
        {
            return refusal;
        }

        if (BindIdentifier(id) is not { } deckId)
        {
            return DeckAnswers.DeckNotFound();
        }

        return Answer(await Construction(context).RemoveCommanderAsync(
            OwnerId(context),
            deckId,
            BindIdentifier(commanderId),
            cancellationToken));
    }

    private static async Task<IResult> PreviewTextAsync(HttpContext context, string id, CancellationToken cancellationToken)
    {
        if (await GateAsync(context, cancellationToken) is { } refusal)
        {
            return refusal;
        }

        var (bodyRefusal, members) = await ReadJsonAsync(context, cancellationToken);
        if (bodyRefusal is not null)
        {
            return bodyRefusal;
        }

        var mode = members.RequiredMode(DeckRequestFields.Mode);
        var text = members.RequiredString(DeckRequestFields.Text);
        if (!members.Errors.IsEmpty || mode is null || text is null)
        {
            return DeckAnswers.Invalid(members.Errors.ToDictionary());
        }

        if (BindIdentifier(id) is not { } deckId)
        {
            return DeckAnswers.DeckNotFound();
        }

        var outcome = await Imports(context).PreviewAsync(
            OwnerId(context),
            deckId,
            mode.Value,
            System.Text.Encoding.UTF8.GetBytes(text),
            DeckImportSource.Text,
            cancellationToken);
        return AnswerPreview(outcome);
    }

    private static async Task<IResult> PreviewFileAsync(HttpContext context, string id, CancellationToken cancellationToken)
    {
        if (await GateAsync(context, cancellationToken) is { } refusal)
        {
            return refusal;
        }

        var body = await DeckRequestBodies.ReadAsync(context.Request, cancellationToken);
        if (body.TooLarge)
        {
            return DeckAnswers.PayloadTooLarge();
        }

        var form = await DeckRequestBodies.ParseUploadAsync(context.Request, body.Bytes, cancellationToken);
        if (form.TooLarge)
        {
            return DeckAnswers.PayloadTooLarge();
        }

        var errors = new DeckValidationErrors();
        if (form.Validate(errors) is not { } upload)
        {
            return DeckAnswers.Invalid(errors.ToDictionary());
        }

        if (BindIdentifier(id) is not { } deckId)
        {
            return DeckAnswers.DeckNotFound();
        }

        // The file's raw bytes go to the parser, which answers encoding and size itself.
        var outcome = await Imports(context).PreviewAsync(
            OwnerId(context),
            deckId,
            upload.Mode,
            upload.File.Content,
            DeckImportSource.File,
            cancellationToken);
        return AnswerPreview(outcome);
    }

    private static async Task<IResult> ApplyAsync(HttpContext context, string id, CancellationToken cancellationToken)
    {
        if (await GateAsync(context, cancellationToken) is { } refusal)
        {
            return refusal;
        }

        var (bodyRefusal, members) = await ReadJsonAsync(context, cancellationToken);
        if (bodyRefusal is not null)
        {
            return bodyRefusal;
        }

        var mode = members.RequiredMode(DeckRequestFields.Mode);
        var text = members.RequiredString(DeckRequestFields.Text);
        var deckFingerprint = members.RequiredString(DeckRequestFields.DeckFingerprint);
        var previewFingerprint = members.RequiredString(DeckRequestFields.PreviewFingerprint);
        if (!members.Errors.IsEmpty || mode is null || text is null || deckFingerprint is null || previewFingerprint is null)
        {
            return DeckAnswers.Invalid(members.Errors.ToDictionary());
        }

        if (BindIdentifier(id) is not { } deckId)
        {
            return DeckAnswers.DeckNotFound();
        }

        var outcome = await Imports(context).ApplyAsync(
            OwnerId(context),
            deckId,
            new DeckImportApplyRequest(mode.Value, text, deckFingerprint, previewFingerprint),
            cancellationToken);
        return outcome switch
        {
            DeckImportApplyOutcome.Applied { Workspace: var workspace, MutationSummary: var summary } => TypedResults.Ok(
                new DeckImportApplyResponse(
                    DeckWorkspaceResponse.From(workspace),
                    DeckImportMutationSummaryResponse.From(summary))),
            DeckImportApplyOutcome.NotFound => DeckAnswers.DeckNotFound(),
            DeckImportApplyOutcome.Stale => DeckAnswers.ImportStale(),
            DeckImportApplyOutcome.Incomplete { Preview: var preview } => DeckAnswers.ImportIncomplete(preview),
            _ => throw new InvalidOperationException("Unknown deck import apply outcome.")
        };
    }

    private static IResult AnswerPreview(DeckImportPreviewOutcome outcome) => outcome switch
    {
        DeckImportPreviewOutcome.Previewed { Preview: var preview } => TypedResults.Ok(DeckImportPreviewResponse.From(preview)),
        DeckImportPreviewOutcome.NotFound => DeckAnswers.DeckNotFound(),
        _ => throw new InvalidOperationException("Unknown deck import preview outcome.")
    };

    private static IResult Answer(DeckConstructionOutcome outcome) => outcome switch
    {
        DeckConstructionOutcome.Succeeded { Workspace: var workspace } => TypedResults.Ok(DeckWorkspaceResponse.From(workspace)),
        DeckConstructionOutcome.Created { Workspace: var workspace } => TypedResults.Created(
            $"{Prefix}/{workspace.Deck.Id:D}",
            DeckWorkspaceResponse.From(workspace)),
        DeckConstructionOutcome.Deleted => TypedResults.NoContent(),
        DeckConstructionOutcome.NotFound => DeckAnswers.DeckNotFound(),
        DeckConstructionOutcome.ItemNotFound => DeckAnswers.ItemNotFound(),
        DeckConstructionOutcome.Invalid { Errors: var errors } => DeckAnswers.Invalid(errors),
        DeckConstructionOutcome.Conflict => DeckAnswers.Conflict(),
        DeckConstructionOutcome.ImportIncomplete { Preview: var preview } => DeckAnswers.ImportIncomplete(preview),
        DeckConstructionOutcome.ImportStale => DeckAnswers.ImportStale(),
        _ => throw new InvalidOperationException("Unknown deck construction outcome.")
    };

    /// <summary>
    /// The 512 KiB body limit, then one JSON object. A refusal is the <c>413</c>, or the
    /// <c>400</c> keyed <c>body</c> for a body that is not one JSON object.
    /// </summary>
    private static async Task<(IResult? Refusal, DeckJsonMembers Members)> ReadJsonAsync(
        HttpContext context,
        CancellationToken cancellationToken)
    {
        var body = await DeckRequestBodies.ReadAsync(context.Request, cancellationToken);
        if (body.TooLarge)
        {
            return (DeckAnswers.PayloadTooLarge(), DeckJsonMembers.NotAnObject());
        }

        var members = DeckRequestBodies.ParseJson(context.Request, body.Bytes);
        return members.IsObject ? (null, members) : (DeckAnswers.Invalid(members.Errors.ToDictionary()), members);
    }

    /// <summary>
    /// The deck availability gate, before anything else a handler does. It emits the
    /// deck-unavailable event itself when it refuses.
    /// </summary>
    private static async Task<IResult?> GateAsync(HttpContext context, CancellationToken cancellationToken)
    {
        var availability = await context.RequestServices
            .GetRequiredService<IDecksAvailabilityGate>()
            .CheckAsync(DiagnosticEvents.DecksBrowserTransport, cancellationToken);
        return availability.IsAvailable ? null : DeckAnswers.Unavailable(availability.State);
    }

    private static Guid OwnerId(HttpContext context) =>
        context.RequestServices.GetRequiredService<ICurrentUserAccessor>().GetRequired().UserId;

    private static IDeckWorkspaceReader Workspaces(HttpContext context) =>
        context.RequestServices.GetRequiredService<IDeckWorkspaceReader>();

    private static IDeckConstructionService Construction(HttpContext context) =>
        context.RequestServices.GetRequiredService<IDeckConstructionService>();

    private static IDeckImportService Imports(HttpContext context) =>
        context.RequestServices.GetRequiredService<IDeckImportService>();

    private static RouteHandlerBuilder WithBodyLimit(this RouteHandlerBuilder builder) =>
        builder
            .WithMetadata(new RequestSizeLimitAttribute(DeckRequestBodies.MaxBodyBytes))
            .ProducesProblem(StatusCodes.Status413PayloadTooLarge, ProblemContentType)
            .WithProblemTypes(StatusCodes.Status413PayloadTooLarge, ProblemTypes.PayloadTooLarge);

    /// <summary>The session <c>401</c> and the deck or identity <c>503</c>.</summary>
    private static RouteHandlerBuilder ProducesSafeFailures(this RouteHandlerBuilder builder) =>
        builder
            .ProducesProblem(StatusCodes.Status401Unauthorized, ProblemContentType)
            .Produces<DecksUnavailableProblem>(StatusCodes.Status503ServiceUnavailable, ProblemContentType)
            .WithProblemTypes(StatusCodes.Status401Unauthorized, ProblemTypes.Unauthenticated)
            .WithProblemTypes(
                StatusCodes.Status503ServiceUnavailable,
                DeckProblemTypes.Unavailable,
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
            .ProducesProblem(StatusCodes.Status409Conflict, ProblemContentType)
            .ProducesSafeFailures()
            .WithProblemTypes(StatusCodes.Status400BadRequest, badRequestTypes)
            .WithProblemTypes(StatusCodes.Status409Conflict, ProblemTypes.PrincipalChanged);
    }

    private static RouteHandlerBuilder ProducesNotFound(this RouteHandlerBuilder builder, params string[] types) =>
        builder
            .ProducesProblem(StatusCodes.Status404NotFound, ProblemContentType)
            .WithProblemTypes(StatusCodes.Status404NotFound, types);

    /// <summary>
    /// The operation's own <c>409</c> types, beside the principal-changed <c>409</c> that
    /// <see cref="ProducesUnsafeFailures"/> declares.
    /// </summary>
    private static RouteHandlerBuilder ProducesConflicts(this RouteHandlerBuilder builder, params string[] types) =>
        builder.WithProblemTypes(StatusCodes.Status409Conflict, types);

    private static RouteHandlerBuilder ProducesImportIncomplete(this RouteHandlerBuilder builder) =>
        builder
            .Produces<DeckImportIncompleteProblem>(StatusCodes.Status422UnprocessableEntity, ProblemContentType)
            .WithProblemTypes(StatusCodes.Status422UnprocessableEntity, DeckProblemTypes.ImportIncomplete);

    /// <summary>Describes the deck and item identifier route values.</summary>
    private static RouteHandlerBuilder DescribesIdentifiers(this RouteHandlerBuilder builder) =>
        builder.AddOpenApiOperationTransformer(static (operation, _, _) =>
        {
            foreach (var parameter in (operation.Parameters ?? []).OfType<OpenApiParameter>())
            {
                parameter.Description = parameter.Name switch
                {
                    DeckRouteValue => DeckIdentifierDescription,
                    EntryRouteValue => $"Entry {ItemIdentifierDescription}",
                    CommanderRouteValue => $"Commander designation row {ItemIdentifierDescription}",
                    _ => parameter.Description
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
                    [JsonContentType] = new OpenApiMediaType { Schema = new OpenApiSchemaReference(id, document) }
                }
            };
        });

    /// <summary>
    /// Documents an import row's unbounded <c>quantity</c>, which
    /// <see cref="ExactIntegerJsonConverter"/> writes as a JSON integer with its exact digits,
    /// as <c>type: integer</c> with no <c>format</c>, in place of the schema the exporter
    /// infers from <see cref="System.Numerics.BigInteger"/>'s properties.
    /// </summary>
    private static RouteHandlerBuilder DescribesExactIntegers(this RouteHandlerBuilder builder) =>
        builder.AddOpenApiOperationTransformer(static (_, context, _) =>
        {
            if (context.Document?.Components?.Schemas is not { } schemas)
            {
                return Task.CompletedTask;
            }

            if (schemas.TryGetValue(nameof(DeckImportPreviewRowResponse), out var row) &&
                row is OpenApiSchema { Properties: { } properties })
            {
                properties[QuantityMember] = new OpenApiSchema
                {
                    Type = JsonSchemaType.Integer,
                    Description = "The parsed quantity with its exact digits, unbounded; display only."
                };
            }

            schemas.Remove(nameof(System.Numerics.BigInteger));
            return Task.CompletedTask;
        });

    /// <summary>Documents the required multipart body: one <c>mode</c> field and one <c>file</c> part.</summary>
    private static RouteHandlerBuilder DescribesUploadBody(this RouteHandlerBuilder builder) =>
        builder.AddOpenApiOperationTransformer(static async (operation, context, cancellationToken) =>
        {
            var document = context.Document ?? throw new InvalidOperationException("The operation has no document.");
            var modeId = nameof(DeckImportModeToken);
            document.AddComponent<IOpenApiSchema>(
                modeId,
                await context.GetOrCreateSchemaAsync(typeof(DeckImportModeToken), null, cancellationToken));
            operation.RequestBody = new OpenApiRequestBody
            {
                Required = true,
                Content = new Dictionary<string, IOpenApiMediaType>(StringComparer.Ordinal)
                {
                    [MultipartContentType] = new OpenApiMediaType
                    {
                        Schema = new OpenApiSchema
                        {
                            Type = JsonSchemaType.Object,
                            Required = new HashSet<string>(StringComparer.Ordinal)
                            {
                                DeckRequestBodies.ModeField,
                                DeckRequestBodies.FileField
                            },
                            Properties = new Dictionary<string, IOpenApiSchema>(StringComparer.Ordinal)
                            {
                                [DeckRequestBodies.ModeField] = new OpenApiSchemaReference(modeId, document),
                                [DeckRequestBodies.FileField] = new OpenApiSchema
                                {
                                    Type = JsonSchemaType.String,
                                    Format = "binary",
                                    Description = "One .txt, .dec, .deck, or .list deck-list file; its raw bytes are parsed."
                                }
                            }
                        }
                    }
                }
            };
        });
}
