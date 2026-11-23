namespace Grimoire.Server.Features.Collection.Contracts;

/// <summary>
/// Whether collection reads and writes may run (design Decision 2). The collection is
/// available only when the target-database marker matches this server and database, the
/// <c>collection</c> shape row names the current manifest, and the <c>catalog</c> shape row
/// names the catalog manifest this build expects. Catalog import readiness does not gate it.
/// </summary>
public enum CollectionState
{
    Available,
    Absent,
    Incompatible
}

public static class CollectionStateTokens
{
    public const string Available = "available";
    public const string Absent = "absent";
    public const string Incompatible = "incompatible";

    public static string ToToken(CollectionState state)
    {
        return state switch
        {
            CollectionState.Available => Available,
            CollectionState.Absent => Absent,
            CollectionState.Incompatible => Incompatible,
            _ => throw new ArgumentOutOfRangeException(nameof(state), state, null)
        };
    }
}

/// <summary>
/// One collection-state observation. Every member is a fixed token or a manifest
/// version; none carries collection data or a connection string.
/// </summary>
/// <param name="State">The collection state.</param>
/// <param name="Reason">The fixed reason token behind <paramref name="State"/>.</param>
public sealed record CollectionStateResult(CollectionState State, string Reason)
{
    public bool IsAvailable => State == CollectionState.Available;
}
