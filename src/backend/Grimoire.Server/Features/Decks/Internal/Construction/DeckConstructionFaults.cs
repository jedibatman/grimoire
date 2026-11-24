namespace Grimoire.Server.Features.Decks.Internal.Construction;

/// <summary>
/// The kind of a construction mutation: the deadlock-retry event's <c>kind</c> token, and what
/// the test-only fault seam is told it is stopping.
/// </summary>
internal enum DeckMutationKind
{
    Create,
    Update,
    Delete,
    Entry,
    Commander,
    ImportApply,
    CreateWithImport
}

internal static class DeckMutationKindTokens
{
    public static string ToToken(DeckMutationKind kind) => kind switch
    {
        DeckMutationKind.Create => "create",
        DeckMutationKind.Update => "update",
        DeckMutationKind.Delete => "delete",
        DeckMutationKind.Entry => "entry",
        DeckMutationKind.Commander => "commander",
        DeckMutationKind.ImportApply => "import_apply",
        DeckMutationKind.CreateWithImport => "create_with_import",
        _ => throw new ArgumentOutOfRangeException(nameof(kind), kind, null)
    };
}

/// <summary>
/// The places the concurrency suite can hold, or make fail, a construction mutation attempt.
/// Production uses <see cref="NoDeckConstructionFaults"/>, which does nothing.
/// </summary>
internal enum DeckConstructionFaultPoint
{
    /// <summary>The deck row is locked <c>FOR UPDATE</c> (or, for a create, inserted); nothing else is read.</summary>
    AfterDeckLock,

    /// <summary>The catalog rows are key-share locked; no child row has been deleted or written.</summary>
    AfterCatalogLocks,

    /// <summary>Every write ran; the transaction has not committed.</summary>
    BeforeCommit
}

/// <summary>
/// The test-only seam, called at each <see cref="DeckConstructionFaultPoint"/> of each attempt
/// (1 or 2). A mutation that takes no catalog lock never reaches
/// <see cref="DeckConstructionFaultPoint.AfterCatalogLocks"/>.
/// </summary>
internal interface IDeckConstructionFaults
{
    ValueTask AtAsync(
        DeckConstructionFaultPoint point,
        DeckMutationKind kind,
        int attempt,
        CancellationToken cancellationToken);
}

/// <summary>The production seam: every point passes straight through.</summary>
internal sealed class NoDeckConstructionFaults : IDeckConstructionFaults
{
    public static NoDeckConstructionFaults Instance { get; } = new();

    public ValueTask AtAsync(
        DeckConstructionFaultPoint point,
        DeckMutationKind kind,
        int attempt,
        CancellationToken cancellationToken) => ValueTask.CompletedTask;
}
