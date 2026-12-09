using Microsoft.EntityFrameworkCore;
using Npgsql;
using NpgsqlTypes;

namespace Grimoire.Server.Features.Collection.Internal.Persistence;

/// <summary>
/// One grouped summary row: the representative copy id (<c>MIN(id::text)</c>), the eight
/// grouping fields, and the copy count. Its property names are the SQL column aliases.
/// </summary>
internal sealed class CollectionGroupRow
{
    public string RepresentativeId { get; set; } = string.Empty;

    public string Game { get; set; } = string.Empty;

    public string Name { get; set; } = string.Empty;

    public string? SetCode { get; set; }

    public string? CollectorNumber { get; set; }

    public Guid? CatalogPrintId { get; set; }

    public string Finish { get; set; } = string.Empty;

    public string Condition { get; set; } = string.Empty;

    public string? Notes { get; set; }

    public long CopyCount { get; set; }
}

/// <summary>An owner's copy count for one print.</summary>
internal sealed class CollectionPrintCountRow
{
    public Guid PrintId { get; set; }

    public long Copies { get; set; }
}

/// <summary>One of the owner's listed copies, locked, and whether it is unedited since its insert.</summary>
internal sealed class CollectionUndoRow
{
    public Guid Id { get; set; }

    public bool Untouched { get; set; }
}

/// <summary>The eight grouping fields of a copy.</summary>
internal sealed record CollectionGroupIdentity(
    string Game,
    string Name,
    string? SetCode,
    string? CollectorNumber,
    Guid? CatalogPrintId,
    string Finish,
    string Condition,
    string? Notes)
{
    public static CollectionGroupIdentity Of(CollectionCardRow row)
    {
        ArgumentNullException.ThrowIfNull(row);

        return new(row.Game, row.Name, row.SetCode, row.CollectorNumber, row.CatalogPrintId, row.Finish, row.Condition, row.Notes);
    }
}

/// <summary>
/// Every collection statement. Each one
/// binds the owner as <c>@owner</c> and, for a read, update, or delete, filters on
/// <c>user_id = @owner</c>; an insert writes <c>@owner</c> as <c>user_id</c>. They run
/// through <see cref="CollectionDbContext"/>, so its gate-aware interceptor sees each.
/// </summary>
internal static class CollectionSql
{
    private const string GroupColumns = """
        pg_catalog.min(c.id::text) AS "RepresentativeId",
        c.game AS "Game",
        c.name AS "Name",
        c.set_code AS "SetCode",
        c.collector_number AS "CollectorNumber",
        c.catalog_print_id AS "CatalogPrintId",
        c.finish AS "Finish",
        c.condition AS "Condition",
        c.notes AS "Notes",
        pg_catalog.count(c.id) AS "CopyCount"
        """;

    private const string GroupBy =
        "GROUP BY c.user_id, c.game, c.name, c.set_code, c.collector_number, c.catalog_print_id, c.finish, c.condition, c.notes";

    /// <summary>
    /// The grouped list: SQL grouping (so null fields group together and
    /// notes compare exactly) in the default order under the database collation.
    /// </summary>
    public const string ListGroupsSql = $"""
        SELECT {GroupColumns}
        FROM public.cards AS c
        WHERE c.user_id = @owner
        {GroupBy}
        ORDER BY pg_catalog.lower(c.name), c.set_code, c.collector_number, c.finish, c.condition, c.notes NULLS LAST
        """;

    /// <summary>
    /// The group of one copy: the group of the owner's copy <c>@id</c>, which
    /// is empty when that copy is absent or another owner's.
    /// </summary>
    public const string GroupOfCopySql = $"""
        SELECT {GroupColumns}
        FROM public.cards AS c
        JOIN public.cards AS a ON a.id = @id AND a.user_id = @owner
        WHERE c.user_id = @owner
          AND c.game = a.game
          AND c.name = a.name
          AND c.set_code IS NOT DISTINCT FROM a.set_code
          AND c.collector_number IS NOT DISTINCT FROM a.collector_number
          AND c.catalog_print_id IS NOT DISTINCT FROM a.catalog_print_id
          AND c.finish = a.finish
          AND c.condition = a.condition
          AND c.notes IS NOT DISTINCT FROM a.notes
        {GroupBy}
        """;

    private const string CopyColumns =
        "id, game, name, set_code, collector_number, quantity, condition, notes, user_id, inserted_at, updated_at, catalog_print_id, finish";

    /// <summary>The addressed copy, without a lock.</summary>
    public const string CopySql = $"""
        SELECT {CopyColumns}
        FROM public.cards
        WHERE id = @id AND user_id = @owner
        """;

    /// <summary>The addressed copy, locked (step 5).</summary>
    public const string LockCopySql = $"""
        SELECT {CopyColumns}
        FROM public.cards
        WHERE id = @id AND user_id = @owner
        FOR UPDATE
        """;

    private const string GroupRowsPredicate = """
        WHERE user_id = @owner
          AND game = @game
          AND name = @name
          AND set_code IS NOT DISTINCT FROM @set_code
          AND collector_number IS NOT DISTINCT FROM @collector_number
          AND catalog_print_id IS NOT DISTINCT FROM @catalog_print_id
          AND finish = @finish
          AND condition = @condition
          AND notes IS NOT DISTINCT FROM @notes
        ORDER BY inserted_at, id
        """;

    /// <summary>The rows of one group, without a lock.</summary>
    public const string GroupRowsSql = $"""
        SELECT {CopyColumns}
        FROM public.cards
        {GroupRowsPredicate}
        """;

    /// <summary>The group's copies, locked in insertion order (step 5).</summary>
    public const string LockGroupRowsSql = $"""
        SELECT {CopyColumns}
        FROM public.cards
        {GroupRowsPredicate}
        FOR UPDATE
        """;

    /// <summary>
    /// The one <c>updated_at</c> every statement that changes a copy writes: the mutation time,
    /// but at least one second after the copy's insert. The columns keep whole seconds, so an
    /// edit in the same second as the insert would otherwise leave <c>updated_at</c> equal to
    /// <c>inserted_at</c>, and exact add undo would take the edited copy for an untouched one.
    /// </summary>
    public const string UpdatedAtExpression = "GREATEST(@now, inserted_at + interval '1 second')";

    /// <summary>
    /// Rewrites every kept copy with the resulting fields and a fresh <c>updated_at</c>, always
    /// later than the copy's <c>inserted_at</c> (<see cref="UpdatedAtExpression"/>).
    /// </summary>
    public const string UpdateCopiesSql = $"""
        UPDATE public.cards
        SET game = @game,
            name = @name,
            set_code = @set_code,
            collector_number = @collector_number,
            quantity = 1,
            finish = @finish,
            condition = @condition,
            notes = @notes,
            catalog_print_id = @catalog_print_id,
            user_id = @owner,
            updated_at = {UpdatedAtExpression}
        WHERE id = ANY(@ids) AND user_id = @owner
        """;

    public const string DeleteCopiesSql = """
        DELETE FROM public.cards
        WHERE id = ANY(@ids) AND user_id = @owner
        """;

    /// <summary>
    /// Exact add undo, step one: the owner's copies among <c>@ids</c>, locked in identifier
    /// order, each with whether it is unedited since its insert. Another owner's identifier
    /// matches nothing.
    /// </summary>
    public const string LockListedCopiesSql = """
        SELECT id AS "Id", updated_at = inserted_at AS "Untouched"
        FROM public.cards
        WHERE id = ANY(@ids) AND user_id = @owner
        ORDER BY id
        FOR UPDATE
        """;

    /// <summary>Exact add undo, step two: delete the owner's listed copies that are unedited since their insert.</summary>
    public const string DeleteUntouchedCopiesSql = """
        DELETE FROM public.cards
        WHERE id = ANY(@ids) AND user_id = @owner AND updated_at = inserted_at
        """;

    /// <summary>One multi-row insert of new copies, each with <c>quantity = 1</c> and one shared timestamp.</summary>
    public const string InsertCopiesSql = """
        INSERT INTO public.cards (
            id, game, name, set_code, collector_number, quantity, finish, condition, notes,
            catalog_print_id, user_id, inserted_at, updated_at)
        SELECT new_copy.id, @game, @name, @set_code, @collector_number, 1, @finish, @condition, @notes,
               @catalog_print_id, @owner, @now, @now
        FROM pg_catalog.unnest(@ids) AS new_copy(id)
        """;

    /// <summary>The owner's copies per referenced print, for the owned-copy counts.</summary>
    public const string PrintCountsSql = """
        SELECT c.catalog_print_id AS "PrintId", pg_catalog.count(c.id) AS "Copies"
        FROM public.cards AS c
        WHERE c.user_id = @owner AND c.catalog_print_id IS NOT NULL
        GROUP BY c.catalog_print_id
        """;

    /// <summary>The owner's copies of each listed print (<c>@prints</c>), for the owned count route.</summary>
    public const string OwnedPrintCountsSql = """
        SELECT c.catalog_print_id AS "PrintId", pg_catalog.count(c.id) AS "Copies"
        FROM public.cards AS c
        WHERE c.user_id = @owner AND c.catalog_print_id = ANY(@prints)
        GROUP BY c.catalog_print_id
        """;

    public static NpgsqlParameter Owner(Guid ownerId) => new("owner", NpgsqlDbType.Uuid) { Value = ownerId };

    public static NpgsqlParameter Id(Guid id) => new("id", NpgsqlDbType.Uuid) { Value = id };

    public static NpgsqlParameter Ids(IReadOnlyCollection<Guid> ids) =>
        new("ids", NpgsqlDbType.Array | NpgsqlDbType.Uuid) { Value = ids.ToArray() };

    public static NpgsqlParameter Now(DateTime now) => new("now", NpgsqlDbType.Timestamp) { Value = now };

    /// <summary>The eight grouping fields as <c>@game</c> through <c>@notes</c>.</summary>
    public static NpgsqlParameter[] Identity(CollectionGroupIdentity identity)
    {
        ArgumentNullException.ThrowIfNull(identity);

        return
        [
            Text("game", identity.Game),
            Text("name", identity.Name),
            Text("set_code", identity.SetCode),
            Text("collector_number", identity.CollectorNumber),
            new NpgsqlParameter("catalog_print_id", NpgsqlDbType.Uuid) { Value = (object?)identity.CatalogPrintId ?? DBNull.Value },
            Text("finish", identity.Finish),
            Text("condition", identity.Condition),
            Text("notes", identity.Notes)
        ];
    }

    public static async Task<CollectionCardRow?> ReadCopyAsync(
        CollectionDbContext context,
        Guid ownerId,
        Guid id,
        bool lockRow,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(context);

        var rows = await context.Cards
            .FromSqlRaw(lockRow ? LockCopySql : CopySql, Id(id), Owner(ownerId))
            .AsNoTracking()
            .ToListAsync(cancellationToken);
        return rows.Count == 0 ? null : rows[0];
    }

    public static Task<List<CollectionCardRow>> ReadGroupRowsAsync(
        CollectionDbContext context,
        Guid ownerId,
        CollectionGroupIdentity identity,
        bool lockRows,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(context);

        return context.Cards
            .FromSqlRaw(lockRows ? LockGroupRowsSql : GroupRowsSql, [Owner(ownerId), .. Identity(identity)])
            .AsNoTracking()
            .ToListAsync(cancellationToken);
    }

    public static Task<List<CollectionGroupRow>> ListGroupsAsync(
        CollectionDbContext context,
        Guid ownerId,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(context);

        return context.Database
            .SqlQueryRaw<CollectionGroupRow>(ListGroupsSql, Owner(ownerId))
            .ToListAsync(cancellationToken);
    }

    public static async Task<CollectionGroupRow?> ReadGroupOfCopyAsync(
        CollectionDbContext context,
        Guid ownerId,
        Guid copyId,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(context);

        var rows = await context.Database
            .SqlQueryRaw<CollectionGroupRow>(GroupOfCopySql, Id(copyId), Owner(ownerId))
            .ToListAsync(cancellationToken);
        return rows.Count == 0 ? null : rows[0];
    }

    public static Task<List<CollectionPrintCountRow>> ReadPrintCountsAsync(
        CollectionDbContext context,
        Guid ownerId,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(context);

        return context.Database
            .SqlQueryRaw<CollectionPrintCountRow>(PrintCountsSql, Owner(ownerId))
            .ToListAsync(cancellationToken);
    }

    public static Task<List<CollectionPrintCountRow>> ReadOwnedPrintCountsAsync(
        CollectionDbContext context,
        Guid ownerId,
        IReadOnlyCollection<Guid> printIds,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(printIds);

        return context.Database
            .SqlQueryRaw<CollectionPrintCountRow>(
                OwnedPrintCountsSql,
                Owner(ownerId),
                new NpgsqlParameter("prints", NpgsqlDbType.Array | NpgsqlDbType.Uuid) { Value = printIds.ToArray() })
            .ToListAsync(cancellationToken);
    }

    public static Task<int> UpdateCopiesAsync(
        CollectionDbContext context,
        Guid ownerId,
        IReadOnlyCollection<Guid> ids,
        CollectionGroupIdentity values,
        DateTime now,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(context);

        return context.Database.ExecuteSqlRawAsync(
            UpdateCopiesSql,
            [Owner(ownerId), Ids(ids), Now(now), .. Identity(values)],
            cancellationToken);
    }

    public static Task<int> DeleteCopiesAsync(
        CollectionDbContext context,
        Guid ownerId,
        IReadOnlyCollection<Guid> ids,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(context);

        return context.Database.ExecuteSqlRawAsync(
            DeleteCopiesSql,
            [Owner(ownerId), Ids(ids)],
            cancellationToken);
    }

    public static Task<List<CollectionUndoRow>> LockListedCopiesAsync(
        CollectionDbContext context,
        Guid ownerId,
        IReadOnlyCollection<Guid> ids,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(context);

        return context.Database
            .SqlQueryRaw<CollectionUndoRow>(LockListedCopiesSql, Owner(ownerId), Ids(ids))
            .ToListAsync(cancellationToken);
    }

    public static Task<int> DeleteUntouchedCopiesAsync(
        CollectionDbContext context,
        Guid ownerId,
        IReadOnlyCollection<Guid> ids,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(context);

        return context.Database.ExecuteSqlRawAsync(
            DeleteUntouchedCopiesSql,
            [Owner(ownerId), Ids(ids)],
            cancellationToken);
    }

    public static Task<int> InsertCopiesAsync(
        CollectionDbContext context,
        Guid ownerId,
        IReadOnlyCollection<Guid> ids,
        CollectionGroupIdentity values,
        DateTime now,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(context);

        return context.Database.ExecuteSqlRawAsync(
            InsertCopiesSql,
            [Owner(ownerId), Ids(ids), Now(now), .. Identity(values)],
            cancellationToken);
    }

    private static NpgsqlParameter Text(string name, string? value) =>
        new(name, NpgsqlDbType.Varchar) { Value = (object?)value ?? DBNull.Value };
}
