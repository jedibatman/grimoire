using System.Data;
using Grimoire.Server.Features.Decks.Internal.Persistence;
using Microsoft.EntityFrameworkCore;
using Npgsql;
using NpgsqlTypes;

namespace Grimoire.Server.Features.Decks.Internal.Construction;

/// <summary>
/// A deck's children as one statement set read them, with their content fingerprint. Entries
/// are in section priority order, then <c>inserted_at</c>, then identifier in PostgreSQL
/// <c>uuid</c> order; commanders are by position.
/// </summary>
internal sealed record DeckContent(
    IReadOnlyList<DeckEntryRow> Entries,
    IReadOnlyList<DeckCommanderRow> Commanders,
    string Fingerprint)
{
    public static DeckContent Empty { get; } = new([], [], DeckContentFingerprint.Compute([], []));

    /// <summary>Every Oracle card the entries and commanders reference.</summary>
    public IEnumerable<Guid> OracleCardIds =>
        Entries.Select(static entry => entry.OracleCardId).Concat(Commanders.Select(static commander => commander.OracleCardId));

    /// <summary>Every exact print the entries and commanders reference.</summary>
    public IEnumerable<Guid> PrintIds =>
        Entries.Select(static entry => entry.CatalogPrintId)
            .Concat(Commanders.Select(static commander => commander.CatalogPrintId))
            .OfType<Guid>();
}

/// <summary>One entry to insert.</summary>
internal sealed record DeckEntryInsert(string Section, Guid OracleCardId, Guid? CatalogPrintId, int Quantity);

/// <summary>One commander designation to insert, with its new row and designation identifiers.</summary>
internal sealed record DeckCommanderInsert(Guid OracleCardId, Guid? CatalogPrintId, string Role, int Position);

/// <summary>
/// The statements of deck construction, on a <see cref="DecksDbContext"/> whose transaction
/// the caller opened. Every statement runs through the context, so the read-only command
/// guard sees it, and is scoped by deck identifier; only the deck reads also take the owner.
/// </summary>
internal static class DeckConstructionStore
{
    /// <summary>
    /// The per-deck lock: <c>SELECT … FROM decks WHERE id = @deck AND user_id = @owner FOR UPDATE</c>.
    /// Null when the deck does not exist, belongs to another owner, or was deleted by a
    /// transaction that committed while this one waited.
    /// </summary>
    public static async Task<DeckRow?> LockOwnedDeckAsync(
        DecksDbContext context,
        Guid ownerId,
        Guid deckId,
        CancellationToken cancellationToken)
    {
        var rows = await context.Decks
            .FromSqlRaw(
                """
                SELECT id, name, format, notes, user_id, inserted_at, updated_at
                FROM public.decks
                WHERE id = @deck AND user_id = @owner
                FOR UPDATE
                """,
                Uuid("deck", deckId),
                Uuid("owner", ownerId))
            .ToListAsync(cancellationToken);
        return rows.Count == 0 ? null : rows[0];
    }

    /// <summary>The owner's deck without a lock, or null.</summary>
    public static Task<DeckRow?> ReadOwnedDeckAsync(
        DecksDbContext context,
        Guid ownerId,
        Guid deckId,
        CancellationToken cancellationToken) =>
        context.Decks
            .Where(deck => deck.Id == deckId && deck.UserId == ownerId)
            .FirstOrDefaultAsync(cancellationToken);

    /// <summary>The deck's entries and commanders, ordered, with their fingerprint.</summary>
    public static async Task<DeckContent> ReadContentAsync(
        DecksDbContext context,
        Guid deckId,
        CancellationToken cancellationToken)
    {
        var entries = await context.DeckEntries
            .Where(entry => entry.DeckId == deckId)
            .OrderBy(static entry => entry.Section == "mainboard" ? 0 : entry.Section == "sideboard" ? 1 : 2)
            .ThenBy(static entry => entry.InsertedAt)
            .ThenBy(static entry => entry.Id)
            .ToListAsync(cancellationToken);
        var commanders = await context.DeckCommanders
            .Where(commander => commander.DeckId == deckId)
            .OrderBy(static commander => commander.Position)
            .ToListAsync(cancellationToken);
        return new DeckContent(entries, commanders, DeckContentFingerprint.Compute(entries, commanders));
    }

    /// <summary>Makes the open transaction read-only; it must run before any other statement.</summary>
    public static Task SetReadOnlyAsync(DecksDbContext context, CancellationToken cancellationToken) =>
        context.Database.ExecuteSqlRawAsync("SET TRANSACTION READ ONLY", cancellationToken);

    public static Task InsertDeckAsync(DecksDbContext context, DeckRow deck, CancellationToken cancellationToken) =>
        context.Database.ExecuteSqlRawAsync(
            """
            INSERT INTO public.decks (id, name, format, notes, user_id, inserted_at, updated_at)
            VALUES (@deck, @name, @format, @notes, @owner, @inserted, @updated)
            """,
            [
                Uuid("deck", deck.Id),
                Text("name", deck.Name),
                Text("format", deck.Format),
                Text("notes", deck.Notes),
                Uuid("owner", deck.UserId),
                Timestamp("inserted", deck.InsertedAt),
                Timestamp("updated", deck.UpdatedAt)
            ],
            cancellationToken);

    public static Task UpdateDeckAsync(DecksDbContext context, DeckRow deck, CancellationToken cancellationToken) =>
        context.Database.ExecuteSqlRawAsync(
            """
            UPDATE public.decks
            SET name = @name, format = @format, notes = @notes, updated_at = @updated
            WHERE id = @deck
            """,
            [
                Uuid("deck", deck.Id),
                Text("name", deck.Name),
                Text("format", deck.Format),
                Text("notes", deck.Notes),
                Timestamp("updated", deck.UpdatedAt)
            ],
            cancellationToken);

    public static Task DeleteDeckAsync(DecksDbContext context, Guid deckId, CancellationToken cancellationToken) =>
        context.Database.ExecuteSqlRawAsync(
            "DELETE FROM public.decks WHERE id = @deck",
            [Uuid("deck", deckId)],
            cancellationToken);

    /// <summary>
    /// Adds the entry for (section, Oracle card, exact print), or replaces its quantity,
    /// through the conflict target of the matching partial unique index.
    /// </summary>
    public static Task UpsertEntryAsync(
        DecksDbContext context,
        Guid deckId,
        DeckEntryInsert entry,
        DateTime now,
        CancellationToken cancellationToken)
    {
        var sql = entry.CatalogPrintId is null ? UpsertNoPrintEntrySql : UpsertExactPrintEntrySql;
        return context.Database.ExecuteSqlRawAsync(
            sql,
            [
                Uuid("id", Guid.NewGuid()),
                Text("section", entry.Section),
                Integer("quantity", entry.Quantity),
                Uuid("deck", deckId),
                Uuid("oracle", entry.OracleCardId),
                Uuid("print", entry.CatalogPrintId),
                Timestamp("now", now)
            ],
            cancellationToken);
    }

    private const string UpsertNoPrintEntrySql =
        """
        INSERT INTO public.deck_entries
            (id, section, quantity, deck_id, oracle_card_id, catalog_print_id, inserted_at, updated_at)
        VALUES (@id, @section, @quantity, @deck, @oracle, @print, @now, @now)
        ON CONFLICT (deck_id, section, oracle_card_id) WHERE catalog_print_id IS NULL
        DO UPDATE SET quantity = excluded.quantity, updated_at = excluded.updated_at
        """;

    private const string UpsertExactPrintEntrySql =
        """
        INSERT INTO public.deck_entries
            (id, section, quantity, deck_id, oracle_card_id, catalog_print_id, inserted_at, updated_at)
        VALUES (@id, @section, @quantity, @deck, @oracle, @print, @now, @now)
        ON CONFLICT (deck_id, section, oracle_card_id, catalog_print_id) WHERE catalog_print_id IS NOT NULL
        DO UPDATE SET quantity = excluded.quantity, updated_at = excluded.updated_at
        """;

    /// <summary>
    /// The owner's decks by <c>updated_at</c> descending, <c>inserted_at</c> descending,
    /// PostgreSQL <c>lower(name)</c>, and identifier.
    /// </summary>
    public static Task<List<DeckRow>> ListOwnedDecksAsync(
        DecksDbContext context,
        Guid ownerId,
        CancellationToken cancellationToken) =>
        context.Decks
            .FromSqlRaw(
                """
                SELECT id, name, format, notes, user_id, inserted_at, updated_at
                FROM public.decks
                WHERE user_id = @owner
                ORDER BY updated_at DESC, inserted_at DESC, pg_catalog.lower(name), id
                """,
                Uuid("owner", ownerId))
            .ToListAsync(cancellationToken);

    /// <summary>The owner's Commander-format decks by PostgreSQL <c>lower(name)</c>, <c>inserted_at</c>, and identifier.</summary>
    public static Task<List<DeckRow>> ListOwnedCommanderDecksAsync(
        DecksDbContext context,
        Guid ownerId,
        CancellationToken cancellationToken) =>
        context.Decks
            .FromSqlRaw(
                """
                SELECT id, name, format, notes, user_id, inserted_at, updated_at
                FROM public.decks
                WHERE user_id = @owner AND format = 'commander'
                ORDER BY pg_catalog.lower(name), inserted_at, id
                """,
                Uuid("owner", ownerId))
            .ToListAsync(cancellationToken);

    public static Task UpdateEntryQuantityAsync(
        DecksDbContext context,
        Guid deckId,
        Guid entryId,
        int quantity,
        DateTime now,
        CancellationToken cancellationToken) =>
        context.Database.ExecuteSqlRawAsync(
            "UPDATE public.deck_entries SET quantity = @quantity, updated_at = @now WHERE id = @id AND deck_id = @deck",
            [Integer("quantity", quantity), Timestamp("now", now), Uuid("id", entryId), Uuid("deck", deckId)],
            cancellationToken);

    public static Task DeleteEntriesAsync(
        DecksDbContext context,
        Guid deckId,
        IReadOnlyCollection<Guid> entryIds,
        CancellationToken cancellationToken) =>
        entryIds.Count == 0
            ? Task.FromResult(0)
            : context.Database.ExecuteSqlRawAsync(
                "DELETE FROM public.deck_entries WHERE deck_id = @deck AND id = ANY(@ids)",
                [Uuid("deck", deckId), Uuids("ids", entryIds)],
                cancellationToken);

    public static Task DeleteCommandersAsync(
        DecksDbContext context,
        Guid deckId,
        IReadOnlyCollection<Guid> commanderIds,
        CancellationToken cancellationToken) =>
        commanderIds.Count == 0
            ? Task.FromResult(0)
            : context.Database.ExecuteSqlRawAsync(
                "DELETE FROM public.deck_commanders WHERE deck_id = @deck AND id = ANY(@ids)",
                [Uuid("deck", deckId), Uuids("ids", commanderIds)],
                cancellationToken);

    public static Task InsertEntriesAsync(
        DecksDbContext context,
        Guid deckId,
        IReadOnlyList<DeckEntryInsert> entries,
        DateTime now,
        CancellationToken cancellationToken) =>
        entries.Count == 0
            ? Task.FromResult(0)
            : context.Database.ExecuteSqlRawAsync(
                """
                INSERT INTO public.deck_entries
                    (id, section, quantity, deck_id, oracle_card_id, catalog_print_id, inserted_at, updated_at)
                SELECT row.id, row.section, row.quantity, @deck, row.oracle_card_id, row.catalog_print_id, @now, @now
                FROM unnest(@ids, @sections, @quantities, @oracles, @prints)
                    AS row (id, section, quantity, oracle_card_id, catalog_print_id)
                """,
                [
                    Uuid("deck", deckId),
                    Timestamp("now", now),
                    Uuids("ids", [.. entries.Select(static _ => Guid.NewGuid())]),
                    new NpgsqlParameter("sections", NpgsqlDbType.Array | NpgsqlDbType.Text)
                    {
                        Value = entries.Select(static entry => entry.Section).ToArray()
                    },
                    new NpgsqlParameter("quantities", NpgsqlDbType.Array | NpgsqlDbType.Integer)
                    {
                        Value = entries.Select(static entry => entry.Quantity).ToArray()
                    },
                    Uuids("oracles", [.. entries.Select(static entry => entry.OracleCardId)]),
                    NullableUuids("prints", [.. entries.Select(static entry => entry.CatalogPrintId)])
                ],
                cancellationToken);

    public static Task InsertCommandersAsync(
        DecksDbContext context,
        Guid deckId,
        IReadOnlyList<DeckCommanderInsert> commanders,
        DateTime now,
        CancellationToken cancellationToken) =>
        commanders.Count == 0
            ? Task.FromResult(0)
            : context.Database.ExecuteSqlRawAsync(
                """
                INSERT INTO public.deck_commanders
                    (id, commander_designation_id, role, position, deck_id, oracle_card_id, catalog_print_id,
                     inserted_at, updated_at)
                SELECT row.id, row.designation_id, row.role, row.position, @deck, row.oracle_card_id,
                       row.catalog_print_id, @now, @now
                FROM unnest(@ids, @designations, @roles, @positions, @oracles, @prints)
                    AS row (id, designation_id, role, position, oracle_card_id, catalog_print_id)
                """,
                [
                    Uuid("deck", deckId),
                    Timestamp("now", now),
                    Uuids("ids", [.. commanders.Select(static _ => Guid.NewGuid())]),
                    Uuids("designations", [.. commanders.Select(static _ => Guid.NewGuid())]),
                    new NpgsqlParameter("roles", NpgsqlDbType.Array | NpgsqlDbType.Text)
                    {
                        Value = commanders.Select(static commander => commander.Role).ToArray()
                    },
                    new NpgsqlParameter("positions", NpgsqlDbType.Array | NpgsqlDbType.Integer)
                    {
                        Value = commanders.Select(static commander => commander.Position).ToArray()
                    },
                    Uuids("oracles", [.. commanders.Select(static commander => commander.OracleCardId)]),
                    NullableUuids("prints", [.. commanders.Select(static commander => commander.CatalogPrintId)])
                ],
                cancellationToken);

    /// <summary>
    /// The write timestamp: the clock's UTC time truncated to whole seconds, stored without a
    /// zone. The <c>timestamp(0)</c> columns would otherwise round.
    /// </summary>
    public static DateTime Now(TimeProvider time)
    {
        ArgumentNullException.ThrowIfNull(time);
        var now = time.GetUtcNow().UtcDateTime;
        return new DateTime(now.Ticks - (now.Ticks % TimeSpan.TicksPerSecond), DateTimeKind.Unspecified);
    }

    /// <summary>A stored timestamp (UTC without a zone) as a UTC offset value.</summary>
    public static DateTimeOffset Utc(DateTime stored) => new(DateTime.SpecifyKind(stored, DateTimeKind.Utc));

    private static NpgsqlParameter Uuid(string name, Guid? value) =>
        new(name, NpgsqlDbType.Uuid) { Value = value is { } id ? id : DBNull.Value };

    private static NpgsqlParameter Uuids(string name, IReadOnlyCollection<Guid> values) =>
        new(name, NpgsqlDbType.Array | NpgsqlDbType.Uuid) { Value = values.ToArray() };

    private static NpgsqlParameter NullableUuids(string name, IReadOnlyCollection<Guid?> values) =>
        new(name, NpgsqlDbType.Array | NpgsqlDbType.Uuid) { Value = values.ToArray() };

    private static NpgsqlParameter Text(string name, string? value) =>
        new(name, NpgsqlDbType.Text) { Value = (object?)value ?? DBNull.Value };

    private static NpgsqlParameter Integer(string name, int value) =>
        new(name, NpgsqlDbType.Integer) { Value = value };

    private static NpgsqlParameter Timestamp(string name, DateTime value) =>
        new(name, NpgsqlDbType.Timestamp) { Value = DateTime.SpecifyKind(value, DateTimeKind.Unspecified) };
}

/// <summary>The PostgreSQL error states construction mutations act on.</summary>
internal static class DeckSqlStates
{
    public const string Deadlock = "40P01";
    public const string ForeignKeyViolation = "23503";

    /// <summary>The foreign keys from deck rows into the catalog.</summary>
    public static IReadOnlySet<string> CatalogForeignKeys { get; } = new HashSet<string>(StringComparer.Ordinal)
    {
        "deck_entries_oracle_card_id_fkey",
        "deck_entries_catalog_print_id_fkey",
        "deck_commanders_oracle_card_id_fkey",
        "deck_commanders_catalog_print_id_fkey"
    };

    public static bool IsDeadlock(Exception exception) => Find(exception) is { SqlState: Deadlock };

    /// <summary>A foreign-key violation on a deck row's catalog reference: a catalog row removed after resolution.</summary>
    public static bool IsCatalogForeignKeyViolation(Exception exception) =>
        Find(exception) is { SqlState: ForeignKeyViolation, ConstraintName: { } constraint } &&
        CatalogForeignKeys.Contains(constraint);

    private static PostgresException? Find(Exception? exception)
    {
        for (var current = exception; current is not null; current = current.InnerException)
        {
            if (current is PostgresException postgres)
            {
                return postgres;
            }
        }

        return null;
    }
}

/// <summary>The isolation levels construction uses.</summary>
internal static class DeckIsolation
{
    /// <summary>Every mutation: the deck lock serializes; each statement sees committed rows.</summary>
    public const IsolationLevel Mutation = IsolationLevel.ReadCommitted;

    /// <summary>Every multi-statement read: one snapshot for the deck, its children, and the fingerprint.</summary>
    public const IsolationLevel Read = IsolationLevel.RepeatableRead;
}
