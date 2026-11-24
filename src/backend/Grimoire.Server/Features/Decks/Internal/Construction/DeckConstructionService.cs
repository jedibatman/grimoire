using System.Diagnostics;
using System.Text;
using Grimoire.Server.Features.Catalog.Contracts;
using Grimoire.Server.Features.Decks.Internal.Import.Preview;
using Grimoire.Server.Features.Decks.Internal.Persistence;
using Grimoire.Server.Infrastructure.Diagnostics;

namespace Grimoire.Server.Features.Decks.Internal.Construction;

/// <summary>
/// The one <see cref="IDeckConstructionService"/>. Each mutation runs through
/// <see cref="DeckMutationRunner"/>: deck lock, children, item, values, catalog locks, then
/// writes, with one retry on <c>40P01</c>.
/// </summary>
internal sealed class DeckConstructionService(
    DeckMutationRunner runner,
    DeckImportPreviewBuilder builder,
    ICatalogImportResolver resolver,
    ICatalogDeckCards catalogCards,
    IDeckWorkspaceReader workspaces,
    TimeProvider time,
    ILogger<DeckConstructionService> logger) : IDeckConstructionService
{
    public async Task<DeckConstructionOutcome> CreateAsync(
        Guid ownerId,
        DeckCreateRequest request,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        var errors = new Dictionary<string, List<string>>(StringComparer.Ordinal);
        var name = DeckConstructionRules.Trim(request.Name);
        DeckConstructionRules.Name(name, errors);
        var format = request.Format ?? DeckConstructionTokens.DefaultFormat;
        DeckConstructionRules.Format(format, errors);
        var notes = DeckConstructionRules.Notes(request.Notes);
        DeckConstructionRules.NotesLength(notes, errors);
        if (errors.Count > 0)
        {
            return new DeckConstructionOutcome.Invalid(DeckConstructionRules.Freeze(errors));
        }

        var deckId = Guid.NewGuid();
        DeckRow NewDeck()
        {
            var now = DeckConstructionStore.Now(time);
            return new DeckRow
            {
                Id = deckId,
                Name = name!,
                Format = format,
                Notes = notes,
                UserId = ownerId,
                InsertedAt = now,
                UpdatedAt = now
            };
        }

        if (string.IsNullOrWhiteSpace(request.ImportText))
        {
            return await RunAsync(
                ownerId,
                deckId,
                DeckMutationKind.Create,
                created: true,
                async (attempt, token) =>
                {
                    await DeckConstructionStore.InsertDeckAsync(attempt.Context, NewDeck(), token);
                    await attempt.FaultAsync(DeckConstructionFaultPoint.AfterDeckLock, token);
                    return Commit(null, elapsed => DiagnosticEvents.DeckCreated(logger, withImport: false, elapsed));
                },
                cancellationToken);
        }

        return await CreateWithImportAsync(ownerId, deckId, NewDeck, request.ImportText, cancellationToken);
    }

    public Task<DeckConstructionOutcome> UpdateMetadataAsync(
        Guid ownerId,
        Guid deckId,
        DeckMetadataChange change,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(change);
        return RunAsync(
            ownerId,
            deckId,
            DeckMutationKind.Update,
            created: false,
            async (attempt, token) =>
            {
                var deck = await DeckConstructionStore.LockOwnedDeckAsync(attempt.Context, ownerId, deckId, token);
                if (deck is null)
                {
                    return Done(new DeckConstructionOutcome.NotFound());
                }

                await attempt.FaultAsync(DeckConstructionFaultPoint.AfterDeckLock, token);
                var errors = new Dictionary<string, List<string>>(StringComparer.Ordinal);
                var name = deck.Name;
                if (change.Name is not null)
                {
                    name = DeckConstructionRules.Trim(change.Name)!;
                    DeckConstructionRules.Name(name, errors);
                }

                var format = deck.Format;
                if (change.Format is not null)
                {
                    format = change.Format;
                    DeckConstructionRules.Format(format, errors);
                }

                var notes = deck.Notes;
                if (change.Notes is not null)
                {
                    notes = DeckConstructionRules.Notes(change.Notes);
                    DeckConstructionRules.NotesLength(notes, errors);
                }

                if (errors.Count > 0)
                {
                    return Done(new DeckConstructionOutcome.Invalid(DeckConstructionRules.Freeze(errors)));
                }

                if (string.Equals(name, deck.Name, StringComparison.Ordinal) &&
                    string.Equals(format, deck.Format, StringComparison.Ordinal) &&
                    string.Equals(notes, deck.Notes, StringComparison.Ordinal))
                {
                    // Nothing changed: write nothing, emit nothing, and still succeed.
                    return DeckAttemptResult<ManualAnswer>.RolledBack(new ManualAnswer(null, null));
                }

                deck.Name = name;
                deck.Format = format;
                deck.Notes = notes;
                deck.UpdatedAt = DeckConstructionStore.Now(time);
                await DeckConstructionStore.UpdateDeckAsync(attempt.Context, deck, token);
                return Commit(null, elapsed => DiagnosticEvents.DeckUpdated(logger, elapsed));
            },
            cancellationToken);
    }

    public Task<DeckConstructionOutcome> DeleteAsync(Guid ownerId, Guid deckId, CancellationToken cancellationToken) =>
        RunAsync(
            ownerId,
            deckId,
            DeckMutationKind.Delete,
            created: false,
            async (attempt, token) =>
            {
                var deck = await DeckConstructionStore.LockOwnedDeckAsync(attempt.Context, ownerId, deckId, token);
                if (deck is null)
                {
                    return Done(new DeckConstructionOutcome.NotFound());
                }

                await attempt.FaultAsync(DeckConstructionFaultPoint.AfterDeckLock, token);
                await DeckConstructionStore.DeleteDeckAsync(attempt.Context, deckId, token);
                return Commit(
                    new DeckConstructionOutcome.Deleted(),
                    elapsed => DiagnosticEvents.DeckDeleted(logger, elapsed));
            },
            cancellationToken);

    public async Task<DeckConstructionOutcome> PutEntryAsync(
        Guid ownerId,
        Guid deckId,
        DeckEntryPut entry,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(entry);
        var lookup = await LookUpAsync(entry.OracleCardId, entry.CatalogPrintId, cancellationToken);
        return await RunAsync(
            ownerId,
            deckId,
            DeckMutationKind.Entry,
            created: false,
            async (attempt, token) =>
            {
                var deck = await DeckConstructionStore.LockOwnedDeckAsync(attempt.Context, ownerId, deckId, token);
                if (deck is null)
                {
                    return Done(new DeckConstructionOutcome.NotFound());
                }

                await attempt.FaultAsync(DeckConstructionFaultPoint.AfterDeckLock, token);
                var content = await DeckConstructionStore.ReadContentAsync(attempt.Context, deckId, token);

                var errors = new Dictionary<string, List<string>>(StringComparer.Ordinal);
                if (!DeckConstructionRules.IsEntrySection(entry.Section))
                {
                    DeckConstructionRules.Add(errors, DeckRequestFields.Section, DeckConstructionMessages.Invalid);
                }

                if (entry.Quantity < 1)
                {
                    DeckConstructionRules.Add(errors, DeckRequestFields.Quantity, DeckConstructionMessages.QuantityNotPositive);
                }
                else if (entry.Quantity > int.MaxValue)
                {
                    DeckConstructionRules.Add(errors, DeckRequestFields.Quantity, DeckConstructionMessages.QuantityTooLarge);
                }

                if (content.Commanders.Any(commander => commander.OracleCardId == entry.OracleCardId))
                {
                    DeckConstructionRules.Add(errors, DeckRequestFields.OracleCardId, DeckConstructionMessages.AlreadyCommander);
                }

                if (lookup is null)
                {
                    return errors.Count > 0 ? Invalid(errors) : Done(new DeckConstructionOutcome.Conflict());
                }

                CheckCatalog(lookup, entry.OracleCardId, entry.CatalogPrintId, errors, oracleAlreadyInvalid: errors.ContainsKey(DeckRequestFields.OracleCardId));
                if (errors.Count > 0)
                {
                    return Invalid(errors);
                }

                if (!await LockAsync(attempt, content, entry.OracleCardId, entry.CatalogPrintId, token))
                {
                    return Done(new DeckConstructionOutcome.Conflict());
                }

                await attempt.FaultAsync(DeckConstructionFaultPoint.AfterCatalogLocks, token);
                var section = entry.Section!;
                var exists = content.Entries.Any(row =>
                    row.Section == section &&
                    row.OracleCardId == entry.OracleCardId &&
                    row.CatalogPrintId == entry.CatalogPrintId);
                await DeckConstructionStore.UpsertEntryAsync(
                    attempt.Context,
                    deckId,
                    new DeckEntryInsert(section, entry.OracleCardId, entry.CatalogPrintId, (int)entry.Quantity),
                    DeckConstructionStore.Now(time),
                    token);
                var change = exists ? "updated" : "added";
                return Commit(null, elapsed => DiagnosticEvents.DeckEntryChanged(logger, change, section, elapsed));
            },
            cancellationToken);
    }

    public Task<DeckConstructionOutcome> SetEntryQuantityAsync(
        Guid ownerId,
        Guid deckId,
        Guid? entryId,
        long quantity,
        CancellationToken cancellationToken) =>
        RunAsync(
            ownerId,
            deckId,
            DeckMutationKind.Entry,
            created: false,
            async (attempt, token) =>
            {
                var deck = await DeckConstructionStore.LockOwnedDeckAsync(attempt.Context, ownerId, deckId, token);
                if (deck is null)
                {
                    return Done(new DeckConstructionOutcome.NotFound());
                }

                await attempt.FaultAsync(DeckConstructionFaultPoint.AfterDeckLock, token);
                var content = await DeckConstructionStore.ReadContentAsync(attempt.Context, deckId, token);
                var entry = entryId is { } id ? content.Entries.FirstOrDefault(row => row.Id == id) : null;
                if (entry is null)
                {
                    return Done(new DeckConstructionOutcome.ItemNotFound());
                }

                var errors = new Dictionary<string, List<string>>(StringComparer.Ordinal);
                if (quantity < 0)
                {
                    DeckConstructionRules.Add(errors, DeckRequestFields.Quantity, DeckConstructionMessages.QuantityNegative);
                }
                else if (quantity > int.MaxValue)
                {
                    DeckConstructionRules.Add(errors, DeckRequestFields.Quantity, DeckConstructionMessages.QuantityTooLarge);
                }

                if (errors.Count > 0)
                {
                    return Invalid(errors);
                }

                string change;
                if (quantity == 0)
                {
                    await DeckConstructionStore.DeleteEntriesAsync(attempt.Context, deckId, [entry.Id], token);
                    change = "removed";
                }
                else
                {
                    await DeckConstructionStore.UpdateEntryQuantityAsync(
                        attempt.Context,
                        deckId,
                        entry.Id,
                        (int)quantity,
                        DeckConstructionStore.Now(time),
                        token);
                    change = "updated";
                }

                var section = entry.Section;
                return Commit(null, elapsed => DiagnosticEvents.DeckEntryChanged(logger, change, section, elapsed));
            },
            cancellationToken);

    public Task<DeckConstructionOutcome> RemoveEntryAsync(
        Guid ownerId,
        Guid deckId,
        Guid? entryId,
        CancellationToken cancellationToken) =>
        RunAsync(
            ownerId,
            deckId,
            DeckMutationKind.Entry,
            created: false,
            async (attempt, token) =>
            {
                var deck = await DeckConstructionStore.LockOwnedDeckAsync(attempt.Context, ownerId, deckId, token);
                if (deck is null)
                {
                    return Done(new DeckConstructionOutcome.NotFound());
                }

                await attempt.FaultAsync(DeckConstructionFaultPoint.AfterDeckLock, token);
                var content = await DeckConstructionStore.ReadContentAsync(attempt.Context, deckId, token);
                var entry = entryId is { } id ? content.Entries.FirstOrDefault(row => row.Id == id) : null;
                if (entry is null)
                {
                    return Done(new DeckConstructionOutcome.ItemNotFound());
                }

                await DeckConstructionStore.DeleteEntriesAsync(attempt.Context, deckId, [entry.Id], token);
                var section = entry.Section;
                return Commit(null, elapsed => DiagnosticEvents.DeckEntryChanged(logger, "removed", section, elapsed));
            },
            cancellationToken);

    public async Task<DeckConstructionOutcome> DesignateCommanderAsync(
        Guid ownerId,
        Guid deckId,
        DeckCommanderDesignation designation,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(designation);
        var lookup = await LookUpAsync(designation.OracleCardId, designation.CatalogPrintId, cancellationToken);
        return await RunAsync(
            ownerId,
            deckId,
            DeckMutationKind.Commander,
            created: false,
            async (attempt, token) =>
            {
                var deck = await DeckConstructionStore.LockOwnedDeckAsync(attempt.Context, ownerId, deckId, token);
                if (deck is null)
                {
                    return Done(new DeckConstructionOutcome.NotFound());
                }

                await attempt.FaultAsync(DeckConstructionFaultPoint.AfterDeckLock, token);
                var content = await DeckConstructionStore.ReadContentAsync(attempt.Context, deckId, token);

                var errors = new Dictionary<string, List<string>>(StringComparer.Ordinal);
                var role = designation.Role ?? DeckConstructionTokens.DefaultCommanderRole;
                if (!DeckConstructionRules.IsRole(role))
                {
                    DeckConstructionRules.Add(errors, DeckRequestFields.Role, DeckConstructionMessages.Invalid);
                }

                if (content.Commanders.Any(commander => commander.OracleCardId == designation.OracleCardId))
                {
                    DeckConstructionRules.Add(errors, DeckRequestFields.OracleCardId, DeckConstructionMessages.AlreadyDesignated);
                }

                if (lookup is null)
                {
                    return errors.Count > 0 ? Invalid(errors) : Done(new DeckConstructionOutcome.Conflict());
                }

                CheckCatalog(lookup, designation.OracleCardId, designation.CatalogPrintId, errors, oracleAlreadyInvalid: errors.ContainsKey(DeckRequestFields.OracleCardId));
                if (errors.Count > 0)
                {
                    return Invalid(errors);
                }

                if (!await LockAsync(attempt, content, designation.OracleCardId, designation.CatalogPrintId, token))
                {
                    return Done(new DeckConstructionOutcome.Conflict());
                }

                await attempt.FaultAsync(DeckConstructionFaultPoint.AfterCatalogLocks, token);
                await DeckConstructionStore.DeleteEntriesAsync(
                    attempt.Context,
                    deckId,
                    [.. content.Entries.Where(row => row.OracleCardId == designation.OracleCardId).Select(static row => row.Id)],
                    token);
                var position = content.Commanders.Count == 0
                    ? 0
                    : content.Commanders.Max(static commander => commander.Position) + 1;
                await DeckConstructionStore.InsertCommandersAsync(
                    attempt.Context,
                    deckId,
                    [new DeckCommanderInsert(designation.OracleCardId, designation.CatalogPrintId, role, position)],
                    DeckConstructionStore.Now(time),
                    token);
                var count = content.Commanders.Count + 1;
                return Commit(null, elapsed => DiagnosticEvents.DeckCommanderChanged(logger, "designated", count, elapsed));
            },
            cancellationToken);
    }

    public Task<DeckConstructionOutcome> RemoveCommanderAsync(
        Guid ownerId,
        Guid deckId,
        Guid? commanderId,
        CancellationToken cancellationToken) =>
        RunAsync(
            ownerId,
            deckId,
            DeckMutationKind.Commander,
            created: false,
            async (attempt, token) =>
            {
                var deck = await DeckConstructionStore.LockOwnedDeckAsync(attempt.Context, ownerId, deckId, token);
                if (deck is null)
                {
                    return Done(new DeckConstructionOutcome.NotFound());
                }

                await attempt.FaultAsync(DeckConstructionFaultPoint.AfterDeckLock, token);
                var content = await DeckConstructionStore.ReadContentAsync(attempt.Context, deckId, token);
                var commander = commanderId is { } id ? content.Commanders.FirstOrDefault(row => row.Id == id) : null;
                if (commander is null)
                {
                    return Done(new DeckConstructionOutcome.ItemNotFound());
                }

                await DeckConstructionStore.DeleteCommandersAsync(attempt.Context, deckId, [commander.Id], token);
                var count = content.Commanders.Count - 1;
                return Commit(null, elapsed => DiagnosticEvents.DeckCommanderChanged(logger, "removed", count, elapsed));
            },
            cancellationToken);

    /// <summary>
    /// One transaction inserts and locks the deck, previews the text as
    /// <see cref="DeckImportMode.ReplaceAll"/> against the empty deck, requires it complete,
    /// takes the catalog locks, and writes the grouped import.
    /// </summary>
    private async Task<DeckConstructionOutcome> CreateWithImportAsync(
        Guid ownerId,
        Guid deckId,
        Func<DeckRow> newDeck,
        string importText,
        CancellationToken cancellationToken)
    {
        const string Operation = "create";
        var mode = DeckImportModeTokens.ToToken(DeckImportMode.ReplaceAll);
        var started = Stopwatch.GetTimestamp();
        var source = Encoding.UTF8.GetBytes(importText);
        DeckImportPreview? lastPreview = null;
        double previewElapsed = 0;

        var run = await runner.RunAsync<CreateAnswer>(
            DeckMutationKind.CreateWithImport,
            async (attempt, token) =>
            {
                var deck = newDeck();
                await DeckConstructionStore.InsertDeckAsync(attempt.Context, deck, token);
                if (await DeckConstructionStore.LockOwnedDeckAsync(attempt.Context, ownerId, deckId, token) is null)
                {
                    throw new InvalidOperationException("The inserted deck could not be locked.");
                }

                await attempt.FaultAsync(DeckConstructionFaultPoint.AfterDeckLock, token);
                var previewStarted = Stopwatch.GetTimestamp();
                var plan = await builder.BuildAsync(
                    DeckImportMode.ReplaceAll,
                    source,
                    deck.Format,
                    DeckContent.Empty,
                    attempt.Transaction,
                    token);
                previewElapsed = DeckImportService.Elapsed(previewStarted);
                lastPreview = plan.Preview;
                if (!plan.Preview.Complete)
                {
                    return DeckAttemptResult<CreateAnswer>.RolledBack(new CreateAnswer.Incomplete(plan.Preview));
                }

                if (!await DeckImportService.LockReferencesAsync(resolver, attempt, plan, DeckContent.Empty, token))
                {
                    return DeckAttemptResult<CreateAnswer>.RolledBack(new CreateAnswer.Stale(DeckImportStaleReasons.CatalogReference));
                }

                await attempt.FaultAsync(DeckConstructionFaultPoint.AfterCatalogLocks, token);
                await DeckImportWriter.WriteAsync(
                    attempt.Context,
                    deckId,
                    DeckImportMode.ReplaceAll,
                    plan,
                    DeckContent.Empty,
                    deck.InsertedAt,
                    token);
                return DeckAttemptResult<CreateAnswer>.Committed(new CreateAnswer.Applied(plan.Preview.MutationSummary));
            },
            cancellationToken);

        if (lastPreview is not null)
        {
            DeckImportService.Previewed(logger, lastPreview, "create", previewElapsed);
        }

        var answer = run.End switch
        {
            DeckMutationEnd.DeadlockedTwice => new CreateAnswer.Stale(DeckImportStaleReasons.Deadlock),
            DeckMutationEnd.CatalogReferenceViolated => new CreateAnswer.Stale(DeckImportStaleReasons.CatalogReference),
            _ => run.Value!
        };
        var elapsed = DeckImportService.Elapsed(started);
        var kind = DeckMutationKindTokens.ToToken(DeckMutationKind.CreateWithImport);
        switch (answer)
        {
            case CreateAnswer.Applied applied:
                {
                    var summary = applied.Summary;
                    DiagnosticEvents.DeckCreated(logger, withImport: true, elapsed);
                    DiagnosticEvents.DeckImportApplied(
                        logger,
                        Operation,
                        mode,
                        summary.EntriesToInsert + summary.CommandersToInsert,
                        summary.EntriesToUpdate,
                        summary.EntriesToDelete + summary.CommandersToDelete,
                        elapsed);
                    if (run.Retried)
                    {
                        DiagnosticEvents.DeckConstructionDeadlockRetried(logger, kind, "committed", elapsed);
                    }

                    var workspace = await workspaces.ReadAsync(ownerId, deckId, cancellationToken);
                    return workspace is null
                        ? new DeckConstructionOutcome.NotFound()
                        : new DeckConstructionOutcome.Created(workspace);
                }

            case CreateAnswer.Incomplete incomplete:
                DiagnosticEvents.DeckImportIncomplete(
                    logger,
                    Operation,
                    mode,
                    DeckImportPreviewBuilder.Counts(incomplete.Preview).Errors,
                    elapsed);
                return new DeckConstructionOutcome.ImportIncomplete(incomplete.Preview);
            case CreateAnswer.Stale stale:
                DiagnosticEvents.DeckImportStale(logger, Operation, mode, stale.Reason, elapsed);
                if (run.Retried)
                {
                    DiagnosticEvents.DeckConstructionDeadlockRetried(logger, kind, "stale", elapsed);
                }

                return new DeckConstructionOutcome.ImportStale();
            default:
                throw new InvalidOperationException("Unknown create-with-import answer.");
        }
    }

    /// <summary>
    /// Runs a manual mutation and turns its run into the outcome: a second deadlock or a
    /// catalog foreign-key violation is a conflict; a committed attempt emits its event and
    /// then, unless it answered directly, reads the workspace.
    /// </summary>
    private async Task<DeckConstructionOutcome> RunAsync(
        Guid ownerId,
        Guid deckId,
        DeckMutationKind kind,
        bool created,
        Func<DeckMutationAttempt, CancellationToken, Task<DeckAttemptResult<ManualAnswer>>> body,
        CancellationToken cancellationToken)
    {
        var started = Stopwatch.GetTimestamp();
        var run = await runner.RunAsync(kind, body, cancellationToken);
        var elapsed = DeckImportService.Elapsed(started);
        var token = DeckMutationKindTokens.ToToken(kind);
        if (run.End != DeckMutationEnd.Completed)
        {
            if (run.Retried)
            {
                DiagnosticEvents.DeckConstructionDeadlockRetried(logger, token, "conflict", elapsed);
            }

            return new DeckConstructionOutcome.Conflict();
        }

        var answer = run.Value!;
        if (run.Committed)
        {
            answer.Event?.Invoke(elapsed);
            if (run.Retried)
            {
                DiagnosticEvents.DeckConstructionDeadlockRetried(logger, token, "committed", elapsed);
            }
        }
        else if (run.Retried && answer.Outcome is DeckConstructionOutcome.Conflict)
        {
            DiagnosticEvents.DeckConstructionDeadlockRetried(logger, token, "conflict", elapsed);
        }

        if (answer.Outcome is { } outcome)
        {
            return outcome;
        }

        var workspace = await workspaces.ReadAsync(ownerId, deckId, cancellationToken);
        if (workspace is null)
        {
            return new DeckConstructionOutcome.NotFound();
        }

        return created ? new DeckConstructionOutcome.Created(workspace) : new DeckConstructionOutcome.Succeeded(workspace);
    }

    /// <summary>
    /// The pre-transaction catalog lookup of a manual entry or commander, or null when the
    /// catalog cannot be read.
    /// </summary>
    private async Task<DeckCatalogCardsResult.Available?> LookUpAsync(
        Guid oracleCardId,
        Guid? printId,
        CancellationToken cancellationToken)
    {
        var result = await catalogCards.GetAsync(
            [oracleCardId],
            printId is { } id ? [id] : [],
            cancellationToken);
        return result as DeckCatalogCardsResult.Available;
    }

    private static void CheckCatalog(
        DeckCatalogCardsResult.Available lookup,
        Guid oracleCardId,
        Guid? printId,
        Dictionary<string, List<string>> errors,
        bool oracleAlreadyInvalid)
    {
        if (!oracleAlreadyInvalid && !lookup.Cards.ContainsKey(oracleCardId))
        {
            DeckConstructionRules.Add(errors, DeckRequestFields.OracleCardId, DeckConstructionMessages.DoesNotExist);
        }

        if (printId is { } id)
        {
            if (!lookup.Prints.TryGetValue(id, out var print))
            {
                DeckConstructionRules.Add(errors, DeckRequestFields.CatalogPrintId, DeckConstructionMessages.DoesNotExist);
            }
            else if (print.OracleCardId != oracleCardId)
            {
                DeckConstructionRules.Add(errors, DeckRequestFields.CatalogPrintId, DeckConstructionMessages.PrintOfAnotherCard);
            }
        }
    }

    /// <summary>The catalog key-share locks for the new reference and every current one; false when a row is gone.</summary>
    private async Task<bool> LockAsync(
        DeckMutationAttempt attempt,
        DeckContent content,
        Guid oracleCardId,
        Guid? printId,
        CancellationToken cancellationToken)
    {
        var locks = await resolver.LockReferencesAsync(
            [.. content.OracleCardIds.Append(oracleCardId).Distinct()],
            [.. (printId is { } id ? content.PrintIds.Append(id) : content.PrintIds).Distinct()],
            attempt.Transaction,
            cancellationToken);
        return locks.AllPresent;
    }

    private static DeckAttemptResult<ManualAnswer> Done(DeckConstructionOutcome outcome) =>
        DeckAttemptResult<ManualAnswer>.RolledBack(new ManualAnswer(outcome, null));

    private static DeckAttemptResult<ManualAnswer> Invalid(Dictionary<string, List<string>> errors) =>
        Done(new DeckConstructionOutcome.Invalid(DeckConstructionRules.Freeze(errors)));

    private static DeckAttemptResult<ManualAnswer> Commit(DeckConstructionOutcome? outcome, Action<double> committed) =>
        DeckAttemptResult<ManualAnswer>.Committed(new ManualAnswer(outcome, committed));

    /// <summary>
    /// An attempt's answer: the outcome to return as is (null reads the workspace after the
    /// commit), and the event to emit once the attempt has committed.
    /// </summary>
    private sealed record ManualAnswer(DeckConstructionOutcome? Outcome, Action<double>? Event);

    private abstract record CreateAnswer
    {
        public sealed record Stale(string Reason) : CreateAnswer;

        public sealed record Incomplete(DeckImportPreview Preview) : CreateAnswer;

        public sealed record Applied(DeckImportMutationSummary Summary) : CreateAnswer;
    }
}
