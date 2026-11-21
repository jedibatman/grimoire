using System.Text;
using Npgsql;
using NpgsqlTypes;

namespace Grimoire.Server.Features.Catalog.Internal.Ingestion;

/// <summary>The command timeouts of an import's database work (design Decision 6: every command has its own).</summary>
internal static class CatalogImportTimeouts
{
    /// <summary>A bulk statement: the COPY, a staging index, an upsert, or the stale deletion.</summary>
    public static readonly TimeSpan Bulk = TimeSpan.FromMinutes(20);

    /// <summary>An audit read or write.</summary>
    public static readonly TimeSpan Audit = TimeSpan.FromSeconds(30);

    public static int Seconds(TimeSpan timeout) => (int)Math.Ceiling(timeout.TotalSeconds);
}

/// <summary>
/// The session staging of one import (design Decision 7): temporary tables on the import's
/// own connection, written by binary <c>COPY</c> before the catalog write lock is taken.
/// <c>catalog_stage_prints</c> holds every streamed print, raw payload included, and keeps
/// only the last occurrence of a repeated print id; the variation roots, the Oracle
/// finalize values, and the resolved sets come from the in-memory passes. The finalize
/// transaction reads them set-based, and <see cref="DropAsync"/> discards them.
/// </summary>
internal static class CatalogImportStaging
{
    public const string Prints = "pg_temp.catalog_stage_prints";
    public const string Roots = "pg_temp.catalog_stage_roots";
    public const string Oracles = "pg_temp.catalog_stage_oracles";
    public const string Sets = "pg_temp.catalog_stage_sets";

    /// <summary>The print columns in staging, in <c>COPY</c> order, after <c>source_ordinal</c>.</summary>
    public const string PrintColumns =
        "id, oracle_card_id, game, provider, name, face_names, set_code, set_name, collector_number, " +
        "released_at, set_type, layout, rarity, price_usd, price_usd_foil, price_usd_etched, price_eur, " +
        "price_eur_foil, price_tix, is_nonfoil_available, is_foil_available, is_etched_available, " +
        "scryfall_uri, image_uri, search_text, parent_set_code, icon_svg_uri, standard_release_root_code, " +
        "is_standard_family_print, is_variation, variation_of_print_id, variation_root_print_id, payload";

    public const string SetColumns =
        "code, scryfall_id, name, set_type, released_at, parent_set_code, icon_svg_uri, search_uri, " +
        "card_count, digital, standard_release_root_code, is_mainline_standard_release, is_standard_release_member";

    private const string CreateSql = $"""
        DROP TABLE IF EXISTS {Prints}, {Roots}, {Oracles}, {Sets};
        CREATE TEMPORARY TABLE catalog_stage_prints (
            source_ordinal integer NOT NULL,
            id uuid NOT NULL,
            oracle_card_id uuid NOT NULL,
            game text NOT NULL,
            provider text NOT NULL,
            name text NOT NULL,
            face_names text[] NOT NULL,
            set_code text NOT NULL,
            set_name text NOT NULL,
            collector_number text NOT NULL,
            released_at date,
            set_type text,
            layout text,
            rarity text,
            price_usd numeric,
            price_usd_foil numeric,
            price_usd_etched numeric,
            price_eur numeric,
            price_eur_foil numeric,
            price_tix numeric,
            is_nonfoil_available boolean NOT NULL,
            is_foil_available boolean NOT NULL,
            is_etched_available boolean NOT NULL,
            scryfall_uri text,
            image_uri text,
            search_text text NOT NULL,
            parent_set_code text,
            icon_svg_uri text,
            standard_release_root_code text,
            is_standard_family_print boolean NOT NULL,
            is_variation boolean NOT NULL,
            variation_of_print_id uuid,
            variation_root_print_id uuid NOT NULL,
            payload jsonb NOT NULL);
        CREATE TEMPORARY TABLE catalog_stage_roots (id uuid PRIMARY KEY, root_id uuid NOT NULL);
        CREATE TEMPORARY TABLE catalog_stage_oracles (
            id uuid PRIMARY KEY,
            featured_print_id uuid NOT NULL,
            print_count integer NOT NULL,
            standard_family_print_count integer NOT NULL);
        CREATE TEMPORARY TABLE catalog_stage_sets (
            code text,
            scryfall_id uuid,
            name text,
            set_type text,
            released_at date,
            parent_set_code text,
            icon_svg_uri text,
            search_uri text,
            card_count integer,
            digital boolean NOT NULL,
            standard_release_root_code text,
            is_mainline_standard_release boolean NOT NULL,
            is_standard_release_member boolean NOT NULL);
        """;

    /// <summary>Creates the staging tables, replacing any left on this session.</summary>
    public static Task CreateAsync(NpgsqlConnection connection, CancellationToken cancellationToken)
    {
        return ExecuteAsync(connection, CreateSql, CatalogImportTimeouts.Audit, cancellationToken);
    }

    /// <summary>Starts the print <c>COPY</c>; the returned sink writes one row per streamed print.</summary>
    public static async Task<CatalogStagingPrintSink> BeginPrintsAsync(NpgsqlConnection connection, CancellationToken cancellationToken)
    {
        var importer = await connection.BeginBinaryImportAsync(
            $"COPY {Prints} (source_ordinal, {PrintColumns}) FROM STDIN (FORMAT BINARY)",
            cancellationToken);
        importer.Timeout = CatalogImportTimeouts.Bulk;
        return new CatalogStagingPrintSink(importer);
    }

    /// <summary>
    /// Indexes staged prints by id and removes every occurrence of a repeated id except the
    /// last (design Decision 10), so each print id is upserted once.
    /// </summary>
    public static async Task DeduplicatePrintsAsync(NpgsqlConnection connection, bool hasDuplicates, CancellationToken cancellationToken)
    {
        await ExecuteAsync(connection, $"CREATE INDEX ON {Prints} (id, source_ordinal)", CatalogImportTimeouts.Bulk, cancellationToken);
        if (hasDuplicates)
        {
            await ExecuteAsync(
                connection,
                $"""
                DELETE FROM {Prints} AS earlier
                USING {Prints} AS later
                WHERE later.id = earlier.id AND later.source_ordinal > earlier.source_ordinal
                """,
                CatalogImportTimeouts.Bulk,
                cancellationToken);
        }

        await ExecuteAsync(connection, $"ANALYZE {Prints}", CatalogImportTimeouts.Bulk, cancellationToken);
    }

    /// <summary>
    /// Stages the in-memory pass outputs: each print whose normalized variation root differs
    /// from its streamed one, each Oracle concept's featured print and counts, and the
    /// resolved sets.
    /// </summary>
    public static async Task WritePlanAsync(
        NpgsqlConnection connection,
        IReadOnlyList<CompactCatalogPrint> prints,
        CatalogFinalizePlan plan,
        CatalogResolvedSets sets,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(prints);
        ArgumentNullException.ThrowIfNull(plan);
        ArgumentNullException.ThrowIfNull(sets);

        await using (var roots = await BeginAsync(connection, $"COPY {Roots} (id, root_id) FROM STDIN (FORMAT BINARY)", cancellationToken))
        {
            foreach (var print in prints)
            {
                var root = plan.VariationRoots[print.Id];
                if (root != StreamedRoot(print))
                {
                    await roots.StartRowAsync(cancellationToken);
                    await roots.WriteAsync(print.Id, NpgsqlDbType.Uuid, cancellationToken);
                    await roots.WriteAsync(root, NpgsqlDbType.Uuid, cancellationToken);
                }
            }

            await roots.CompleteAsync(cancellationToken);
        }

        await using (var oracles = await BeginAsync(
            connection,
            $"COPY {Oracles} (id, featured_print_id, print_count, standard_family_print_count) FROM STDIN (FORMAT BINARY)",
            cancellationToken))
        {
            foreach (var oracle in plan.Oracles)
            {
                await oracles.StartRowAsync(cancellationToken);
                await oracles.WriteAsync(oracle.OracleCardId, NpgsqlDbType.Uuid, cancellationToken);
                await oracles.WriteAsync(oracle.FeaturedPrintId, NpgsqlDbType.Uuid, cancellationToken);
                await oracles.WriteAsync(oracle.PrintCount, NpgsqlDbType.Integer, cancellationToken);
                await oracles.WriteAsync(oracle.StandardFamilyPrintCount, NpgsqlDbType.Integer, cancellationToken);
            }

            await oracles.CompleteAsync(cancellationToken);
        }

        await using (var setRows = await BeginAsync(connection, $"COPY {Sets} ({SetColumns}) FROM STDIN (FORMAT BINARY)", cancellationToken))
        {
            foreach (var set in sets.Rows)
            {
                await setRows.StartRowAsync(cancellationToken);
                await WriteNullableAsync(setRows, set.Code, NpgsqlDbType.Text, cancellationToken);
                await WriteNullableAsync(setRows, set.ScryfallId, NpgsqlDbType.Uuid, cancellationToken);
                await WriteNullableAsync(setRows, set.Name, NpgsqlDbType.Text, cancellationToken);
                await WriteNullableAsync(setRows, set.SetType, NpgsqlDbType.Text, cancellationToken);
                await WriteNullableAsync(setRows, set.ReleasedAt, NpgsqlDbType.Date, cancellationToken);
                await WriteNullableAsync(setRows, set.ParentSetCode, NpgsqlDbType.Text, cancellationToken);
                await WriteNullableAsync(setRows, set.IconSvgUri, NpgsqlDbType.Text, cancellationToken);
                await WriteNullableAsync(setRows, set.SearchUri, NpgsqlDbType.Text, cancellationToken);
                await WriteNullableAsync(setRows, set.CardCount, NpgsqlDbType.Integer, cancellationToken);
                await setRows.WriteAsync(set.Digital, NpgsqlDbType.Boolean, cancellationToken);
                await WriteNullableAsync(setRows, set.StandardReleaseRootCode, NpgsqlDbType.Text, cancellationToken);
                await setRows.WriteAsync(set.IsMainlineStandardRelease, NpgsqlDbType.Boolean, cancellationToken);
                await setRows.WriteAsync(set.IsStandardReleaseMember, NpgsqlDbType.Boolean, cancellationToken);
            }

            await setRows.CompleteAsync(cancellationToken);
        }
    }

    /// <summary>Discards the staging tables. Runs whatever the outcome, on an uncancelled token.</summary>
    public static Task DropAsync(NpgsqlConnection connection)
    {
        return ExecuteAsync(connection, $"DROP TABLE IF EXISTS {Prints}, {Roots}, {Oracles}, {Sets}", CatalogImportTimeouts.Audit, CancellationToken.None);
    }

    /// <summary>Whether this session holds staging tables, for tests that prove a discard.</summary>
    public static async Task<bool> ExistsAsync(NpgsqlConnection connection, CancellationToken cancellationToken)
    {
        await using var command = new NpgsqlCommand("SELECT pg_catalog.to_regclass('pg_temp.catalog_stage_prints') IS NOT NULL", connection);
        return (bool)(await command.ExecuteScalarAsync(cancellationToken))!;
    }

    /// <summary>The variation root a print streamed with (Phoenix <c>variation_root_print_id/1</c>).</summary>
    private static Guid StreamedRoot(CompactCatalogPrint print) =>
        print.IsVariation ? print.VariationOfPrintId ?? print.Id : print.Id;

    private static async Task<NpgsqlBinaryImporter> BeginAsync(NpgsqlConnection connection, string copy, CancellationToken cancellationToken)
    {
        var importer = await connection.BeginBinaryImportAsync(copy, cancellationToken);
        importer.Timeout = CatalogImportTimeouts.Bulk;
        return importer;
    }

    internal static async Task WriteNullableAsync<T>(NpgsqlBinaryImporter importer, T? value, NpgsqlDbType type, CancellationToken cancellationToken)
        where T : class
    {
        if (value is null)
        {
            await importer.WriteNullAsync(cancellationToken);
        }
        else
        {
            await importer.WriteAsync(value, type, cancellationToken);
        }
    }

    internal static async Task WriteNullableAsync<T>(NpgsqlBinaryImporter importer, T? value, NpgsqlDbType type, CancellationToken cancellationToken)
        where T : struct
    {
        if (value is { } present)
        {
            await importer.WriteAsync(present, type, cancellationToken);
        }
        else
        {
            await importer.WriteNullAsync(cancellationToken);
        }
    }

    private static async Task ExecuteAsync(NpgsqlConnection connection, string sql, TimeSpan timeout, CancellationToken cancellationToken)
    {
        await using var command = new NpgsqlCommand(sql, connection) { CommandTimeout = CatalogImportTimeouts.Seconds(timeout) };
        await command.ExecuteNonQueryAsync(cancellationToken);
    }
}

/// <summary>
/// Binary-copies each streamed print into <c>catalog_stage_prints</c> with its source
/// ordinal, the payload in Phoenix's stored form (<see cref="PhoenixPayloadJson"/>).
/// </summary>
internal sealed class CatalogStagingPrintSink(NpgsqlBinaryImporter importer) : ICatalogPrintSink, IAsyncDisposable
{
    private bool _completed;

    public async ValueTask WriteAsync(NormalizedCatalogPrint row, int sourceOrdinal, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(row);

        await importer.StartRowAsync(cancellationToken);
        await importer.WriteAsync(sourceOrdinal, NpgsqlDbType.Integer, cancellationToken);
        await importer.WriteAsync(row.Id, NpgsqlDbType.Uuid, cancellationToken);
        await importer.WriteAsync(row.OracleCardId, NpgsqlDbType.Uuid, cancellationToken);
        await importer.WriteAsync(row.Game, NpgsqlDbType.Text, cancellationToken);
        await importer.WriteAsync(row.Provider, NpgsqlDbType.Text, cancellationToken);
        await importer.WriteAsync(row.Name, NpgsqlDbType.Text, cancellationToken);
        await importer.WriteAsync(row.FaceNames.ToArray(), NpgsqlDbType.Array | NpgsqlDbType.Text, cancellationToken);
        await importer.WriteAsync(row.SetCode, NpgsqlDbType.Text, cancellationToken);
        await importer.WriteAsync(row.SetName, NpgsqlDbType.Text, cancellationToken);
        await importer.WriteAsync(row.CollectorNumber, NpgsqlDbType.Text, cancellationToken);
        await CatalogImportStaging.WriteNullableAsync(importer, row.ReleasedAt, NpgsqlDbType.Date, cancellationToken);
        await CatalogImportStaging.WriteNullableAsync(importer, row.SetType, NpgsqlDbType.Text, cancellationToken);
        await CatalogImportStaging.WriteNullableAsync(importer, row.Layout, NpgsqlDbType.Text, cancellationToken);
        await CatalogImportStaging.WriteNullableAsync(importer, row.Rarity, NpgsqlDbType.Text, cancellationToken);
        await CatalogImportStaging.WriteNullableAsync(importer, row.PriceUsd, NpgsqlDbType.Numeric, cancellationToken);
        await CatalogImportStaging.WriteNullableAsync(importer, row.PriceUsdFoil, NpgsqlDbType.Numeric, cancellationToken);
        await CatalogImportStaging.WriteNullableAsync(importer, row.PriceUsdEtched, NpgsqlDbType.Numeric, cancellationToken);
        await CatalogImportStaging.WriteNullableAsync(importer, row.PriceEur, NpgsqlDbType.Numeric, cancellationToken);
        await CatalogImportStaging.WriteNullableAsync(importer, row.PriceEurFoil, NpgsqlDbType.Numeric, cancellationToken);
        await CatalogImportStaging.WriteNullableAsync(importer, row.PriceTix, NpgsqlDbType.Numeric, cancellationToken);
        await importer.WriteAsync(row.IsNonfoilAvailable, NpgsqlDbType.Boolean, cancellationToken);
        await importer.WriteAsync(row.IsFoilAvailable, NpgsqlDbType.Boolean, cancellationToken);
        await importer.WriteAsync(row.IsEtchedAvailable, NpgsqlDbType.Boolean, cancellationToken);
        await CatalogImportStaging.WriteNullableAsync(importer, row.ScryfallUri, NpgsqlDbType.Text, cancellationToken);
        await CatalogImportStaging.WriteNullableAsync(importer, row.ImageUri, NpgsqlDbType.Text, cancellationToken);
        await importer.WriteAsync(row.SearchText, NpgsqlDbType.Text, cancellationToken);
        await CatalogImportStaging.WriteNullableAsync(importer, row.ParentSetCode, NpgsqlDbType.Text, cancellationToken);
        await CatalogImportStaging.WriteNullableAsync(importer, row.IconSvgUri, NpgsqlDbType.Text, cancellationToken);
        await CatalogImportStaging.WriteNullableAsync(importer, row.StandardReleaseRootCode, NpgsqlDbType.Text, cancellationToken);
        await importer.WriteAsync(row.IsStandardFamilyPrint, NpgsqlDbType.Boolean, cancellationToken);
        await importer.WriteAsync(row.IsVariation, NpgsqlDbType.Boolean, cancellationToken);
        await CatalogImportStaging.WriteNullableAsync(importer, row.VariationOfPrintId, NpgsqlDbType.Uuid, cancellationToken);
        await importer.WriteAsync(row.VariationRootPrintId, NpgsqlDbType.Uuid, cancellationToken);
        await importer.WriteAsync(
            Encoding.UTF8.GetString(PhoenixPayloadJson.Canonicalize(row.Payload).Span),
            NpgsqlDbType.Jsonb,
            cancellationToken);
    }

    /// <summary>Commits the copied rows to the staging table.</summary>
    public async Task CompleteAsync(CancellationToken cancellationToken)
    {
        await importer.CompleteAsync(cancellationToken);
        _completed = true;
        await importer.DisposeAsync();
    }

    public async ValueTask DisposeAsync()
    {
        if (!_completed)
        {
            // Disposing an uncompleted importer cancels the COPY; nothing is staged.
            await importer.DisposeAsync();
        }
    }
}
