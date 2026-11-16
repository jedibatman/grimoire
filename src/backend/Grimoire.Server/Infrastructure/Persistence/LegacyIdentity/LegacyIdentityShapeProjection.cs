using Npgsql;
using NpgsqlTypes;

namespace Grimoire.Server.Infrastructure.Persistence.LegacyIdentity;

/// <summary>
/// Reads the Decision 4 projection of the adopted identity tables from
/// <c>pg_catalog</c> only: no row data and no Ecto ledger. Each statement is a single
/// <c>SELECT</c> that passes <see cref="ReadOnlyCommandPolicy"/>. Every relation with
/// a manifest table's qualified name is projected whatever its kind, every index
/// (partial and expression indexes included), every constraint the table owns (so
/// foreign keys are outgoing only), and non-internal triggers, rules, and policies.
/// </summary>
internal static class LegacyIdentityShapeProjection
{
    internal const string RelationFilter = """
        namespace.nspname || '.' || relation.relname = ANY (@tables)
        """;

    internal const string ExtensionsSql = """
        SELECT extension_value.extname::text,
               namespace.nspname::text
        FROM pg_catalog.pg_extension AS extension_value
        JOIN pg_catalog.pg_namespace AS namespace
          ON namespace.oid = extension_value.extnamespace
        WHERE extension_value.extname = ANY (@extensions)
        """;

    internal const string TablesSql = $"""
        SELECT namespace.nspname::text,
               relation.relname::text,
               relation.relkind::text,
               relation.relpersistence::text,
               relation.relrowsecurity,
               relation.relforcerowsecurity
        FROM pg_catalog.pg_class AS relation
        JOIN pg_catalog.pg_namespace AS namespace
          ON namespace.oid = relation.relnamespace
        WHERE {RelationFilter}
        """;

    internal const string ColumnsSql = $"""
        SELECT namespace.nspname::text,
               relation.relname::text,
               attribute.attname::text,
               type_namespace.nspname::text,
               type_value.typname::text,
               attribute.atttypmod,
               attribute.attnotnull,
               pg_catalog.pg_get_expr(default_value.adbin, default_value.adrelid, true),
               collation_namespace.nspname::text,
               collation_value.collname::text,
               attribute.attidentity::text,
               attribute.attgenerated::text
        FROM pg_catalog.pg_attribute AS attribute
        JOIN pg_catalog.pg_class AS relation
          ON relation.oid = attribute.attrelid
        JOIN pg_catalog.pg_namespace AS namespace
          ON namespace.oid = relation.relnamespace
        JOIN pg_catalog.pg_type AS type_value
          ON type_value.oid = attribute.atttypid
        JOIN pg_catalog.pg_namespace AS type_namespace
          ON type_namespace.oid = type_value.typnamespace
        LEFT JOIN pg_catalog.pg_attrdef AS default_value
          ON default_value.adrelid = attribute.attrelid
         AND default_value.adnum = attribute.attnum
        LEFT JOIN pg_catalog.pg_collation AS collation_value
          ON collation_value.oid = attribute.attcollation
        LEFT JOIN pg_catalog.pg_namespace AS collation_namespace
          ON collation_namespace.oid = collation_value.collnamespace
        WHERE {RelationFilter}
          AND attribute.attnum > 0
          AND NOT attribute.attisdropped
        """;

    internal const string IndexesSql = $"""
        SELECT namespace.nspname::text,
               relation.relname::text,
               index_class.relname::text,
               access_method.amname::text,
               index_value.indisprimary,
               index_value.indisunique,
               index_value.indnullsnotdistinct,
               index_value.indisexclusion,
               index_value.indimmediate,
               index_value.indisvalid,
               ARRAY(
                   SELECT pg_catalog.pg_get_indexdef(index_value.indexrelid, key_position, true)
                   FROM pg_catalog.generate_series(1, index_value.indnkeyatts::integer) AS key_position
                   ORDER BY key_position
               ),
               ARRAY(
                   SELECT pg_catalog.pg_get_indexdef(index_value.indexrelid, key_position, true)
                   FROM pg_catalog.generate_series(
                       index_value.indnkeyatts::integer + 1,
                       index_value.indnatts::integer) AS key_position
                   ORDER BY key_position
               ),
               ARRAY(
                   SELECT operator_namespace.nspname::text || '.'
                          || operator_class.opcname::text
                   FROM pg_catalog.unnest(index_value.indclass::oid[])
                        WITH ORDINALITY AS key_class(class_oid, key_position)
                   JOIN pg_catalog.pg_opclass AS operator_class
                     ON operator_class.oid = key_class.class_oid
                   JOIN pg_catalog.pg_namespace AS operator_namespace
                     ON operator_namespace.oid = operator_class.opcnamespace
                   ORDER BY key_class.key_position
               ),
               ARRAY(
                   SELECT COALESCE(
                              collation_namespace.nspname::text || '.'
                                  || collation_value.collname::text,
                              '')
                   FROM pg_catalog.unnest(index_value.indcollation::oid[])
                        WITH ORDINALITY AS key_collation(collation_oid, key_position)
                   LEFT JOIN pg_catalog.pg_collation AS collation_value
                     ON collation_value.oid = key_collation.collation_oid
                   LEFT JOIN pg_catalog.pg_namespace AS collation_namespace
                     ON collation_namespace.oid = collation_value.collnamespace
                   ORDER BY key_collation.key_position
               ),
               ARRAY(
                   SELECT key_option.option_value::text
                   FROM pg_catalog.unnest(index_value.indoption::smallint[])
                        WITH ORDINALITY AS key_option(option_value, key_position)
                   ORDER BY key_option.key_position
               ),
               pg_catalog.pg_get_expr(index_value.indpred, index_value.indrelid, true)
        FROM pg_catalog.pg_index AS index_value
        JOIN pg_catalog.pg_class AS relation
          ON relation.oid = index_value.indrelid
        JOIN pg_catalog.pg_namespace AS namespace
          ON namespace.oid = relation.relnamespace
        JOIN pg_catalog.pg_class AS index_class
          ON index_class.oid = index_value.indexrelid
        JOIN pg_catalog.pg_am AS access_method
          ON access_method.oid = index_class.relam
        WHERE {RelationFilter}
        """;

    internal const string ConstraintsSql = $"""
        SELECT namespace.nspname::text,
               relation.relname::text,
               constraint_value.conname::text,
               constraint_value.contype::text,
               CASE WHEN constraint_value.contype <> 'f'
                    THEN pg_catalog.pg_get_constraintdef(constraint_value.oid, true)
               END,
               ARRAY(
                   SELECT attribute.attname::text
                   FROM pg_catalog.unnest(constraint_value.conkey)
                        WITH ORDINALITY AS key_column(attnum, key_position)
                   JOIN pg_catalog.pg_attribute AS attribute
                     ON attribute.attrelid = constraint_value.conrelid
                    AND attribute.attnum = key_column.attnum
                   ORDER BY key_column.key_position
               ),
               referenced_namespace.nspname::text,
               referenced_relation.relname::text,
               ARRAY(
                   SELECT attribute.attname::text
                   FROM pg_catalog.unnest(constraint_value.confkey)
                        WITH ORDINALITY AS key_column(attnum, key_position)
                   JOIN pg_catalog.pg_attribute AS attribute
                     ON attribute.attrelid = constraint_value.confrelid
                    AND attribute.attnum = key_column.attnum
                   ORDER BY key_column.key_position
               ),
               CASE WHEN constraint_value.contype = 'f' THEN constraint_value.confupdtype::text END,
               CASE WHEN constraint_value.contype = 'f' THEN constraint_value.confdeltype::text END,
               CASE WHEN constraint_value.contype = 'f' THEN constraint_value.confmatchtype::text END,
               constraint_value.condeferrable,
               constraint_value.condeferred,
               constraint_value.convalidated
        FROM pg_catalog.pg_constraint AS constraint_value
        JOIN pg_catalog.pg_class AS relation
          ON relation.oid = constraint_value.conrelid
        JOIN pg_catalog.pg_namespace AS namespace
          ON namespace.oid = relation.relnamespace
        LEFT JOIN pg_catalog.pg_class AS referenced_relation
          ON referenced_relation.oid = constraint_value.confrelid
        LEFT JOIN pg_catalog.pg_namespace AS referenced_namespace
          ON referenced_namespace.oid = referenced_relation.relnamespace
        WHERE {RelationFilter}
        """;

    internal const string TriggersSql = $"""
        SELECT namespace.nspname::text,
               relation.relname::text,
               trigger_value.tgname::text,
               pg_catalog.pg_get_triggerdef(trigger_value.oid, true),
               trigger_value.tgenabled::text
        FROM pg_catalog.pg_trigger AS trigger_value
        JOIN pg_catalog.pg_class AS relation
          ON relation.oid = trigger_value.tgrelid
        JOIN pg_catalog.pg_namespace AS namespace
          ON namespace.oid = relation.relnamespace
        WHERE {RelationFilter}
          AND NOT trigger_value.tgisinternal
        """;

    internal const string RulesSql = $"""
        SELECT namespace.nspname::text,
               relation.relname::text,
               rule_value.rulename::text,
               pg_catalog.pg_get_ruledef(rule_value.oid, true),
               rule_value.ev_enabled::text
        FROM pg_catalog.pg_rewrite AS rule_value
        JOIN pg_catalog.pg_class AS relation
          ON relation.oid = rule_value.ev_class
        JOIN pg_catalog.pg_namespace AS namespace
          ON namespace.oid = relation.relnamespace
        WHERE {RelationFilter}
        """;

    internal const string PoliciesSql = $"""
        SELECT namespace.nspname::text,
               relation.relname::text,
               policy_value.polname::text,
               policy_value.polcmd::text,
               policy_value.polpermissive,
               ARRAY(
                   SELECT CASE WHEN policy_role.role_oid = 0
                               THEN 'public'
                               ELSE pg_catalog.pg_get_userbyid(policy_role.role_oid)::text
                          END
                   FROM pg_catalog.unnest(policy_value.polroles) AS policy_role(role_oid)
                   ORDER BY 1
               ),
               pg_catalog.pg_get_expr(policy_value.polqual, policy_value.polrelid, true),
               pg_catalog.pg_get_expr(policy_value.polwithcheck, policy_value.polrelid, true)
        FROM pg_catalog.pg_policy AS policy_value
        JOIN pg_catalog.pg_class AS relation
          ON relation.oid = policy_value.polrelid
        JOIN pg_catalog.pg_namespace AS namespace
          ON namespace.oid = relation.relnamespace
        WHERE {RelationFilter}
        """;

    internal static IReadOnlyList<string> AllStatements { get; } =
    [
        ExtensionsSql,
        TablesSql,
        ColumnsSql,
        IndexesSql,
        ConstraintsSql,
        TriggersSql,
        RulesSql,
        PoliciesSql
    ];

    public static async Task<LegacyIdentityShapeSnapshot> ReadAsync(
        ReadOnlyStatementExecutor reader,
        IReadOnlyList<string> qualifiedTableNames,
        IReadOnlyList<string> extensionNames,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(reader);
        ArgumentNullException.ThrowIfNull(qualifiedTableNames);
        ArgumentNullException.ThrowIfNull(extensionNames);

        var tables = qualifiedTableNames.ToArray();
        void BindTables(NpgsqlParameterCollection parameters) =>
            parameters.AddWithValue("tables", NpgsqlDbType.Array | NpgsqlDbType.Text, tables);

        var extensions = await reader.QueryAsync(
            ExtensionsSql,
            parameters => parameters.AddWithValue(
                "extensions",
                NpgsqlDbType.Array | NpgsqlDbType.Text,
                extensionNames.ToArray()),
            static row => new ExtensionShape(row.GetString(0), row.GetString(1)),
            cancellationToken);

        var tableShapes = await reader.QueryAsync(
            TablesSql,
            BindTables,
            static row => new TableShape(
                row.GetString(0),
                row.GetString(1),
                row.GetString(2),
                row.GetString(3),
                row.GetBoolean(4),
                row.GetBoolean(5)),
            cancellationToken);

        var columns = await reader.QueryAsync(
            ColumnsSql,
            BindTables,
            static row => new ColumnShape(
                row.GetString(0),
                row.GetString(1),
                row.GetString(2),
                row.GetString(3),
                row.GetString(4),
                row.GetInt32(5),
                row.GetBoolean(6),
                NullableString(row, 7),
                NullableString(row, 8),
                NullableString(row, 9),
                row.GetString(10),
                row.GetString(11)),
            cancellationToken);

        var indexes = await reader.QueryAsync(
            IndexesSql,
            BindTables,
            static row => new IndexShape(
                row.GetString(0),
                row.GetString(1),
                row.GetString(2),
                row.GetString(3),
                row.GetBoolean(4),
                row.GetBoolean(5),
                row.GetBoolean(6),
                row.GetBoolean(7),
                row.GetBoolean(8),
                row.GetBoolean(9),
                row.GetFieldValue<string[]>(10),
                row.GetFieldValue<string[]>(11),
                row.GetFieldValue<string[]>(12),
                row.GetFieldValue<string[]>(13),
                row.GetFieldValue<string[]>(14),
                NullableString(row, 15)),
            cancellationToken);

        var constraints = await reader.QueryAsync(
            ConstraintsSql,
            BindTables,
            static row => new ConstraintShape(
                row.GetString(0),
                row.GetString(1),
                row.GetString(2),
                row.GetString(3),
                NullableString(row, 4),
                row.GetFieldValue<string[]>(5),
                NullableString(row, 6),
                NullableString(row, 7),
                row.GetFieldValue<string[]>(8),
                NullableString(row, 9),
                NullableString(row, 10),
                NullableString(row, 11),
                row.GetBoolean(12),
                row.GetBoolean(13),
                row.GetBoolean(14)),
            cancellationToken);

        var triggers = await reader.QueryAsync(
            TriggersSql,
            BindTables,
            static row => new TriggerShape(
                row.GetString(0),
                row.GetString(1),
                row.GetString(2),
                row.GetString(3),
                row.GetString(4)),
            cancellationToken);

        var rules = await reader.QueryAsync(
            RulesSql,
            BindTables,
            static row => new RuleShape(
                row.GetString(0),
                row.GetString(1),
                row.GetString(2),
                row.GetString(3),
                row.GetString(4)),
            cancellationToken);

        var policies = await reader.QueryAsync(
            PoliciesSql,
            BindTables,
            static row => new PolicyShape(
                row.GetString(0),
                row.GetString(1),
                row.GetString(2),
                row.GetString(3),
                row.GetBoolean(4),
                row.GetFieldValue<string[]>(5),
                NullableString(row, 6),
                NullableString(row, 7)),
            cancellationToken);

        return new LegacyIdentityShapeSnapshot(
            extensions,
            tableShapes,
            columns,
            indexes,
            constraints,
            triggers,
            rules,
            policies);
    }

    private static string? NullableString(NpgsqlDataReader row, int ordinal)
    {
        return row.IsDBNull(ordinal) ? null : row.GetString(ordinal);
    }
}
