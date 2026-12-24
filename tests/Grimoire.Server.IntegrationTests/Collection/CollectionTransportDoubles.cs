using System.Collections.Concurrent;
using System.Globalization;
using System.Text.Json;
using Grimoire.Server.Features.Collection.Contracts;
using Grimoire.Server.Features.Collection.Internal.Backup;
using Grimoire.Server.Features.Collection.Internal.Mutation;
using Grimoire.Server.Features.Collection.Internal.Portability;
using Grimoire.Server.Features.Collection.Internal.Reading;
using Grimoire.Server.Features.Collection.Internal.Rules;

namespace Grimoire.Server.IntegrationTests.Collection;

/// <summary>Representative collection wire values: every member, its null form, and a decimal with its scale.</summary>
internal static class CollectionSamples
{
    public static readonly Guid CardId = Guid.Parse("60000000-0000-4000-8000-0000000000a1");
    public static readonly Guid ManualCardId = Guid.Parse("60000000-0000-4000-8000-0000000000a2");
    public static readonly Guid PrintId = Guid.Parse("30000000-0000-4000-8000-000000000001");
    public static readonly Guid OracleCardId = Guid.Parse("20000000-0000-4000-8000-000000000001");

    /// <summary>The sixteen summary members, in their published order.</summary>
    public static readonly string[] SummaryMembers =
    [
        "id", "catalog_print_id", "game", "name", "set_code", "collector_number", "copy_count", "quantity",
        "finish", "condition", "notes", "unit_price_usd", "unit_price_usd_display", "estimated_value_usd",
        "estimated_value_usd_display", "valuation_status"
    ];

    /// <summary>A catalog-backed, priced group whose estimate keeps the multiplication's scale.</summary>
    public static CollectionCardSummary Priced(Guid? id = null) => new(
        id ?? CardId,
        PrintId,
        CollectionGame.Mtg,
        "Sample Card",
        "ABC",
        "12a",
        3,
        3,
        CollectionFinish.Foil,
        CollectionCondition.LightPlayed,
        "binder",
        1.50m,
        "$1.50",
        4.9500m,
        "$4.95",
        CollectionValuationStatus.Priced);

    /// <summary>A manual group: every optional member is null, and so is the valuation.</summary>
    public static CollectionCardSummary Manual(Guid? id = null) => new(
        id ?? ManualCardId,
        null,
        CollectionGame.Other,
        "Manual Card",
        null,
        null,
        1,
        1,
        CollectionFinish.Unknown,
        CollectionCondition.NearMint,
        null,
        null,
        null,
        null,
        null,
        CollectionValuationStatus.MissingPrice);

    public static CollectionPrintRepresentation Print() => new(
        OracleCardId,
        "Sample Set",
        [CollectionFinish.Nonfoil, CollectionFinish.Foil, CollectionFinish.Etched],
        CollectionFinish.Nonfoil);

    /// <summary>
    /// <c>quantity</c> new identifiers in ordinal text order, as a create reports them: the
    /// card's numeric or base-10 string <c>quantity</c>, else one.
    /// </summary>
    public static IReadOnlyList<Guid> NewCopyIds(JsonElement card)
    {
        var quantity = card.ValueKind == JsonValueKind.Object && card.TryGetProperty("quantity", out var value)
            ? value.ValueKind switch
            {
                JsonValueKind.Number when value.TryGetInt32(out var number) => number,
                JsonValueKind.String when int.TryParse(value.GetString(), NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out var number) => number,
                _ => 1
            }
            : 1;
        return [.. Enumerable.Range(0, Math.Max(quantity, 1)).Select(static _ => Guid.NewGuid()).OrderBy(static id => id.ToString("D"), StringComparer.Ordinal)];
    }

    public static CollectionListResult List(CollectionSort sort) => new(
        [Priced(), Manual()],
        new CollectionListMeta(
            sort,
            new CollectionStatsRepresentation(4.9500m, "$4.95", 4, 2, 2, 1, 0, 1),
            new CollectionPricingRepresentation(
                CollectionPricingStatus.Stale,
                new DateTimeOffset(2026, 11, 20, 8, 30, 0, TimeSpan.Zero),
                "Nov 20, 2026, 8:30 AM")));
}

/// <summary>
/// A read service that answers what a test scripts and records what the endpoints pass it:
/// the owner, the order, and the display locale.
/// </summary>
internal sealed class ScriptedCollectionReadService : ICollectionReadService
{
    private int calls;

    public Func<CollectionSort, CollectionListResult> List { get; init; } = CollectionSamples.List;

    public CollectionItemResult? Item { get; init; } = new(CollectionSamples.Priced(), CollectionSamples.Print());

    public Exception? Failure { get; init; }

    public int Calls => Volatile.Read(ref calls);

    public ConcurrentQueue<(Guid Owner, CollectionSort? Sort, Guid? CardId, string Locale)> Received { get; } = new();

    public Task<CollectionListResult> ListAsync(
        Guid ownerId,
        CollectionSort sort,
        string displayLocale,
        CancellationToken cancellationToken)
    {
        Interlocked.Increment(ref calls);
        Received.Enqueue((ownerId, sort, null, displayLocale));
        return Failure is null ? Task.FromResult(List(sort)) : Task.FromException<CollectionListResult>(Failure);
    }

    public Task<CollectionItemResult?> GetAsync(
        Guid ownerId,
        Guid cardId,
        string displayLocale,
        CancellationToken cancellationToken)
    {
        Interlocked.Increment(ref calls);
        Received.Enqueue((ownerId, null, cardId, displayLocale));
        return Failure is null ? Task.FromResult(Item) : Task.FromException<CollectionItemResult?>(Failure);
    }
}

/// <summary>
/// Search reads that answer what a test scripts, by default no groups under the sample
/// <c>meta</c>, and record what the endpoints pass them: the owner, the order, the query,
/// and the display locale.
/// </summary>
internal sealed class ScriptedCollectionSearchReads : ICollectionSearchReads
{
    private int calls;

    public Func<CollectionSort, string, CollectionListResult> Search { get; init; } =
        static (sort, _) => CollectionSamples.List(sort) with { Cards = [] };

    public int Calls => Volatile.Read(ref calls);

    public ConcurrentQueue<(Guid Owner, CollectionSort Sort, string Query, string Locale)> Received { get; } = new();

    public Task<CollectionListResult> SearchAsync(
        Guid owner,
        CollectionSort sort,
        string query,
        string displayLocale,
        CancellationToken cancellationToken)
    {
        Interlocked.Increment(ref calls);
        Received.Enqueue((owner, sort, query, displayLocale));
        return Task.FromResult(Search(sort, query));
    }
}

/// <summary>
/// Owned count reads that answer what a test scripts, by default zero copies and no prints
/// for each distinct requested identifier, and record the owner and the identifiers the
/// endpoint passes them.
/// </summary>
internal sealed class ScriptedCollectionOwnedCountReads : ICollectionOwnedCountReads
{
    private int calls;

    public Func<IReadOnlyList<Guid>, CollectionOwnedCountsResult> Answer { get; init; } =
        static ids => new CollectionOwnedCountsResult.Counted(
            [.. ids.Distinct().Select(static id => new CollectionOwnedCountEntry(id, 0, []))]);

    public int Calls => Volatile.Read(ref calls);

    public ConcurrentQueue<(Guid Owner, Guid[] OracleCardIds)> Received { get; } = new();

    public Task<CollectionOwnedCountsResult> GetOwnedCountsAsync(
        Guid owner,
        IReadOnlyList<Guid> oracleCardIds,
        CancellationToken cancellationToken)
    {
        Interlocked.Increment(ref calls);
        Received.Enqueue((owner, [.. oracleCardIds]));
        return Task.FromResult(Answer(oracleCardIds));
    }
}

/// <summary>
/// An add undo that answers what a test scripts, by default nothing removed or changed and
/// every distinct identifier missing, and records the owner and the identifiers the endpoint
/// passes it.
/// </summary>
internal sealed class RecordingCollectionAddUndo : ICollectionAddUndo
{
    private int calls;

    public Func<IReadOnlyCollection<Guid>, CollectionUndoOutcome> Answer { get; init; } =
        static ids => new CollectionUndoOutcome.Undone(0, 0, ids.Distinct().Count());

    public int Calls => Volatile.Read(ref calls);

    public ConcurrentQueue<(Guid Owner, Guid[] CopyIds)> Received { get; } = new();

    public Task<CollectionUndoOutcome> UndoAddAsync(Guid owner, IReadOnlyCollection<Guid> copyIds, CancellationToken cancellationToken)
    {
        Interlocked.Increment(ref calls);
        Received.Enqueue((owner, [.. copyIds]));
        return Task.FromResult(Answer(copyIds));
    }
}

/// <summary>
/// A mutation service that answers the scripted outcome for each kind and records what the
/// endpoints pass it. The card is recorded as raw JSON only to assert what reached it.
/// </summary>
internal sealed class ScriptedCollectionMutationService : ICollectionMutationService
{
    private int calls;

    public Func<string, CollectionMutationOutcome> Outcome { get; init; } =
        static kind => kind == "delete"
            ? new CollectionMutationOutcome.Deleted()
            : new CollectionMutationOutcome.Succeeded(CollectionSamples.Priced());

    public Exception? Failure { get; init; }

    public int Calls => Volatile.Read(ref calls);

    public ConcurrentQueue<(string Kind, Guid Owner, Guid? CardId, string? Card, string Transport, string? Locale)> Received { get; } = new();

    /// <summary>A created group with no scripted <c>AddedCopyIds</c> reports <c>quantity</c> new identifiers, as a create does.</summary>
    public async Task<CollectionMutationOutcome> CreateAsync(
        Guid ownerId,
        JsonElement card,
        string transport,
        string displayLocale,
        CancellationToken cancellationToken)
    {
        var outcome = await Answer("create", ownerId, null, card.GetRawText(), transport, displayLocale);
        return outcome is CollectionMutationOutcome.Succeeded { AddedCopyIds.Count: 0 } created
            ? created with { AddedCopyIds = CollectionSamples.NewCopyIds(card) }
            : outcome;
    }

    public Task<CollectionMutationOutcome> UpdateAsync(
        Guid ownerId,
        Guid cardId,
        JsonElement card,
        string transport,
        string displayLocale,
        CancellationToken cancellationToken) =>
        Answer("update", ownerId, cardId, card.GetRawText(), transport, displayLocale);

    public Task<CollectionMutationOutcome> DeleteAsync(
        Guid ownerId,
        Guid cardId,
        string transport,
        CancellationToken cancellationToken) =>
        Answer("delete", ownerId, cardId, null, transport, null);

    private Task<CollectionMutationOutcome> Answer(
        string kind,
        Guid owner,
        Guid? cardId,
        string? card,
        string transport,
        string? locale)
    {
        Interlocked.Increment(ref calls);
        Received.Enqueue((kind, owner, cardId, card, transport, locale));
        return Failure is null
            ? Task.FromResult(Outcome(kind))
            : Task.FromException<CollectionMutationOutcome>(Failure);
    }
}

/// <summary>
/// An owner-scoped, in-memory collection behind both service contracts, for the
/// transport suites' in-memory world. It keeps the service contract the transports rely
/// on: every read and write is scoped to the owner it is given, an absent and another
/// owner's copy are the same not-found, and on update ownership is decided before the
/// <c>card</c> member's type. It groups by name, finish, condition, and notes only and
/// values nothing, which is all the transport suites need.
/// </summary>
internal sealed class InMemoryCollectionServices : ICollectionReadService, ICollectionSearchReads, ICollectionMutationService
{
    private readonly Lock sync = new();
    private readonly Dictionary<Guid, Group> groups = [];
    private int calls;

    /// <summary>Every service call, reads included.</summary>
    public int Calls => Volatile.Read(ref calls);

    /// <summary>Every owner the endpoints passed in.</summary>
    public ConcurrentQueue<Guid> ObservedOwners { get; } = new();

    public Guid Seed(Guid owner, string name, int copies)
    {
        lock (sync)
        {
            var id = Guid.NewGuid();
            groups[id] = new Group(owner, "other", name, copies, "nonfoil", "near_mint", null);
            return id;
        }
    }

    public string Digest(Guid owner)
    {
        lock (sync)
        {
            return string.Join(
                '\n',
                groups
                    .Where(entry => entry.Value.Owner == owner)
                    .OrderBy(static entry => entry.Key)
                    .Select(static entry => $"{entry.Key:D}|{entry.Value}"));
        }
    }

    public Task<CollectionListResult> ListAsync(
        Guid ownerId,
        CollectionSort sort,
        string displayLocale,
        CancellationToken cancellationToken)
    {
        Observe(ownerId);
        lock (sync)
        {
            var owned = groups
                .Where(entry => entry.Value.Owner == ownerId)
                .OrderBy(static entry => entry.Value.Name, StringComparer.Ordinal)
                .Select(static entry => Summary(entry.Key, entry.Value))
                .ToList();
            var copies = owned.Sum(static card => card.CopyCount);
            var differentCards = CollectionDifferentCardsProductRule.Count(
                owned.Select(static card => ((Guid?)null, card.Game.ToString(), card.Name)));
            return Task.FromResult(new CollectionListResult(
                owned,
                new CollectionListMeta(
                    sort,
                    new CollectionStatsRepresentation(0m, null, copies, owned.Count, differentCards, 0, 0, owned.Count),
                    new CollectionPricingRepresentation(CollectionPricingStatus.Missing, null, null))));
        }
    }

    /// <summary>The list, narrowed to the groups whose name, set code, or notes contain <paramref name="query"/>; the meta counts every group.</summary>
    public async Task<CollectionListResult> SearchAsync(
        Guid owner,
        CollectionSort sort,
        string query,
        string displayLocale,
        CancellationToken cancellationToken)
    {
        var list = await ListAsync(owner, sort, displayLocale, cancellationToken);
        var needle = query.ToLowerInvariant();
        return list with
        {
            Cards =
            [
                .. list.Cards.Where(card => Contains(card.Name, needle) || Contains(card.SetCode, needle) || Contains(card.Notes, needle))
            ]
        };

        static bool Contains(string? field, string needle) =>
            field is not null && field.ToLowerInvariant().Contains(needle, StringComparison.Ordinal);
    }

    public Task<CollectionItemResult?> GetAsync(
        Guid ownerId,
        Guid cardId,
        string displayLocale,
        CancellationToken cancellationToken)
    {
        Observe(ownerId);
        lock (sync)
        {
            return Task.FromResult(
                groups.TryGetValue(cardId, out var group) && group.Owner == ownerId
                    ? new CollectionItemResult(Summary(cardId, group), null)
                    : null);
        }
    }

    public Task<CollectionMutationOutcome> CreateAsync(
        Guid ownerId,
        JsonElement card,
        string transport,
        string displayLocale,
        CancellationToken cancellationToken)
    {
        Observe(ownerId);
        if (Quantity(card) is not { } quantity)
        {
            return Invalid("quantity", "can't be blank");
        }

        lock (sync)
        {
            var candidate = new Group(
                ownerId,
                Text(card, "game") ?? "mtg",
                Text(card, "name") ?? string.Empty,
                quantity,
                Text(card, "finish") ?? "unknown",
                Text(card, "condition") ?? "near_mint",
                Text(card, "notes"));
            var existing = groups.FirstOrDefault(entry => entry.Value with { Copies = 0 } == candidate with { Copies = 0 });
            var id = existing.Value is null ? Guid.NewGuid() : existing.Key;
            var group = existing.Value is null ? candidate : existing.Value with { Copies = existing.Value.Copies + quantity };
            groups[id] = group;
            return Task.FromResult<CollectionMutationOutcome>(new CollectionMutationOutcome.Succeeded(Summary(id, group))
            {
                AddedCopyIds = CollectionSamples.NewCopyIds(card),
            });
        }
    }

    public Task<CollectionMutationOutcome> UpdateAsync(
        Guid ownerId,
        Guid cardId,
        JsonElement card,
        string transport,
        string displayLocale,
        CancellationToken cancellationToken)
    {
        Observe(ownerId);
        lock (sync)
        {
            if (!groups.TryGetValue(cardId, out var group) || group.Owner != ownerId)
            {
                return Task.FromResult<CollectionMutationOutcome>(new CollectionMutationOutcome.NotFound());
            }

            if (card.ValueKind != JsonValueKind.Object)
            {
                return Task.FromResult<CollectionMutationOutcome>(new CollectionMutationOutcome.MalformedCard());
            }

            var updated = group with
            {
                Copies = Quantity(card) ?? group.Copies,
                Name = Text(card, "name") ?? group.Name,
                Finish = Text(card, "finish") ?? group.Finish,
                Condition = Text(card, "condition") ?? group.Condition,
                Notes = card.TryGetProperty("notes", out _) ? Text(card, "notes") : group.Notes
            };
            groups[cardId] = updated;
            return Task.FromResult<CollectionMutationOutcome>(new CollectionMutationOutcome.Succeeded(Summary(cardId, updated)));
        }
    }

    public Task<CollectionMutationOutcome> DeleteAsync(
        Guid ownerId,
        Guid cardId,
        string transport,
        CancellationToken cancellationToken)
    {
        Observe(ownerId);
        lock (sync)
        {
            return Task.FromResult<CollectionMutationOutcome>(
                groups.TryGetValue(cardId, out var group) && group.Owner == ownerId && groups.Remove(cardId)
                    ? new CollectionMutationOutcome.Deleted()
                    : new CollectionMutationOutcome.NotFound());
        }
    }

    private void Observe(Guid owner)
    {
        Interlocked.Increment(ref calls);
        ObservedOwners.Enqueue(owner);
    }

    private static Task<CollectionMutationOutcome> Invalid(string field, string message) =>
        Task.FromResult<CollectionMutationOutcome>(new CollectionMutationOutcome.Invalid(
            new Dictionary<string, IReadOnlyList<string>>(StringComparer.Ordinal) { [field] = [message] }));

    private static int? Quantity(JsonElement card) =>
        card.TryGetProperty("quantity", out var value) && value.ValueKind == JsonValueKind.Number && value.TryGetInt32(out var number)
            ? number
            : card.TryGetProperty("quantity", out value) && value.ValueKind == JsonValueKind.String &&
              int.TryParse(value.GetString(), NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out number)
                ? number
                : null;

    private static string? Text(JsonElement card, string member) =>
        card.TryGetProperty(member, out var value) && value.ValueKind == JsonValueKind.String && value.GetString() is { Length: > 0 } text
            ? text
            : null;

    private static CollectionCardSummary Summary(Guid id, Group group) => new(
        id,
        null,
        Token<CollectionGame>(group.Game),
        group.Name,
        null,
        null,
        group.Copies,
        group.Copies,
        Token<CollectionFinish>(group.Finish),
        Token<CollectionCondition>(group.Condition),
        group.Notes,
        null,
        null,
        null,
        null,
        CollectionValuationStatus.MissingPrice);

    private static T Token<T>(string token) => JsonSerializer.Deserialize<T>(JsonSerializer.Serialize(token))!;

    private sealed record Group(Guid Owner, string Game, string Name, int Copies, string Finish, string Condition, string? Notes);
}

/// <summary>
/// The export pipeline with no database: each export sends the provider's headers through the
/// real response and writes one fixed backup file of one copy; each summary answers
/// <see cref="Summary"/>. It records every call.
/// </summary>
internal sealed class RecordingCollectionExportPipeline : ICollectionExportPipeline
{
    public static readonly DateTime ExportedAt = new(2026, 12, 8, 12, 0, 0, DateTimeKind.Utc);

    private int calls;

    public int Calls => Volatile.Read(ref calls);

    /// <summary>The format, owner, and transport of every export, in call order.</summary>
    public ConcurrentQueue<(string Format, Guid Owner, string Transport)> Exports { get; } = new();

    /// <summary>The format and owner of every summary, in call order.</summary>
    public ConcurrentQueue<(string Format, Guid Owner)> Summaries { get; } = new();

    public CollectionExportSummary Summary { get; set; } = new(3, 3, []);

    /// <summary>The bytes every export writes.</summary>
    public static byte[] File { get; } = CollectionBackupExportWriter.Write(
        ExportedAt,
        null,
        [
            new CollectionBackupCopy(
                CollectionSamples.CardId,
                "mtg",
                "Sample Card",
                "ABC",
                "12a",
                CollectionSamples.PrintId,
                "foil",
                "light_played",
                "binder",
                ExportedAt.AddDays(-1),
                ExportedAt.AddDays(-1))
        ]);

    public async Task ExportAsync(
        ICollectionExportProvider provider,
        Guid ownerId,
        string transport,
        ICollectionExportResponse response,
        CancellationToken cancellationToken)
    {
        Interlocked.Increment(ref calls);
        Exports.Enqueue((provider.FormatId, ownerId, transport));
        await response.StartAsync(provider.MediaType, provider.FileName(ExportedAt), cancellationToken);
        await response.Body.WriteAsync(File, cancellationToken);
        await response.Body.FlushAsync(cancellationToken);
    }

    public Task<CollectionExportSummary> SummarizeAsync(ICollectionExportProvider provider, Guid ownerId, CancellationToken cancellationToken)
    {
        Interlocked.Increment(ref calls);
        Summaries.Enqueue((provider.FormatId, ownerId));
        return Task.FromResult(Summary);
    }
}
