using Grimoire.GameRules.Snapshots;
using Grimoire.Server.Features.Catalog.Contracts;

namespace Grimoire.Server.Features.Catalog.Internal.RulesSupport;

/// <summary>
/// Maps Catalog's deck card facts onto the rules library's card facts, member for member, as
/// <c>Decks</c> and <c>Playtesting</c> map them. Catalog cannot reference either feature, so
/// <c>PlaytestFactsMappingTests</c> holds this third copy equal to theirs from the test side.
/// </summary>
internal static class RulesSupportFacts
{
    public static CatalogCardFacts From(DeckCatalogCardFacts facts)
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
            CardFaces = facts.CardFaces is { IsDefault: false } faces ? [.. faces.Select(Face)] : null,
        };
    }

    private static CatalogCardFace Face(DeckCatalogCardFace face)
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
