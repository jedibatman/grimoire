using System.Buffers;
using System.Data.Common;
using System.Globalization;
using Grimoire.Server.Features.Catalog.Contracts;
using Grimoire.Server.Features.Collection.Internal.Persistence;
using Grimoire.Server.Features.Collection.Internal.Rules;
using Microsoft.EntityFrameworkCore;

namespace Grimoire.Server.Features.Collection.Internal.Portability.ManaBoxCsv;

/// <summary>One group of the owner's written copies, as the grouped read answers it.</summary>
internal sealed class ManaBoxCsvGroupRow
{
    public Guid PrintId { get; set; }

    public string Name { get; set; } = string.Empty;

    public string? SetCode { get; set; }

    public string? CollectorNumber { get; set; }

    public string Finish { get; set; } = string.Empty;

    public string Condition { get; set; } = string.Empty;

    public int Copies { get; set; }

    /// <summary>The group's earliest <c>inserted_at</c> (UTC, whole seconds).</summary>
    public DateTime Added { get; set; }
}

/// <summary>The owner's copies, and those the export leaves out by reason.</summary>
internal sealed class ManaBoxCsvCountRow
{
    public int Copies { get; set; }

    public int NotMagic { get; set; }

    public int NoPrint { get; set; }

    public int UnknownFinish { get; set; }

    public int UnsupportedValue { get; set; }
}

/// <summary>
/// The <c>manabox-csv</c> export provider (design, ManaBox CSV Export, and Decisions 14 and 18):
/// the owner's MTG copies with a catalog print, a finish of <c>nonfoil</c>, <c>foil</c>, or
/// <c>etched</c>, and one of the six conditions, grouped by print, name, set code, collector
/// number, finish, and condition into rows of at most 5,000 copies, written by
/// <see cref="ManaBoxCsvWriter"/> and flushed every 1,000 rows. Every other copy is left out and
/// counted once, under the first reason that applies. Before the first row it reads, on the
/// snapshot, the left-out counts, the distinct prints of the written copies, and their set names
/// and rarities through <see cref="ICatalogPrintLookup.GetExportLabelsAsync"/>. Every statement
/// on <c>public.cards</c> carries the owner predicate and runs through
/// <see cref="CollectionDbContext"/>.
/// </summary>
internal sealed class ManaBoxCsvExportProvider(ICatalogPrintLookup prints) : ICollectionExportProvider
{
    public const string Id = "manabox-csv";

    /// <summary>The left-out reasons, in the order a copy is checked against them.</summary>
    public const string NotMagic = "not_magic";
    public const string NoPrint = "no_print";
    public const string UnknownFinish = "unknown_finish";
    public const string UnsupportedValue = "unsupported_value";

    /// <summary>The copies the export writes: MTG, with a print, a written finish, and one of the six conditions.</summary>
    private const string Written = """
        c.game = 'mtg'
          AND c.catalog_print_id IS NOT NULL
          AND c.finish IN ('nonfoil', 'foil', 'etched')
          AND c.condition IN ('mint', 'near_mint', 'light_played', 'moderately_played', 'heavily_played', 'damaged')
        """;

    /// <summary>The owner's copies and the left-out copies by their first reason.</summary>
    private const string CountsSql = """
        SELECT pg_catalog.count(*)::integer AS "Copies",
               pg_catalog.count(*) FILTER (WHERE c.game <> 'mtg')::integer AS "NotMagic",
               pg_catalog.count(*) FILTER (WHERE c.game = 'mtg' AND c.catalog_print_id IS NULL)::integer AS "NoPrint",
               pg_catalog.count(*) FILTER (
                   WHERE c.game = 'mtg' AND c.catalog_print_id IS NOT NULL AND c.finish = 'unknown')::integer AS "UnknownFinish",
               pg_catalog.count(*) FILTER (
                   WHERE c.game = 'mtg' AND c.catalog_print_id IS NOT NULL AND c.finish <> 'unknown'
                     AND (c.finish NOT IN ('nonfoil', 'foil', 'etched')
                          OR c.condition NOT IN ('mint', 'near_mint', 'light_played', 'moderately_played', 'heavily_played', 'damaged'))
               )::integer AS "UnsupportedValue"
        FROM public.cards AS c
        WHERE c.user_id = @owner
        """;

    /// <summary>The distinct prints of the owner's written copies.</summary>
    private const string PrintIdsSql = $"""
        SELECT DISTINCT c.catalog_print_id AS "Value"
        FROM public.cards AS c
        WHERE c.user_id = @owner
          AND {Written}
        """;

    /// <summary>
    /// The owner's written copies grouped, in the file's order: name, set code, and collector
    /// number (ordinal, a null as empty), then print id (lowercase text), finish, and condition
    /// (ordinal); a null set code or collector number, then, before an empty one, so the order
    /// is total.
    /// </summary>
    private const string GroupsSql = $"""
        SELECT c.catalog_print_id AS "PrintId", c.name AS "Name", c.set_code AS "SetCode",
               c.collector_number AS "CollectorNumber", c.finish AS "Finish", c.condition AS "Condition",
               pg_catalog.count(*)::integer AS "Copies", pg_catalog.min(c.inserted_at) AS "Added"
        FROM public.cards AS c
        WHERE c.user_id = @owner
          AND {Written}
        GROUP BY c.catalog_print_id, c.name, c.set_code, c.collector_number, c.finish, c.condition
        ORDER BY c.name COLLATE "C",
                 COALESCE(c.set_code, '') COLLATE "C",
                 COALESCE(c.collector_number, '') COLLATE "C",
                 c.catalog_print_id::text COLLATE "C",
                 c.finish COLLATE "C",
                 c.condition COLLATE "C",
                 c.set_code IS NOT NULL,
                 c.collector_number IS NOT NULL
        """;

    public string FormatId => Id;

    public string DisplayName => "ManaBox CSV";

    public string MediaType => "text/csv; charset=utf-8";

    public int ItemsPerFlush => 1_000;

    /// <summary><c>grimoire-manabox-YYYY-MM-DD.csv</c>, the export date in UTC; a local time is refused.</summary>
    public string FileName(DateTime exportedAt)
    {
        if (exportedAt.Kind == DateTimeKind.Local)
        {
            throw new ArgumentException("An export file name uses the UTC date, never local time.", nameof(exportedAt));
        }

        return $"grimoire-manabox-{exportedAt.ToString("yyyy'-'MM'-'dd", CultureInfo.InvariantCulture)}.csv";
    }

    public async Task<CollectionExportSummary> SummarizeAsync(
        Guid ownerId,
        CollectionDbContext context,
        DbTransaction transaction,
        CancellationToken cancellationToken)
    {
        var counts = await CountAsync(context, ownerId, cancellationToken);
        return Summary(counts);
    }

    public async Task<ICollectionExportReader> OpenAsync(
        CollectionExportInput input,
        CollectionDbContext context,
        DbTransaction transaction,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(input);
        ArgumentNullException.ThrowIfNull(context);

        var summary = Summary(await CountAsync(context, input.OwnerId, cancellationToken));
        var printIds = await context.Database
            .SqlQueryRaw<Guid>(PrintIdsSql, CollectionSql.Owner(input.OwnerId))
            .ToListAsync(cancellationToken);
        var labels = await prints.GetExportLabelsAsync(printIds, transaction, cancellationToken);
        var groups = context.Database
            .SqlQueryRaw<ManaBoxCsvGroupRow>(GroupsSql, CollectionSql.Owner(input.OwnerId))
            .AsAsyncEnumerable()
            .GetAsyncEnumerator(cancellationToken);
        return new Reader(groups, labels, summary.Copies - summary.CopiesIncluded);
    }

    private static async Task<ManaBoxCsvCountRow> CountAsync(CollectionDbContext context, Guid ownerId, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(context);

        var counts = await context.Database
            .SqlQueryRaw<ManaBoxCsvCountRow>(CountsSql, CollectionSql.Owner(ownerId))
            .ToListAsync(cancellationToken);
        return counts.Single();
    }

    /// <summary>The summary of <paramref name="counts"/>: only reasons with a copy, in reason order.</summary>
    private static CollectionExportSummary Summary(ManaBoxCsvCountRow counts)
    {
        (string Reason, int Copies)[] reasons =
        [
            (NotMagic, counts.NotMagic),
            (NoPrint, counts.NoPrint),
            (UnknownFinish, counts.UnknownFinish),
            (UnsupportedValue, counts.UnsupportedValue)
        ];
        var leftOut = reasons
            .Where(static reason => reason.Copies > 0)
            .Select(static reason => new CollectionExportLeftOut(reason.Reason, reason.Copies))
            .ToList();
        return new CollectionExportSummary(counts.Copies, counts.Copies - leftOut.Sum(static reason => reason.Copies), leftOut);
    }

    /// <summary>The grouped read through the writer: each group as rows of at most 5,000 copies, one row per item.</summary>
    private sealed class Reader(
        IAsyncEnumerator<ManaBoxCsvGroupRow> groups,
        IReadOnlyDictionary<Guid, CatalogPrintExportLabels> labels,
        int copiesLeftOut) : ICollectionExportReader
    {
        private ManaBoxCsvGroupRow? _group;
        private int _remaining;

        public int CopiesWritten { get; private set; }

        public int CopiesLeftOut => copiesLeftOut;

        public void WriteHeader(IBufferWriter<byte> output) => ManaBoxCsvWriter.WriteHeader(output);

        public async ValueTask<bool> WriteNextAsync(IBufferWriter<byte> output, CancellationToken cancellationToken)
        {
            if (_remaining == 0)
            {
                if (!await groups.MoveNextAsync())
                {
                    return false;
                }

                _group = groups.Current;
                _remaining = _group.Copies;
            }

            var group = _group!;
            var quantity = Math.Min(_remaining, CollectionChangesetProductRule.MaximumQuantity);
            var label = labels.GetValueOrDefault(group.PrintId);
            ManaBoxCsvWriter.WriteRow(output, new ManaBoxCsvRow(
                group.Name,
                group.SetCode,
                label?.SetName,
                group.CollectorNumber,
                group.Finish,
                label?.Rarity,
                quantity,
                group.PrintId,
                group.Condition,
                group.Added));
            _remaining -= quantity;
            CopiesWritten += quantity;
            return true;
        }

        public void WriteTrailer(IBufferWriter<byte> output)
        {
        }

        public ValueTask DisposeAsync() => groups.DisposeAsync();
    }
}
