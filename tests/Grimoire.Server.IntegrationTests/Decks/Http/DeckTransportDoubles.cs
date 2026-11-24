using System.Collections.Concurrent;
using System.Diagnostics;
using System.Globalization;
using System.Numerics;
using System.Security.Cryptography;
using System.Text;
using Grimoire.Server.Features.Catalog.Contracts;
using Grimoire.Server.Features.Decks.Contracts;
using Grimoire.Server.Features.Decks.Internal.Construction;
using Grimoire.Server.Features.Decks.Internal.Import.Parsing;
using Grimoire.Server.Features.Decks.Internal.Import.Preview;
using Grimoire.Server.Features.Decks.Internal.Persistence;
using Grimoire.Server.Features.Decks.Internal.Reporting;
using Grimoire.Server.Infrastructure.Diagnostics;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace Grimoire.Server.IntegrationTests.Decks.Http;

/// <summary>
/// A fixed deck state that counts its calls and, like the real gate, emits the
/// deck-unavailable event for the transport it was given when it refuses.
/// </summary>
internal sealed class FakeDecksAvailabilityGate(DecksState state) : IDecksAvailabilityGate
{
    private int calls;

    public int Calls => Volatile.Read(ref calls);

    public string? LastTransport { get; private set; }

    public ILogger Logger { get; set; } = NullLogger.Instance;

    public Task<DecksAvailability> CheckAsync(string transport, CancellationToken cancellationToken)
    {
        Interlocked.Increment(ref calls);
        LastTransport = transport;
        if (state == DecksState.Available)
        {
            return Task.FromResult(new DecksAvailability(state, "decks_available", "none"));
        }

        DiagnosticEvents.DecksUnavailable(Logger, transport, DecksStateTokens.ToToken(state), "decks_shape", 0.5);
        return Task.FromResult(new DecksAvailability(state, "decks_shape_absent", "decks_shape"));
    }
}

/// <summary>One call a transport made into the deck services.</summary>
internal sealed record DeckServiceCall(string Operation, Guid OwnerId, Guid? DeckId, Guid? ItemId, object? Request);

/// <summary>
/// An in-memory stand-in for the deck services: owner-scoped decks, a tiny catalog, the
/// frozen outcomes in their documented order (owner, then item, then values), the real
/// parser for import previews, the real report calculator, and the frozen construction and
/// import events with tokens and counts only. It records every call so a test can prove the
/// transport answered without calling it. It is not the services' contract test: their own tests
/// prove those behaviors against PostgreSQL.
/// </summary>
internal sealed class InMemoryDeckServices : IDeckWorkspaceReader, IDeckConstructionService, IDeckImportService
{
    public const int NameLimit = 120;
    public const int NotesLimit = 1_000;
    public const string BlankName = "can't be blank";
    public const string NameTooLong = "should be at most 120 character(s)";
    public const string NotesTooLong = "should be at most 1000 character(s)";
    public const string NotAToken = "is invalid";
    public const string QuantityRange = "must be between 1 and 2147483647";
    public const string UnknownCard = "must reference a catalog card";
    public const string OtherOraclePrint = "must be a print of the entry's Oracle card";
    public const string DesignatedCommander = "is designated as a commander in this deck";

    private static readonly DateTimeOffset Epoch = new(2026, 11, 1, 12, 0, 0, TimeSpan.Zero);

    private readonly ConcurrentQueue<DeckServiceCall> _calls = new();
    private readonly object _gate = new();
    private readonly Dictionary<Guid, FakeDeck> _decks = [];
    private readonly Dictionary<Guid, DeckCatalogCard> _cards = [];
    private readonly Dictionary<Guid, DeckCatalogPrint> _prints = [];
    private int _clock;

    public ILogger Logger { get; set; } = NullLogger.Instance;

    public IReadOnlyList<DeckServiceCall> Calls => [.. _calls];

    /// <summary>When true, every owned mutation of an existing deck deadlocks twice: conflict, or stale for an import.</summary>
    public bool Deadlocks { get; set; }

    /// <summary>When true, the owner's copies are unknown, so the report's ownership members are null.</summary>
    public bool OwnershipUnknown { get; set; }

    /// <summary>When set, a preview of an owned deck answers this preview instead of building one.</summary>
    public Func<DeckImportMode, DeckImportPreview>? ScriptedPreview { get; set; }

    public DeckCatalogCard AddCard(Guid id, string name, decimal? price = null, string? setCode = "tst")
    {
        var featured = new DeckCatalogPrint(
            Guid.NewGuid(), id, setCode ?? "tst", "Test Set", "1", "common", null, $"https://cards.example.test/{id:N}.jpg", price);
        var card = new DeckCatalogCard(
            new DeckCatalogCardFacts
            {
                OracleCardId = id.ToString("D"),
                Name = name,
                Layout = "normal",
                ColorIdentity = ["G"],
                Cmc = 2m,
                PayloadName = name,
                PayloadManaCost = "{1}{G}",
                PayloadTypeLine = "Creature — Elf",
                Legalities = System.Collections.Immutable.ImmutableSortedDictionary<string, string>.Empty.Add("commander", "legal")
            },
            featured);
        lock (_gate)
        {
            _cards[id] = card;
            _prints[featured.Id] = featured;
        }

        return card;
    }

    public DeckCatalogPrint AddPrint(Guid id, Guid oracleCardId, decimal? price = null)
    {
        var print = new DeckCatalogPrint(id, oracleCardId, "alt", "Alternate Set", "7a", "rare", null, null, price);
        lock (_gate)
        {
            _prints[id] = print;
        }

        return print;
    }

    /// <summary>A deck owned by <paramref name="ownerId"/>, with no entries.</summary>
    public Guid AddDeck(Guid ownerId, string name, string format = "commander", string? notes = null)
    {
        lock (_gate)
        {
            var now = Tick();
            var deck = new FakeDeck(Guid.NewGuid(), ownerId, name, format, notes, now, now);
            _decks[deck.Id] = deck;
            return deck.Id;
        }
    }

    public Guid AddEntry(Guid deckId, Guid oracleCardId, int quantity, string section = "mainboard", Guid? printId = null)
    {
        lock (_gate)
        {
            var entry = new FakeEntry(Guid.NewGuid(), section, oracleCardId, printId, quantity, Tick());
            _decks[deckId].Entries.Add(entry);
            return entry.Id;
        }
    }

    public Guid AddCommander(Guid deckId, Guid oracleCardId, string role = "commander")
    {
        lock (_gate)
        {
            var deck = _decks[deckId];
            var commander = new FakeCommander(
                Guid.NewGuid(), NextPosition(deck), role, Guid.NewGuid(), oracleCardId, null, Tick());
            deck.Commanders.Add(commander);
            return commander.Id;
        }
    }

    public bool HasDeck(Guid deckId)
    {
        lock (_gate)
        {
            return _decks.ContainsKey(deckId);
        }
    }

    public int EntryCount(Guid deckId)
    {
        lock (_gate)
        {
            return _decks[deckId].Entries.Count;
        }
    }

    public string Fingerprint(Guid deckId)
    {
        lock (_gate)
        {
            return ContentFingerprint(_decks[deckId]);
        }
    }

    public int CallCount(string operation) => _calls.Count(call => call.Operation == operation);

    // IDeckWorkspaceReader

    public Task<IReadOnlyList<DeckSummary>> ListAsync(Guid ownerId, CancellationToken cancellationToken)
    {
        Record("list", ownerId, null, null, null);
        lock (_gate)
        {
            IReadOnlyList<DeckSummary> decks =
            [
                .. _decks.Values
                    .Where(deck => deck.OwnerId == ownerId)
                    .OrderByDescending(static deck => deck.UpdatedAt)
                    .ThenByDescending(static deck => deck.InsertedAt)
                    .ThenBy(static deck => deck.Name.ToLowerInvariant(), StringComparer.Ordinal)
                    .ThenBy(static deck => deck.Id)
                    .Select(static deck => new DeckSummary(deck.Id, deck.Name, deck.Format, deck.InsertedAt, deck.UpdatedAt))
            ];
            return Task.FromResult(decks);
        }
    }

    public Task<DeckWorkspace?> ReadAsync(Guid ownerId, Guid deckId, CancellationToken cancellationToken)
    {
        Record("read", ownerId, deckId, null, null);
        return Task.FromResult(Workspace(ownerId, deckId));
    }

    // IDeckConstructionService

    public Task<DeckConstructionOutcome> CreateAsync(Guid ownerId, DeckCreateRequest request, CancellationToken cancellationToken)
    {
        Record("create", ownerId, null, null, request);
        var stopwatch = Stopwatch.StartNew();
        var errors = Metadata(request.Name, request.Format ?? DeckConstructionTokens.DefaultFormat, request.Notes, requireName: true);
        if (errors.Count > 0)
        {
            return Outcome(new DeckConstructionOutcome.Invalid(errors));
        }

        lock (_gate)
        {
            var now = Tick();
            var deck = new FakeDeck(
                Guid.NewGuid(),
                ownerId,
                request.Name!.Trim(),
                request.Format ?? DeckConstructionTokens.DefaultFormat,
                Blank(request.Notes) ? null : request.Notes!.Trim(),
                now,
                now);
            var withImport = !string.IsNullOrWhiteSpace(request.ImportText);
            if (withImport)
            {
                if (Deadlocks)
                {
                    DiagnosticEvents.DeckImportStale(Logger, "create", DeckImportModeTokens.ReplaceAll, "deadlock", Elapsed(stopwatch));
                    DiagnosticEvents.DeckConstructionDeadlockRetried(Logger, "create_with_import", "stale", Elapsed(stopwatch));
                    return Outcome(new DeckConstructionOutcome.ImportStale());
                }

                var preview = BuildPreview(deck, DeckImportMode.ReplaceAll, Encoding.UTF8.GetBytes(request.ImportText!));
                DiagnosticEvents.DeckImportPreviewed(
                    Logger, DeckImportModeTokens.ReplaceAll, "create", preview.Complete, preview.Rows.Count,
                    Errors(preview), Warnings(preview), Elapsed(stopwatch));
                if (!preview.Complete)
                {
                    DiagnosticEvents.DeckImportIncomplete(Logger, "create", DeckImportModeTokens.ReplaceAll, Errors(preview), Elapsed(stopwatch));
                    return Outcome(new DeckConstructionOutcome.ImportIncomplete(preview));
                }

                Apply(deck, preview);
                DiagnosticEvents.DeckImportApplied(
                    Logger, "create", DeckImportModeTokens.ReplaceAll, deck.Entries.Count + deck.Commanders.Count, 0, 0, Elapsed(stopwatch));
            }

            _decks[deck.Id] = deck;
            DiagnosticEvents.DeckCreated(Logger, withImport, Elapsed(stopwatch));
            return Outcome(new DeckConstructionOutcome.Created(Workspace(ownerId, deck.Id)!));
        }
    }

    public Task<DeckConstructionOutcome> UpdateMetadataAsync(
        Guid ownerId,
        Guid deckId,
        DeckMetadataChange change,
        CancellationToken cancellationToken)
    {
        Record("update", ownerId, deckId, null, change);
        return Mutate(ownerId, deckId, "update", (deck, stopwatch) =>
        {
            var errors = Metadata(change.Name, change.Format, change.Notes, requireName: change.Name is not null);
            if (errors.Count > 0)
            {
                return new DeckConstructionOutcome.Invalid(errors);
            }

            var name = change.Name?.Trim() ?? deck.Name;
            var format = change.Format ?? deck.Format;
            var notes = change.Notes is null ? deck.Notes : Blank(change.Notes) ? null : change.Notes.Trim();
            if (name != deck.Name || format != deck.Format || notes != deck.Notes)
            {
                deck.Name = name;
                deck.Format = format;
                deck.Notes = notes;
                deck.UpdatedAt = Tick();
                DiagnosticEvents.DeckUpdated(Logger, Elapsed(stopwatch));
            }

            return null;
        });
    }

    public Task<DeckConstructionOutcome> DeleteAsync(Guid ownerId, Guid deckId, CancellationToken cancellationToken)
    {
        Record("delete", ownerId, deckId, null, null);
        return Mutate(ownerId, deckId, "delete", (deck, stopwatch) =>
        {
            _decks.Remove(deck.Id);
            DiagnosticEvents.DeckDeleted(Logger, Elapsed(stopwatch));
            return new DeckConstructionOutcome.Deleted();
        });
    }

    public Task<DeckConstructionOutcome> PutEntryAsync(
        Guid ownerId,
        Guid deckId,
        DeckEntryPut entry,
        CancellationToken cancellationToken)
    {
        Record("put-entry", ownerId, deckId, null, entry);
        return Mutate(ownerId, deckId, "entry", (deck, stopwatch) =>
        {
            var errors = new Dictionary<string, IReadOnlyList<string>>(StringComparer.Ordinal);
            if (entry.Section is null || !DeckConstructionTokens.EntrySections.Contains(entry.Section, StringComparer.Ordinal))
            {
                errors[DeckRequestFields.Section] = [NotAToken];
            }

            if (entry.Quantity is < 1 or > int.MaxValue)
            {
                errors[DeckRequestFields.Quantity] = [QuantityRange];
            }

            if (!_cards.ContainsKey(entry.OracleCardId))
            {
                errors[DeckRequestFields.OracleCardId] = [UnknownCard];
            }
            else if (deck.Commanders.Any(commander => commander.OracleCardId == entry.OracleCardId))
            {
                errors[DeckRequestFields.OracleCardId] = [DesignatedCommander];
            }

            if (entry.CatalogPrintId is { } printId &&
                (!_prints.TryGetValue(printId, out var print) || print.OracleCardId != entry.OracleCardId))
            {
                errors[DeckRequestFields.CatalogPrintId] = [OtherOraclePrint];
            }

            if (errors.Count > 0)
            {
                return new DeckConstructionOutcome.Invalid(errors);
            }

            var existing = deck.Entries.FirstOrDefault(row =>
                row.Section == entry.Section && row.OracleCardId == entry.OracleCardId && row.CatalogPrintId == entry.CatalogPrintId);
            if (existing is null)
            {
                deck.Entries.Add(new FakeEntry(Guid.NewGuid(), entry.Section!, entry.OracleCardId, entry.CatalogPrintId, (int)entry.Quantity, Tick()));
            }
            else
            {
                existing.Quantity = (int)entry.Quantity;
            }

            DiagnosticEvents.DeckEntryChanged(Logger, existing is null ? "added" : "updated", entry.Section!, Elapsed(stopwatch));
            return null;
        });
    }

    public Task<DeckConstructionOutcome> SetEntryQuantityAsync(
        Guid ownerId,
        Guid deckId,
        Guid? entryId,
        long quantity,
        CancellationToken cancellationToken)
    {
        Record("set-entry-quantity", ownerId, deckId, entryId, quantity);
        return Mutate(ownerId, deckId, "entry", (deck, stopwatch) =>
        {
            if (deck.Entries.FirstOrDefault(row => row.Id == entryId) is not { } entry)
            {
                return new DeckConstructionOutcome.ItemNotFound();
            }

            if (quantity is < 0 or > int.MaxValue)
            {
                return new DeckConstructionOutcome.Invalid(new Dictionary<string, IReadOnlyList<string>>(StringComparer.Ordinal)
                {
                    [DeckRequestFields.Quantity] = [QuantityRange]
                });
            }

            if (quantity == 0)
            {
                deck.Entries.Remove(entry);
            }
            else
            {
                entry.Quantity = (int)quantity;
            }

            DiagnosticEvents.DeckEntryChanged(Logger, quantity == 0 ? "removed" : "updated", entry.Section, Elapsed(stopwatch));
            return null;
        });
    }

    public Task<DeckConstructionOutcome> RemoveEntryAsync(
        Guid ownerId,
        Guid deckId,
        Guid? entryId,
        CancellationToken cancellationToken)
    {
        Record("remove-entry", ownerId, deckId, entryId, null);
        return Mutate(ownerId, deckId, "entry", (deck, stopwatch) =>
        {
            if (deck.Entries.FirstOrDefault(row => row.Id == entryId) is not { } entry)
            {
                return new DeckConstructionOutcome.ItemNotFound();
            }

            deck.Entries.Remove(entry);
            DiagnosticEvents.DeckEntryChanged(Logger, "removed", entry.Section, Elapsed(stopwatch));
            return null;
        });
    }

    public Task<DeckConstructionOutcome> DesignateCommanderAsync(
        Guid ownerId,
        Guid deckId,
        DeckCommanderDesignation designation,
        CancellationToken cancellationToken)
    {
        Record("designate-commander", ownerId, deckId, null, designation);
        return Mutate(ownerId, deckId, "commander", (deck, stopwatch) =>
        {
            var errors = new Dictionary<string, IReadOnlyList<string>>(StringComparer.Ordinal);
            var role = designation.Role ?? DeckConstructionTokens.DefaultCommanderRole;
            if (!DeckConstructionTokens.CommanderRoles.Contains(role, StringComparer.Ordinal))
            {
                errors[DeckRequestFields.Role] = [NotAToken];
            }

            if (!_cards.ContainsKey(designation.OracleCardId) ||
                deck.Commanders.Any(commander => commander.OracleCardId == designation.OracleCardId))
            {
                errors[DeckRequestFields.OracleCardId] = [UnknownCard];
            }

            if (designation.CatalogPrintId is { } printId &&
                (!_prints.TryGetValue(printId, out var print) || print.OracleCardId != designation.OracleCardId))
            {
                errors[DeckRequestFields.CatalogPrintId] = [OtherOraclePrint];
            }

            if (errors.Count > 0)
            {
                return new DeckConstructionOutcome.Invalid(errors);
            }

            deck.Entries.RemoveAll(entry => entry.OracleCardId == designation.OracleCardId);
            deck.Commanders.Add(new FakeCommander(
                Guid.NewGuid(), NextPosition(deck), role, Guid.NewGuid(), designation.OracleCardId, designation.CatalogPrintId, Tick()));
            DiagnosticEvents.DeckCommanderChanged(Logger, "designated", deck.Commanders.Count, Elapsed(stopwatch));
            return null;
        });
    }

    public Task<DeckConstructionOutcome> RemoveCommanderAsync(
        Guid ownerId,
        Guid deckId,
        Guid? commanderId,
        CancellationToken cancellationToken)
    {
        Record("remove-commander", ownerId, deckId, commanderId, null);
        return Mutate(ownerId, deckId, "commander", (deck, stopwatch) =>
        {
            if (deck.Commanders.FirstOrDefault(row => row.Id == commanderId) is not { } commander)
            {
                return new DeckConstructionOutcome.ItemNotFound();
            }

            deck.Commanders.Remove(commander);
            DiagnosticEvents.DeckCommanderChanged(Logger, "removed", deck.Commanders.Count, Elapsed(stopwatch));
            return null;
        });
    }

    // IDeckImportService

    public Task<DeckImportPreviewOutcome> PreviewAsync(
        Guid ownerId,
        Guid deckId,
        DeckImportMode mode,
        ReadOnlyMemory<byte> source,
        DeckImportSource sourceKind,
        CancellationToken cancellationToken)
    {
        Record("preview", ownerId, deckId, null, new PreviewCall(mode, source.ToArray(), sourceKind));
        var stopwatch = Stopwatch.StartNew();
        lock (_gate)
        {
            if (!_decks.TryGetValue(deckId, out var deck) || deck.OwnerId != ownerId)
            {
                return Task.FromResult<DeckImportPreviewOutcome>(new DeckImportPreviewOutcome.NotFound());
            }

            var preview = ScriptedPreview?.Invoke(mode) ?? BuildPreview(deck, mode, source.Span);
            DiagnosticEvents.DeckImportPreviewed(
                Logger,
                DeckImportModeTokens.ToToken(mode),
                sourceKind == DeckImportSource.File ? "file" : "text",
                preview.Complete,
                preview.Rows.Count,
                Errors(preview),
                Warnings(preview),
                Elapsed(stopwatch));
            return Task.FromResult<DeckImportPreviewOutcome>(new DeckImportPreviewOutcome.Previewed(preview));
        }
    }

    public Task<DeckImportApplyOutcome> ApplyAsync(
        Guid ownerId,
        Guid deckId,
        DeckImportApplyRequest request,
        CancellationToken cancellationToken)
    {
        Record("apply", ownerId, deckId, null, request);
        var stopwatch = Stopwatch.StartNew();
        var mode = DeckImportModeTokens.ToToken(request.Mode);
        lock (_gate)
        {
            if (!_decks.TryGetValue(deckId, out var deck) || deck.OwnerId != ownerId)
            {
                return Task.FromResult<DeckImportApplyOutcome>(new DeckImportApplyOutcome.NotFound());
            }

            if (Deadlocks)
            {
                DiagnosticEvents.DeckImportStale(Logger, "apply", mode, "deadlock", Elapsed(stopwatch));
                DiagnosticEvents.DeckConstructionDeadlockRetried(Logger, "import_apply", "stale", Elapsed(stopwatch));
                return Task.FromResult<DeckImportApplyOutcome>(new DeckImportApplyOutcome.Stale());
            }

            if (ContentFingerprint(deck) != request.DeckFingerprint)
            {
                DiagnosticEvents.DeckImportStale(Logger, "apply", mode, "deck_fingerprint", Elapsed(stopwatch));
                return Task.FromResult<DeckImportApplyOutcome>(new DeckImportApplyOutcome.Stale());
            }

            var preview = BuildPreview(deck, request.Mode, Encoding.UTF8.GetBytes(request.Text));
            if (preview.PreviewFingerprint != request.PreviewFingerprint)
            {
                DiagnosticEvents.DeckImportStale(Logger, "apply", mode, "preview_fingerprint", Elapsed(stopwatch));
                return Task.FromResult<DeckImportApplyOutcome>(new DeckImportApplyOutcome.Stale());
            }

            if (!preview.Complete)
            {
                DiagnosticEvents.DeckImportIncomplete(Logger, "apply", mode, Errors(preview), Elapsed(stopwatch));
                return Task.FromResult<DeckImportApplyOutcome>(new DeckImportApplyOutcome.Incomplete(preview));
            }

            Apply(deck, preview);
            var summary = preview.MutationSummary;
            DiagnosticEvents.DeckImportApplied(
                Logger,
                "apply",
                mode,
                summary.EntriesToInsert + summary.CommandersToInsert,
                summary.EntriesToUpdate,
                summary.EntriesToDelete + summary.CommandersToDelete,
                Elapsed(stopwatch));
            return Task.FromResult<DeckImportApplyOutcome>(
                new DeckImportApplyOutcome.Applied(Workspace(ownerId, deckId)!, summary));
        }
    }

    /// <summary>What a preview call carried.</summary>
    internal sealed record PreviewCall(DeckImportMode Mode, byte[] Source, DeckImportSource SourceKind);

    private static Task<DeckConstructionOutcome> Outcome(DeckConstructionOutcome outcome) => Task.FromResult(outcome);

    private static bool Blank(string? value) => string.IsNullOrWhiteSpace(value);

    private static int Graphemes(string value) => new StringInfo(value).LengthInTextElements;

    private static double Elapsed(Stopwatch stopwatch) => stopwatch.Elapsed.TotalMilliseconds;

    private static int Errors(DeckImportPreview preview) =>
        preview.Issues.Count(static issue => issue.Severity == DeckImportIssueSeverity.Error);

    private static int Warnings(DeckImportPreview preview) =>
        preview.Issues.Count(static issue => issue.Severity == DeckImportIssueSeverity.Warning);

    private static int NextPosition(FakeDeck deck) =>
        deck.Commanders.Count == 0 ? 0 : deck.Commanders.Max(static commander => commander.Position) + 1;

    private static Dictionary<string, IReadOnlyList<string>> Metadata(string? name, string? format, string? notes, bool requireName)
    {
        var errors = new Dictionary<string, IReadOnlyList<string>>(StringComparer.Ordinal);
        if (requireName && Blank(name))
        {
            errors[DeckRequestFields.Name] = [BlankName];
        }
        else if (name is not null && Graphemes(name.Trim()) > NameLimit)
        {
            errors[DeckRequestFields.Name] = [NameTooLong];
        }

        if (format is not null && !DeckConstructionTokens.Formats.Contains(format, StringComparer.Ordinal))
        {
            errors[DeckRequestFields.Format] = [NotAToken];
        }

        if (notes is not null && Graphemes(notes.Trim()) > NotesLimit)
        {
            errors[DeckRequestFields.Notes] = [NotesTooLong];
        }

        return errors;
    }

    private static string ContentFingerprint(FakeDeck deck)
    {
        var text = new StringBuilder();
        foreach (var entry in deck.Entries.OrderBy(static entry => entry.Section, StringComparer.Ordinal).ThenBy(static entry => entry.OracleCardId))
        {
            text.Append(CultureInfo.InvariantCulture, $"e|{entry.Section}|{entry.OracleCardId}|{entry.CatalogPrintId}|{entry.Quantity}\n");
        }

        foreach (var commander in deck.Commanders.OrderBy(static commander => commander.Position))
        {
            text.Append(CultureInfo.InvariantCulture, $"c|{commander.Position}|{commander.Role}|{commander.OracleCardId}|{commander.DesignationId}\n");
        }

        return Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(text.ToString())));
    }

    private DateTimeOffset Tick() => Epoch.AddSeconds(Interlocked.Increment(ref _clock));

    private void Record(string operation, Guid ownerId, Guid? deckId, Guid? itemId, object? request) =>
        _calls.Enqueue(new DeckServiceCall(operation, ownerId, deckId, itemId, request));

    /// <summary>
    /// The owned-deck mutation shape: owner check, then the scripted deadlock, then the body;
    /// a null body result answers the refreshed workspace.
    /// </summary>
    private Task<DeckConstructionOutcome> Mutate(
        Guid ownerId,
        Guid deckId,
        string kind,
        Func<FakeDeck, Stopwatch, DeckConstructionOutcome?> mutation)
    {
        var stopwatch = Stopwatch.StartNew();
        lock (_gate)
        {
            if (!_decks.TryGetValue(deckId, out var deck) || deck.OwnerId != ownerId)
            {
                return Outcome(new DeckConstructionOutcome.NotFound());
            }

            if (Deadlocks)
            {
                DiagnosticEvents.DeckConstructionDeadlockRetried(Logger, kind, "conflict", Elapsed(stopwatch));
                return Outcome(new DeckConstructionOutcome.Conflict());
            }

            return Outcome(mutation(deck, stopwatch) ?? new DeckConstructionOutcome.Succeeded(Workspace(ownerId, deckId)!));
        }
    }

    private DeckImportPreview BuildPreview(FakeDeck deck, DeckImportMode mode, ReadOnlySpan<byte> source)
    {
        var parsed = DeckImportTextParser.Parse(source);
        var issues = new List<DeckImportIssue>(parsed.Issues);
        var rows = new List<DeckImportPreviewRow>();
        if (parsed.IsValid)
        {
            foreach (var row in parsed.Rows)
            {
                var card = _cards.Values.FirstOrDefault(card =>
                    string.Equals(card.Facts.Name, row.Name, StringComparison.OrdinalIgnoreCase));
                rows.Add(new DeckImportPreviewRow(
                    row.LineNumber,
                    row.RawLine,
                    row.Section,
                    row.Quantity,
                    row.Name,
                    row.SetCode,
                    row.CollectorNumber,
                    row.Role,
                    card is null ? DeckCatalogResolutionStatus.Unresolved : DeckCatalogResolutionStatus.Resolved,
                    card is null ? null : new DeckCatalogOracleCard(Guid.Parse(card.Facts.OracleCardId), card.Facts.Name),
                    null,
                    [],
                    row.Warnings));
                if (card is null)
                {
                    issues.Add(new DeckImportIssue(
                        DeckImportIssueSeverity.Error,
                        "unresolved_card",
                        "No card matched this line.",
                        row.LineNumber,
                        row.RawLine,
                        new Dictionary<string, string>()));
                }
                else if (row.Quantity > int.MaxValue && row.Section != DeckSection.Commander)
                {
                    issues.Add(new DeckImportIssue(
                        DeckImportIssueSeverity.Error,
                        "quantity_too_large",
                        "Quantity is too large.",
                        row.LineNumber,
                        row.RawLine,
                        new Dictionary<string, string>()));
                }
            }
        }

        if (parsed.Rows.Count == 0 && parsed.IsValid)
        {
            issues.Insert(0, new DeckImportIssue(
                DeckImportIssueSeverity.Error, "empty_import", "Add at least one card line.", null, null, new Dictionary<string, string>()));
        }

        var complete = rows.Count > 0 && issues.All(static issue => issue.Severity != DeckImportIssueSeverity.Error);
        var resolved = rows.Where(static row => row.Status == DeckCatalogResolutionStatus.Resolved).ToArray();
        var summary = new DeckImportMutationSummary(
            resolved.Count(static row => row.Section != DeckSection.Commander),
            0,
            mode == DeckImportMode.ReplaceAll ? deck.Entries.Count : 0,
            resolved.Count(static row => row.Section == DeckSection.Commander),
            mode == DeckImportMode.ReplaceAll ? deck.Commanders.Count : 0,
            [.. resolved.Select(static row => row.Section).Distinct().OrderBy(static section => section.ToString().ToLowerInvariant(), StringComparer.Ordinal)]);
        var deckFingerprint = ContentFingerprint(deck);
        var canonical = string.Join(
            '\n',
            new[] { DeckImportModeTokens.ToToken(mode), parsed.SourceHash, deckFingerprint, complete.ToString() }
                .Concat(rows.Select(static row => $"{row.LineNumber}|{row.Section}|{row.Quantity}|{row.Name}|{row.Status}|{row.OracleCard?.Id}"))
                .Concat(issues.Select(static issue => $"{issue.Severity}|{issue.Code}|{issue.LineNumber}|{issue.Message}")));
        return new DeckImportPreview(
            mode,
            parsed.SourceText,
            parsed.SourceHash,
            deckFingerprint,
            Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(canonical))),
            parsed.IsValid ? rows : [],
            issues,
            summary,
            complete);
    }

    private void Apply(FakeDeck deck, DeckImportPreview preview)
    {
        if (preview.Mode == DeckImportMode.ReplaceAll)
        {
            deck.Entries.Clear();
            deck.Commanders.Clear();
        }

        foreach (var row in preview.Rows.Where(static row => row.OracleCard is not null))
        {
            if (row.Section == DeckSection.Commander)
            {
                deck.Commanders.Add(new FakeCommander(
                    Guid.NewGuid(), NextPosition(deck), "commander", Guid.NewGuid(), row.OracleCard!.Id, null, Tick()));
            }
            else
            {
                deck.Entries.Add(new FakeEntry(
                    Guid.NewGuid(), DeckConstructionTokens.ToToken(row.Section), row.OracleCard!.Id, null, (int)row.Quantity, Tick()));
            }
        }
    }

    private DeckWorkspace? Workspace(Guid ownerId, Guid deckId)
    {
        lock (_gate)
        {
            if (!_decks.TryGetValue(deckId, out var deck) || deck.OwnerId != ownerId)
            {
                return null;
            }

            var entries = deck.Entries
                .OrderBy(static entry => DeckConstructionTokens.EntrySections.ToList().IndexOf(entry.Section))
                .ThenBy(static entry => entry.InsertedAt)
                .ThenBy(static entry => entry.Id)
                .ToArray();
            var reportEntries = entries
                .Where(entry => _cards.ContainsKey(entry.OracleCardId))
                .Select(static entry => new DeckReportEntry(
                    entry.Id, Section(entry.Section), entry.OracleCardId, entry.CatalogPrintId, entry.Quantity, entry.InsertedAt))
                .ToArray();
            var report = DeckReportCalculator.Build(new DeckReportInput(
                deck.Format,
                reportEntries,
                _cards.Values.ToDictionary(
                    static card => Guid.Parse(card.Facts.OracleCardId),
                    static card => new DeckCardFacts(
                        Guid.Parse(card.Facts.OracleCardId), card.Facts.Name, card.Facts.ColorIdentity, card.Facts.Cmc, card.Facts.Legalities)),
                _cards.Values.ToDictionary(
                    static card => Guid.Parse(card.Facts.OracleCardId),
                    static card => new DeckPrintAnchor(card.FeaturedPrint!.Id, card.FeaturedPrint.PriceUsd)),
                _prints.Values.ToDictionary(static print => print.Id, static print => new DeckPrintAnchor(print.Id, print.PriceUsd)),
                OwnershipUnknown ? null : _cards.Keys.ToDictionary(static id => id, static _ => 1)));
            return new DeckWorkspace(
                new DeckWorkspaceDeck(deck.Id, deck.Name, deck.Format, deck.Notes, deck.InsertedAt, deck.UpdatedAt),
                ContentFingerprint(deck),
                CatalogState.Available,
                [.. entries.Select(entry => new DeckWorkspaceEntry(
                    entry.Id, Section(entry.Section), entry.OracleCardId, entry.CatalogPrintId, entry.Quantity, Card(entry.OracleCardId, entry.CatalogPrintId)))],
                [.. deck.Commanders.OrderBy(static commander => commander.Position).Select(commander => new DeckWorkspaceCommander(
                    commander.Id,
                    commander.Position,
                    commander.Role,
                    commander.DesignationId,
                    commander.OracleCardId,
                    commander.CatalogPrintId,
                    Card(commander.OracleCardId, commander.CatalogPrintId)))],
                report);
        }
    }

    private DeckWorkspaceCard? Card(Guid oracleCardId, Guid? printId)
    {
        if (!_cards.TryGetValue(oracleCardId, out var card))
        {
            return null;
        }

        var display = printId is { } id && _prints.TryGetValue(id, out var exact) ? exact : card.FeaturedPrint;
        return new DeckWorkspaceCard(
            card.Facts.Name,
            card.Facts.Layout,
            card.Facts.PayloadManaCost,
            card.Facts.PayloadTypeLine,
            card.Facts.Cmc,
            card.Facts.ColorIdentity is { } colors ? [.. colors] : null,
            [],
            display);
    }

    private static DeckSection Section(string token) => token switch
    {
        "mainboard" => DeckSection.Mainboard,
        "sideboard" => DeckSection.Sideboard,
        "maybeboard" => DeckSection.Maybeboard,
        _ => throw new ArgumentOutOfRangeException(nameof(token), token, null)
    };

    private sealed class FakeDeck(
        Guid id,
        Guid ownerId,
        string name,
        string format,
        string? notes,
        DateTimeOffset insertedAt,
        DateTimeOffset updatedAt)
    {
        public Guid Id { get; } = id;

        public Guid OwnerId { get; } = ownerId;

        public string Name { get; set; } = name;

        public string Format { get; set; } = format;

        public string? Notes { get; set; } = notes;

        public DateTimeOffset InsertedAt { get; } = insertedAt;

        public DateTimeOffset UpdatedAt { get; set; } = updatedAt;

        public List<FakeEntry> Entries { get; } = [];

        public List<FakeCommander> Commanders { get; } = [];
    }

    private sealed class FakeEntry(Guid id, string section, Guid oracleCardId, Guid? catalogPrintId, int quantity, DateTimeOffset insertedAt)
    {
        public Guid Id { get; } = id;

        public string Section { get; } = section;

        public Guid OracleCardId { get; } = oracleCardId;

        public Guid? CatalogPrintId { get; } = catalogPrintId;

        public int Quantity { get; set; } = quantity;

        public DateTimeOffset InsertedAt { get; } = insertedAt;
    }

    private sealed record FakeCommander(
        Guid Id,
        int Position,
        string Role,
        Guid DesignationId,
        Guid OracleCardId,
        Guid? CatalogPrintId,
        DateTimeOffset InsertedAt);
}

/// <summary>Builders of hand-made previews for the wire-format tests.</summary>
internal static class DeckPreviewSamples
{
    public static readonly Guid FirstDuplicate = Guid.Parse("0a000000-0000-4000-8000-000000000001");
    public static readonly Guid SecondDuplicate = Guid.Parse("f0000000-0000-4000-8000-000000000002");

    /// <summary>A quantity beyond every fixed-width integer type.</summary>
    public static readonly BigInteger HugeQuantity = BigInteger.Parse("123456789012345678901234567890", CultureInfo.InvariantCulture);

    /// <summary>
    /// An incomplete preview with a 30-digit quantity, a <c>commander_entry_duplicate</c> issue
    /// with its snake_case <c>oracle_card_ids</c> detail, an ambiguous row with candidates, and
    /// a commander row.
    /// </summary>
    public static DeckImportPreview Incomplete(DeckImportMode mode) => new(
        mode,
        "123456789012345678901234567890 Forest\nCommander\n1 Ezuri",
        new string('a', 64),
        new string('b', 64),
        new string('c', 64),
        [
            new DeckImportPreviewRow(
                1, "123456789012345678901234567890 Forest", DeckSection.Mainboard, HugeQuantity, "Forest", null, null, null,
                DeckCatalogResolutionStatus.Ambiguous, null, null,
                [new DeckCatalogOracleCard(FirstDuplicate, "Forest"), new DeckCatalogOracleCard(SecondDuplicate, "Forest")],
                ["set_without_collector"]),
            new DeckImportPreviewRow(
                3, "1 Ezuri", DeckSection.Commander, BigInteger.One, "Ezuri", "CMR", "12", "commander",
                DeckCatalogResolutionStatus.Resolved, new DeckCatalogOracleCard(FirstDuplicate, "Ezuri"), SecondDuplicate, [], [])
        ],
        [
            new DeckImportIssue(
                DeckImportIssueSeverity.Error,
                "commander_entry_duplicate",
                "A card cannot be both a commander and an entry.",
                null,
                null,
                new Dictionary<string, string>
                {
                    ["oracle_card_ids"] = $"{FirstDuplicate:D},{SecondDuplicate:D}"
                }),
            new DeckImportIssue(
                DeckImportIssueSeverity.Warning,
                "set_without_collector",
                "Add a collector number to pick a print.",
                1,
                "123456789012345678901234567890 Forest",
                new Dictionary<string, string>())
        ],
        new DeckImportMutationSummary(1, 0, 0, 1, 0, [DeckSection.Commander, DeckSection.Mainboard]),
        Complete: false);
}
