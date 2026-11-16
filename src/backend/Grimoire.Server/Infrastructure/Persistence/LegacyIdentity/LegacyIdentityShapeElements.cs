namespace Grimoire.Server.Infrastructure.Persistence.LegacyIdentity;

// One record per Decision 4 element class. The manifest deserializes into these
// records and the pg_catalog projection reads into them, so both sides produce
// canonical lines through the same serializer. Types are namespace plus name with
// the raw typmod (for example pg_catalog.varchar 259 is character varying(255)).

internal sealed record ExtensionShape(string Name, string Schema);

internal sealed record TableShape(
    string Schema,
    string Name,
    string Kind,
    string Persistence,
    bool RowSecurity,
    bool ForceRowSecurity);

internal sealed record ColumnShape(
    string Schema,
    string Table,
    string Name,
    string TypeSchema,
    string TypeName,
    int TypeModifier,
    bool NotNull,
    string? Default,
    string? CollationSchema,
    string? Collation,
    string Identity,
    string Generated);

internal sealed record IndexShape(
    string Schema,
    string Table,
    string Name,
    string Method,
    bool Primary,
    bool Unique,
    bool NullsNotDistinct,
    bool Exclusion,
    bool Immediate,
    bool Valid,
    IReadOnlyList<string> Keys,
    IReadOnlyList<string> Include,
    IReadOnlyList<string> OperatorClasses,
    IReadOnlyList<string> Collations,
    IReadOnlyList<string> Options,
    string? Predicate);

/// <summary>
/// A constraint the table owns. Foreign keys are outgoing only and recorded
/// structurally, so their text never depends on the session search path; every other
/// constraint keeps <c>pg_get_constraintdef</c> text in <see cref="Definition"/>.
/// </summary>
internal sealed record ConstraintShape(
    string Schema,
    string Table,
    string Name,
    string Type,
    string? Definition,
    IReadOnlyList<string> Columns,
    string? ReferencedSchema,
    string? ReferencedTable,
    IReadOnlyList<string> ReferencedColumns,
    string? OnUpdate,
    string? OnDelete,
    string? Match,
    bool Deferrable,
    bool Deferred,
    bool Validated);

internal sealed record TriggerShape(
    string Schema,
    string Table,
    string Name,
    string Definition,
    string Enabled);

internal sealed record RuleShape(
    string Schema,
    string Table,
    string Name,
    string Definition,
    string Enabled);

internal sealed record PolicyShape(
    string Schema,
    string Table,
    string Name,
    string Command,
    bool Permissive,
    IReadOnlyList<string> Roles,
    string? Using,
    string? Check);
