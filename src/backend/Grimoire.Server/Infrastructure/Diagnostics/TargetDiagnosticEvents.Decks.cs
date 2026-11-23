namespace Grimoire.Server.Infrastructure.Diagnostics;

/// <summary>
/// The decks event block, <c>1800</c>–<c>1899</c> (migrate-decks-and-import design
/// Decision 14), reserved in Slice 2 before any event exists:
/// <list type="bullet">
/// <item><c>1800</c>–<c>1819</c>, persistence, the shape step, and feature availability.</item>
/// <item><c>1820</c>–<c>1849</c>, construction, including deadlock retries.</item>
/// <item><c>1850</c>–<c>1879</c>, import.</item>
/// <item><c>1880</c>–<c>1899</c>, unused by this change: no event may use them.</item>
/// </list>
/// Deck names and identifiers never appear in an event.
/// </summary>
internal static partial class TargetDiagnosticEvents
{
    /// <summary>The first event id of the decks block.</summary>
    internal const int DecksFirstEventId = 1800;

    /// <summary>The last event id of the decks block.</summary>
    internal const int DecksLastEventId = 1899;

    internal const int DecksPersistenceFirstEventId = 1800;
    internal const int DecksPersistenceLastEventId = 1819;
    internal const int DecksConstructionFirstEventId = 1820;
    internal const int DecksConstructionLastEventId = 1849;
    internal const int DecksImportFirstEventId = 1850;
    internal const int DecksImportLastEventId = 1879;
}
