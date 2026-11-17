using Npgsql;
using NpgsqlTypes;

namespace Grimoire.Server.Infrastructure.Persistence.LegacyCatalog;

public sealed class LegacyCatalogShapeProbe(
    ILegacyCatalogConnectionProvider connectionProvider) : ILegacyCatalogShapeProbe
{
    private const string TablesSql = """
        SELECT namespace.nspname,
               table_class.relname
        FROM pg_catalog.pg_class AS table_class
        JOIN pg_catalog.pg_namespace AS namespace
          ON namespace.oid = table_class.relnamespace
        WHERE namespace.nspname = 'public'
          AND table_class.relkind IN ('r', 'p')
          AND table_class.relname = ANY (@tables)
        ORDER BY table_class.relname
        """;

    private const string ColumnsSql = """
        SELECT namespace.nspname,
               table_class.relname,
               attribute.attname,
               pg_catalog.format_type(attribute.atttypid, attribute.atttypmod),
               NOT attribute.attnotnull
        FROM pg_catalog.pg_attribute AS attribute
        JOIN pg_catalog.pg_class AS table_class
          ON table_class.oid = attribute.attrelid
        JOIN pg_catalog.pg_namespace AS namespace
          ON namespace.oid = table_class.relnamespace
        WHERE namespace.nspname = 'public'
          AND table_class.relname = ANY (@tables)
          AND attribute.attnum > 0
          AND NOT attribute.attisdropped
        ORDER BY table_class.relname, attribute.attnum
        """;

    private const string IndexesSql = """
        SELECT namespace.nspname,
               table_class.relname,
               access_method.amname,
               ARRAY(
                   SELECT attribute.attname::text
                   FROM unnest(index_definition.indkey::smallint[])
                        WITH ORDINALITY AS key_column(attnum, position)
                   JOIN pg_catalog.pg_attribute AS attribute
                     ON attribute.attrelid = table_class.oid
                    AND attribute.attnum = key_column.attnum
                   WHERE key_column.position <= index_definition.indnkeyatts
                   ORDER BY key_column.position
               ),
               ARRAY(
                   SELECT operator_class.opcname::text
                   FROM unnest(index_definition.indclass::oid[])
                        WITH ORDINALITY AS key_operator(opclassid, position)
                   JOIN pg_catalog.pg_opclass AS operator_class
                     ON operator_class.oid = key_operator.opclassid
                   WHERE key_operator.position <= index_definition.indnkeyatts
                   ORDER BY key_operator.position
               ),
               index_definition.indisprimary,
               index_definition.indisunique,
               index_definition.indisvalid,
               index_definition.indisready,
               index_definition.indislive
        FROM pg_catalog.pg_index AS index_definition
        JOIN pg_catalog.pg_class AS table_class
          ON table_class.oid = index_definition.indrelid
        JOIN pg_catalog.pg_namespace AS namespace
          ON namespace.oid = table_class.relnamespace
        JOIN pg_catalog.pg_class AS index_class
          ON index_class.oid = index_definition.indexrelid
        JOIN pg_catalog.pg_am AS access_method
          ON access_method.oid = index_class.relam
        WHERE namespace.nspname = 'public'
          AND table_class.relname = ANY (@tables)
          AND index_definition.indexprs IS NULL
          AND index_definition.indpred IS NULL
        ORDER BY table_class.relname, index_class.relname
        """;

    private const string ForeignKeysSql = """
        SELECT child_namespace.nspname,
               child_table.relname,
               ARRAY(
                   SELECT attribute.attname::text
                   FROM unnest(constraint_definition.conkey::smallint[])
                        WITH ORDINALITY AS key_column(attnum, position)
                   JOIN pg_catalog.pg_attribute AS attribute
                     ON attribute.attrelid = child_table.oid
                    AND attribute.attnum = key_column.attnum
                   ORDER BY key_column.position
               ),
               parent_namespace.nspname,
               parent_table.relname,
               ARRAY(
                   SELECT attribute.attname::text
                   FROM unnest(constraint_definition.confkey::smallint[])
                        WITH ORDINALITY AS key_column(attnum, position)
                   JOIN pg_catalog.pg_attribute AS attribute
                     ON attribute.attrelid = parent_table.oid
                    AND attribute.attnum = key_column.attnum
                   ORDER BY key_column.position
               ),
               constraint_definition.confdeltype
        FROM pg_catalog.pg_constraint AS constraint_definition
        JOIN pg_catalog.pg_class AS child_table
          ON child_table.oid = constraint_definition.conrelid
        JOIN pg_catalog.pg_namespace AS child_namespace
          ON child_namespace.oid = child_table.relnamespace
        JOIN pg_catalog.pg_class AS parent_table
          ON parent_table.oid = constraint_definition.confrelid
        JOIN pg_catalog.pg_namespace AS parent_namespace
          ON parent_namespace.oid = parent_table.relnamespace
        WHERE child_namespace.nspname = 'public'
          AND constraint_definition.contype = 'f'
          AND child_table.relname = ANY (@tables)
        ORDER BY child_table.relname, constraint_definition.conname
        """;

    private const string ExtensionsSql = """
        SELECT extension.extname,
               namespace.nspname
        FROM pg_catalog.pg_extension AS extension
        JOIN pg_catalog.pg_namespace AS namespace
          ON namespace.oid = extension.extnamespace
        WHERE extension.extname = ANY (@extensions)
        ORDER BY extension.extname
        """;

    // Every object resolves by name through pg_catalog joins (pg_class, pg_proc and
    // pg_namespace), never through to_regclass or to_regprocedure. Those cast functions
    // raise 42501 "permission denied for schema" when the reader lacks USAGE on the
    // schema, which the catch-all would misreport as a connection failure. Catalog joins
    // need no schema privilege, so a missing USAGE grant, like any other missing grant,
    // reads as false and classifies as `privilege`. Names are matched exactly by schema,
    // so the session's search_path cannot change what resolves.
    private const string FunctionMatchSql = """
        FROM pg_catalog.pg_proc AS routine
        JOIN pg_catalog.pg_namespace AS routine_namespace
          ON routine_namespace.oid = routine.pronamespace
        WHERE routine_namespace.nspname = required.schema_name
          AND routine.proname = required.function_name
          AND pg_catalog.oidvectortypes(routine.proargtypes)
              = pg_catalog.array_to_string(
                    pg_catalog.string_to_array(required.arguments, ','), ', ')
        """;

    private const string RequiredFunctionsSql = """
        unnest(@functionSchemas, @functionNames, @functionArguments)
            AS required(schema_name, function_name, arguments)
        """;

    private const string PrivilegesSql = $"""
        SELECT 'table',
               required.schema_name || '.' || required.table_name,
               COALESCE(
                   (SELECT pg_catalog.has_table_privilege(relation.oid, 'SELECT')
                    FROM pg_catalog.pg_class AS relation
                    JOIN pg_catalog.pg_namespace AS relation_namespace
                      ON relation_namespace.oid = relation.relnamespace
                    WHERE relation_namespace.nspname = required.schema_name
                      AND relation.relname = required.table_name),
                   false)
        FROM unnest(@tableSchemas, @tableNames) AS required(schema_name, table_name)
        UNION ALL
        SELECT 'schema',
               required.schema_name,
               COALESCE(
                   (SELECT pg_catalog.has_schema_privilege(namespace.oid, 'USAGE')
                    FROM pg_catalog.pg_namespace AS namespace
                    WHERE namespace.nspname = required.schema_name),
                   false)
        FROM unnest(@schemas) AS required(schema_name)
        UNION ALL
        SELECT 'function',
               required.schema_name || '.' || required.function_name
                   || '(' || required.arguments || ')',
               COALESCE(
                   (SELECT pg_catalog.has_function_privilege(routine.oid, 'EXECUTE')
                    {FunctionMatchSql}),
                   false)
        FROM {RequiredFunctionsSql}
        """;

    private const string FunctionsResolveSql = $"""
        SELECT count(*)
        FROM {RequiredFunctionsSql}
        WHERE NOT EXISTS (SELECT 1 {FunctionMatchSql})
        """;

    public async Task<LegacyCatalogShapeResult> InspectAsync(
        CancellationToken cancellationToken)
    {
        var manifest = LegacyCatalogShape.Manifest;

        if (!connectionProvider.IsConfigured)
        {
            return Result(
                LegacyCatalogShapeState.Absent,
                "legacy_catalog_not_configured",
                "connection",
                null);
        }

        try
        {
            await using var connection = await connectionProvider
                .GetRequiredDataSource()
                .OpenConnectionAsync(cancellationToken);
            await VerifyReadOnlySessionAsync(connection, cancellationToken);

            var tableNames = manifest.TableNames.Order(StringComparer.Ordinal).ToArray();
            var actualTables = await ReadTablesAsync(connection, tableNames, cancellationToken);
            if (actualTables.Count == 0)
            {
                return Result(
                    LegacyCatalogShapeState.Absent,
                    "required_table_absent",
                    "table",
                    null);
            }

            if (!manifest.QualifiedTableNames.SetEquals(actualTables))
            {
                return Result(
                    LegacyCatalogShapeState.Incompatible,
                    "required_table_incompatible",
                    "table",
                    null);
            }

            var columns = await ReadColumnsAsync(connection, tableNames, cancellationToken);
            var indexes = await ReadIndexesAsync(connection, tableNames, cancellationToken);
            var foreignKeys = await ReadForeignKeysAsync(connection, tableNames, cancellationToken);
            var extensions = await ReadExtensionsAsync(connection, manifest, cancellationToken);
            var observedFingerprint = ComputeObservedFingerprint(
                manifest,
                columns,
                indexes,
                foreignKeys,
                extensions);

            if (!ColumnsMatch(manifest.Columns, columns))
            {
                return Result(
                    LegacyCatalogShapeState.Incompatible,
                    "required_column_incompatible",
                    "column",
                    observedFingerprint);
            }

            if (!PrimaryKeysMatch(manifest.PrimaryKeys, indexes))
            {
                return Result(
                    LegacyCatalogShapeState.Incompatible,
                    "required_primary_key_incompatible",
                    "primary_key",
                    observedFingerprint);
            }

            if (!IndexesMatch(manifest.Indexes, indexes))
            {
                return Result(
                    LegacyCatalogShapeState.Incompatible,
                    "required_index_incompatible",
                    "index",
                    observedFingerprint);
            }

            if (!ForeignKeysMatch(manifest.ForeignKeys, foreignKeys))
            {
                return Result(
                    LegacyCatalogShapeState.Incompatible,
                    "required_foreign_key_incompatible",
                    "foreign_key",
                    observedFingerprint);
            }

            // Extensions come before privileges: a function signature resolves only once
            // its extension is installed in the expected schema.
            if (!ExtensionsMatch(manifest.Extensions, extensions))
            {
                return Result(
                    LegacyCatalogShapeState.Incompatible,
                    "required_extension_incompatible",
                    "extension",
                    observedFingerprint);
            }

            if (!await FunctionsResolveAsync(connection, manifest, cancellationToken))
            {
                return Result(
                    LegacyCatalogShapeState.Incompatible,
                    "required_extension_function_absent",
                    "extension",
                    observedFingerprint);
            }

            if (!await PrivilegesGrantedAsync(connection, manifest, cancellationToken))
            {
                return Result(
                    LegacyCatalogShapeState.Incompatible,
                    "required_privilege_missing",
                    "privilege",
                    observedFingerprint);
            }

            return Result(
                LegacyCatalogShapeState.Compatible,
                "required_shape_compatible",
                null,
                manifest.Fingerprint);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception)
        {
            return Result(
                LegacyCatalogShapeState.Incompatible,
                "legacy_catalog_probe_failed",
                "connection",
                null);
        }
    }

    private LegacyCatalogShapeResult Result(
        LegacyCatalogShapeState state,
        string reason,
        string? objectClass,
        string? observedFingerprint)
    {
        return new LegacyCatalogShapeResult(
            state,
            reason,
            objectClass,
            LegacyCatalogShape.ManifestVersion,
            LegacyCatalogShape.ExpectedFingerprint,
            observedFingerprint,
            connectionProvider.ConnectionIdentityHash);
    }

    private static async Task VerifyReadOnlySessionAsync(
        NpgsqlConnection connection,
        CancellationToken cancellationToken)
    {
        await using var command = new NpgsqlCommand(
            "SHOW transaction_read_only",
            connection);
        var transactionReadOnly = (string?)await command.ExecuteScalarAsync(cancellationToken);

        if (!string.Equals(transactionReadOnly, "on", StringComparison.Ordinal))
        {
            throw new InvalidOperationException("The legacy catalog session is not read-only.");
        }
    }

    private static async Task<HashSet<string>> ReadTablesAsync(
        NpgsqlConnection connection,
        string[] tableNames,
        CancellationToken cancellationToken)
    {
        await using var command = CreateTableCommand(TablesSql, connection, tableNames);
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        var tables = new HashSet<string>(StringComparer.Ordinal);

        while (await reader.ReadAsync(cancellationToken))
        {
            tables.Add($"{reader.GetString(0)}.{reader.GetString(1)}");
        }

        return tables;
    }

    private static async Task<List<ActualColumn>> ReadColumnsAsync(
        NpgsqlConnection connection,
        string[] tableNames,
        CancellationToken cancellationToken)
    {
        await using var command = CreateTableCommand(ColumnsSql, connection, tableNames);
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        var columns = new List<ActualColumn>();

        while (await reader.ReadAsync(cancellationToken))
        {
            columns.Add(new ActualColumn(
                reader.GetString(0),
                reader.GetString(1),
                reader.GetString(2),
                reader.GetString(3),
                reader.GetBoolean(4)));
        }

        return columns;
    }

    private static async Task<List<ActualIndex>> ReadIndexesAsync(
        NpgsqlConnection connection,
        string[] tableNames,
        CancellationToken cancellationToken)
    {
        await using var command = CreateTableCommand(IndexesSql, connection, tableNames);
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        var indexes = new List<ActualIndex>();

        while (await reader.ReadAsync(cancellationToken))
        {
            indexes.Add(new ActualIndex(
                reader.GetString(0),
                reader.GetString(1),
                reader.GetString(2),
                reader.GetFieldValue<string[]>(3),
                reader.GetFieldValue<string[]>(4),
                reader.GetBoolean(5),
                reader.GetBoolean(6),
                reader.GetBoolean(7),
                reader.GetBoolean(8),
                reader.GetBoolean(9)));
        }

        return indexes;
    }

    private static async Task<List<ActualForeignKey>> ReadForeignKeysAsync(
        NpgsqlConnection connection,
        string[] tableNames,
        CancellationToken cancellationToken)
    {
        await using var command = CreateTableCommand(ForeignKeysSql, connection, tableNames);
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        var foreignKeys = new List<ActualForeignKey>();

        while (await reader.ReadAsync(cancellationToken))
        {
            foreignKeys.Add(new ActualForeignKey(
                reader.GetString(0),
                reader.GetString(1),
                reader.GetFieldValue<string[]>(2),
                reader.GetString(3),
                reader.GetString(4),
                reader.GetFieldValue<string[]>(5),
                NormalizeDeleteAction(reader.GetChar(6))));
        }

        return foreignKeys;
    }

    private static async Task<List<ActualExtension>> ReadExtensionsAsync(
        NpgsqlConnection connection,
        LegacyCatalogShapeManifest manifest,
        CancellationToken cancellationToken)
    {
        await using var command = new NpgsqlCommand(ExtensionsSql, connection);
        AddTextArray(
            command,
            "extensions",
            manifest.Extensions.Select(static extension => extension.Name));
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        var extensions = new List<ActualExtension>();

        while (await reader.ReadAsync(cancellationToken))
        {
            extensions.Add(new ActualExtension(reader.GetString(0), reader.GetString(1)));
        }

        return extensions;
    }

    private static async Task<bool> FunctionsResolveAsync(
        NpgsqlConnection connection,
        LegacyCatalogShapeManifest manifest,
        CancellationToken cancellationToken)
    {
        await using var command = new NpgsqlCommand(FunctionsResolveSql, connection);
        AddFunctionArrays(command, manifest);
        var unresolved = (long)(await command.ExecuteScalarAsync(cancellationToken) ?? 1L);

        return unresolved == 0;
    }

    private static void AddFunctionArrays(
        NpgsqlCommand command,
        LegacyCatalogShapeManifest manifest)
    {
        AddTextArray(
            command,
            "functionSchemas",
            manifest.Functions.Select(static function => function.Schema));
        AddTextArray(
            command,
            "functionNames",
            manifest.Functions.Select(static function => function.Name));
        AddTextArray(
            command,
            "functionArguments",
            manifest.Functions.Select(static function => function.Arguments));
    }

    private static async Task<bool> PrivilegesGrantedAsync(
        NpgsqlConnection connection,
        LegacyCatalogShapeManifest manifest,
        CancellationToken cancellationToken)
    {
        var tables = manifest.Columns
            .Select(static column => (column.Schema, column.Table))
            .Distinct()
            .Order()
            .ToArray();

        await using var command = new NpgsqlCommand(PrivilegesSql, connection);
        AddTextArray(command, "tableSchemas", tables.Select(static table => table.Schema));
        AddTextArray(command, "tableNames", tables.Select(static table => table.Table));
        AddTextArray(command, "schemas", manifest.SchemaNames.Order(StringComparer.Ordinal));
        AddFunctionArrays(command, manifest);
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        var checkedCount = 0;
        var granted = true;

        while (await reader.ReadAsync(cancellationToken))
        {
            checkedCount++;
            granted &= reader.GetBoolean(2);
        }

        var expectedCount = tables.Length + manifest.SchemaNames.Count + manifest.Functions.Count;
        return granted && checkedCount == expectedCount;
    }

    private static void AddTextArray(
        NpgsqlCommand command,
        string name,
        IEnumerable<string> values)
    {
        command.Parameters.AddWithValue(
            name,
            NpgsqlDbType.Array | NpgsqlDbType.Text,
            values.ToArray());
    }

    private static bool ExtensionsMatch(
        IEnumerable<ExtensionExpectation> expected,
        IReadOnlyCollection<ActualExtension> actual)
    {
        return expected.All(expectation => actual.Any(extension =>
            extension.Name.Equals(expectation.Name, StringComparison.Ordinal) &&
            extension.Schema.Equals(expectation.Schema, StringComparison.Ordinal)));
    }

    private static NpgsqlCommand CreateTableCommand(
        string commandText,
        NpgsqlConnection connection,
        string[] tableNames)
    {
        var command = new NpgsqlCommand(commandText, connection);
        command.Parameters.AddWithValue(
            "tables",
            NpgsqlDbType.Array | NpgsqlDbType.Text,
            tableNames);
        return command;
    }

    private static bool ColumnsMatch(
        IEnumerable<ColumnExpectation> expected,
        IEnumerable<ActualColumn> actual)
    {
        var actualByName = actual.ToDictionary(
            static column => (column.Schema, column.Table, column.Name));

        return expected.All(expectation =>
            actualByName.TryGetValue(
                (expectation.Schema, expectation.Table, expectation.Name),
                out var column) &&
            column.StoreType.Equals(expectation.StoreType, StringComparison.Ordinal) &&
            column.Nullable == expectation.Nullable);
    }

    private static bool PrimaryKeysMatch(
        IEnumerable<KeyExpectation> expected,
        IEnumerable<ActualIndex> actual)
    {
        return expected.All(expectation => actual.Any(index =>
            index.Primary &&
            index.Unique &&
            index.Valid &&
            index.Ready &&
            index.Live &&
            index.Schema.Equals(expectation.Schema, StringComparison.Ordinal) &&
            index.Table.Equals(expectation.Table, StringComparison.Ordinal) &&
            index.Columns.SequenceEqual(expectation.Columns, StringComparer.Ordinal)));
    }

    private static bool IndexesMatch(
        IEnumerable<IndexExpectation> expected,
        IEnumerable<ActualIndex> actual)
    {
        return expected.All(expectation => actual.Any(index =>
            !index.Primary &&
            index.Schema.Equals(expectation.Schema, StringComparison.Ordinal) &&
            index.Table.Equals(expectation.Table, StringComparison.Ordinal) &&
            index.Method.Equals(expectation.Method, StringComparison.Ordinal) &&
            index.Columns.SequenceEqual(expectation.Columns, StringComparer.Ordinal) &&
            index.Unique == expectation.Unique &&
            index.Valid == expectation.Valid &&
            index.Ready == expectation.Ready &&
            index.Live == expectation.Live &&
            (expectation.OperatorClasses.Count == 0 ||
             index.OperatorClasses.SequenceEqual(
                 expectation.OperatorClasses,
                 StringComparer.Ordinal))));
    }

    private static bool ForeignKeysMatch(
        IEnumerable<ForeignKeyExpectation> expected,
        IEnumerable<ActualForeignKey> actual)
    {
        return expected.All(expectation => actual.Any(foreignKey =>
            foreignKey.Schema.Equals(expectation.Schema, StringComparison.Ordinal) &&
            foreignKey.Table.Equals(expectation.Table, StringComparison.Ordinal) &&
            foreignKey.Columns.SequenceEqual(expectation.Columns, StringComparer.Ordinal) &&
            foreignKey.PrincipalTable.Equals(
                expectation.PrincipalTable,
                StringComparison.Ordinal) &&
            foreignKey.PrincipalSchema.Equals(
                expectation.PrincipalSchema,
                StringComparison.Ordinal) &&
            foreignKey.PrincipalColumns.SequenceEqual(
                expectation.PrincipalColumns,
                StringComparer.Ordinal) &&
            foreignKey.OnDelete.Equals(expectation.OnDelete, StringComparison.Ordinal)));
    }

    private static string ComputeObservedFingerprint(
        LegacyCatalogShapeManifest manifest,
        IEnumerable<ActualColumn> columns,
        IEnumerable<ActualIndex> indexes,
        IEnumerable<ActualForeignKey> foreignKeys,
        IEnumerable<ActualExtension> extensions)
    {
        var lines = new List<string>();
        var expectedColumns = manifest.Columns
            .Select(static column => (column.Schema, column.Table, column.Name))
            .ToHashSet();

        lines.AddRange(columns
            .Where(column => expectedColumns.Contains((column.Schema, column.Table, column.Name)))
            .Select(column => string.Join(
                '|',
                "column",
                column.Schema,
                column.Table,
                column.Name,
                column.StoreType,
                column.Nullable ? "nullable" : "not-null")));

        foreach (var key in manifest.PrimaryKeys)
        {
            lines.AddRange(indexes
                .Where(index =>
                    index.Primary &&
                    index.Schema.Equals(key.Schema, StringComparison.Ordinal) &&
                    index.Table.Equals(key.Table, StringComparison.Ordinal))
                .Select(index => string.Join(
                    '|',
                    "primary-key",
                    index.Schema,
                    index.Table,
                    string.Join(',', index.Columns),
                    index.Unique ? "unique" : "non-unique",
                    index.Valid ? "valid" : "invalid",
                    index.Ready ? "ready" : "not-ready",
                    index.Live ? "live" : "not-live")));
        }

        foreach (var expectedIndex in manifest.Indexes)
        {
            lines.AddRange(indexes
                .Where(index =>
                    !index.Primary &&
                    index.Schema.Equals(expectedIndex.Schema, StringComparison.Ordinal) &&
                    index.Table.Equals(expectedIndex.Table, StringComparison.Ordinal) &&
                    index.Columns.SequenceEqual(expectedIndex.Columns, StringComparer.Ordinal))
                .Select(index => string.Join(
                    '|',
                    "index",
                    index.Schema,
                    index.Table,
                    index.Method,
                    string.Join(',', index.Columns),
                    expectedIndex.OperatorClasses.Count == 0
                        ? string.Empty
                        : string.Join(',', index.OperatorClasses),
                    index.Unique ? "unique" : "non-unique",
                    index.Valid ? "valid" : "invalid",
                    index.Ready ? "ready" : "not-ready",
                    index.Live ? "live" : "not-live")));
        }

        foreach (var expectedForeignKey in manifest.ForeignKeys)
        {
            lines.AddRange(foreignKeys
                .Where(foreignKey =>
                    foreignKey.Schema.Equals(
                        expectedForeignKey.Schema,
                        StringComparison.Ordinal) &&
                    foreignKey.Table.Equals(expectedForeignKey.Table, StringComparison.Ordinal) &&
                    foreignKey.Columns.SequenceEqual(
                        expectedForeignKey.Columns,
                        StringComparer.Ordinal))
                .Select(foreignKey => string.Join(
                    '|',
                    "foreign-key",
                    foreignKey.Schema,
                    foreignKey.Table,
                    string.Join(',', foreignKey.Columns),
                    foreignKey.PrincipalSchema,
                    foreignKey.PrincipalTable,
                    string.Join(',', foreignKey.PrincipalColumns),
                    foreignKey.OnDelete)));
        }

        lines.AddRange(extensions.Select(static extension =>
            LegacyCatalogShapeManifest.ExtensionLine(extension.Name, extension.Schema)));

        return LegacyCatalogShapeManifest.ComputeFingerprint(lines);
    }

    private static string NormalizeDeleteAction(char deleteAction)
    {
        return deleteAction switch
        {
            'a' => "no_action",
            'r' => "restrict",
            'c' => "cascade",
            'n' => "set_null",
            'd' => "set_default",
            _ => "unknown"
        };
    }

    private sealed record ActualColumn(
        string Schema,
        string Table,
        string Name,
        string StoreType,
        bool Nullable);

    private sealed record ActualIndex(
        string Schema,
        string Table,
        string Method,
        IReadOnlyList<string> Columns,
        IReadOnlyList<string> OperatorClasses,
        bool Primary,
        bool Unique,
        bool Valid,
        bool Ready,
        bool Live);

    private sealed record ActualExtension(
        string Name,
        string Schema);

    private sealed record ActualForeignKey(
        string Schema,
        string Table,
        IReadOnlyList<string> Columns,
        string PrincipalSchema,
        string PrincipalTable,
        IReadOnlyList<string> PrincipalColumns,
        string OnDelete);
}
