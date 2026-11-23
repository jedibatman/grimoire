using Grimoire.Server.Features.Contracts;

namespace Grimoire.Server.Features.Collection.Internal.Rules;

/// <summary>
/// Finish availability and the default finish, ported from Phoenix
/// <c>Card.finish_available_for_print?/2</c> and <c>CatalogEntryForm.finish_choices/1</c>
/// and <c>default_finish/1</c>.
/// </summary>
internal sealed class CollectionFinishProductRule : IProductRule
{
    private static readonly IReadOnlyList<string> AllFinishes = [CollectionTokens.Nonfoil, CollectionTokens.Foil, CollectionTokens.Etched];

    /// <summary>
    /// Whether <paramref name="finish"/> may be recorded against a print with these flags.
    /// A print that advertises no finish accepts all three; <c>unknown</c> is always
    /// accepted here (the finish requirements decide it); no value is never accepted.
    /// </summary>
    public static bool IsAvailable(string? finish, bool nonfoil, bool foil, bool etched)
    {
        var none = !nonfoil && !foil && !etched;
        return finish switch
        {
            CollectionTokens.Nonfoil => none || nonfoil,
            CollectionTokens.Foil => none || foil,
            CollectionTokens.Etched => none || etched,
            CollectionTokens.UnknownFinish => true,
            _ => false
        };
    }

    /// <summary>
    /// The finishes an owner may select for a print, in nonfoil, foil, etched order: those it
    /// advertises, or all three when it advertises none.
    /// </summary>
    public static IReadOnlyList<string> SelectableFinishes(bool nonfoil, bool foil, bool etched)
    {
        var advertised = new List<string>(3);
        if (nonfoil)
        {
            advertised.Add(CollectionTokens.Nonfoil);
        }

        if (foil)
        {
            advertised.Add(CollectionTokens.Foil);
        }

        if (etched)
        {
            advertised.Add(CollectionTokens.Etched);
        }

        return advertised.Count == 0 ? AllFinishes : advertised;
    }

    /// <summary>The first selectable finish: <c>default_finish/1</c>.</summary>
    public static string DefaultFinish(bool nonfoil, bool foil, bool etched) =>
        SelectableFinishes(nonfoil, foil, etched)[0];
}
