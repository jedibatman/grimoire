using Grimoire.Server.Features.Contracts;

namespace Grimoire.Server.Features.Collection.Internal.Rules;

/// <summary>
/// The different cards in a collection: each card once, whatever its print, finish, condition,
/// or notes. A group whose catalog print is known counts per Oracle card; every other group
/// counts per game and name, the name lower-cased by the invariant culture.
/// </summary>
internal sealed class CollectionDifferentCardsProductRule : IProductRule
{
    public static int Count(IEnumerable<(Guid? OracleCardId, string Game, string Name)> groups)
    {
        ArgumentNullException.ThrowIfNull(groups);

        return groups
            .Select(static group => group.OracleCardId is null
                ? group with { Name = group.Name.ToLowerInvariant() }
                : group with { Game = string.Empty, Name = string.Empty })
            .Distinct()
            .Count();
    }
}
