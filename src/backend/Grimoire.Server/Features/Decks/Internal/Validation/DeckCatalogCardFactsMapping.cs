using Grimoire.GameRules.Snapshots;
using Grimoire.Server.Features.Catalog.Contracts;

namespace Grimoire.Server.Features.Decks.Internal.Validation;

/// <summary>
/// Maps the card facts Catalog publishes for decks onto the rules library's card facts, member
/// for member. Catalog's record mirrors the library's record, so the mapping is total and
/// copies every value as given.
/// </summary>
internal static class DeckCatalogCardFactsMapping
{
    public static CatalogCardFacts ToCatalogCardFacts(DeckCatalogCardFacts facts)
    {
        ArgumentNullException.ThrowIfNull(facts);
        return new CatalogCardFacts
        {
            OracleCardId = facts.OracleCardId,
            Name = facts.Name,
            FaceNames = facts.FaceNames,
            Layout = facts.Layout,
            OracleText = facts.OracleText,
            Power = facts.Power,
            Toughness = facts.Toughness,
            Loyalty = facts.Loyalty,
            Defense = facts.Defense,
            Keywords = facts.Keywords,
            ColorIdentity = facts.ColorIdentity,
            Legalities = facts.Legalities,
            Cmc = facts.Cmc,
            PayloadName = facts.PayloadName,
            PayloadManaCost = facts.PayloadManaCost,
            PayloadTypeLine = facts.PayloadTypeLine,
            CardFaces = facts.CardFaces is { IsDefault: false } faces ? [.. faces.Select(ToCatalogCardFace)] : null,
        };
    }

    private static CatalogCardFace ToCatalogCardFace(DeckCatalogCardFace face)
    {
        ArgumentNullException.ThrowIfNull(face);
        return new CatalogCardFace
        {
            Name = face.Name,
            ManaCost = face.ManaCost,
            TypeLine = face.TypeLine,
            OracleText = face.OracleText,
        };
    }
}
