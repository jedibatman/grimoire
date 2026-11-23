namespace Grimoire.Server.Features.Decks.Internal.Construction;

/// <summary>
/// A deck section as Phoenix stores it: the three <c>deck_entries</c> sections and the
/// <c>deck_commanders</c> store. Wire and stored values are the snake_case names.
/// </summary>
internal enum DeckSection
{
    Mainboard,
    Sideboard,
    Maybeboard,
    Commander
}
