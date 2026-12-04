using Grimoire.Server.Features.Catalog.Internal.Rules;

namespace Grimoire.Server.Features.Catalog.Internal.Ingestion;

/// <summary>One Oracle concept's finalize values.</summary>
/// <param name="OracleCardId">The Oracle id.</param>
/// <param name="FeaturedPrintId">
/// The featured print. The finalize SQL takes the Oracle row's <c>name</c>,
/// <c>face_names</c>, <c>search_text</c>, and <c>payload</c> from this print's staged row.
/// </param>
/// <param name="PrintCount">Distinct prints of the concept.</param>
/// <param name="StandardFamilyPrintCount">Distinct Standard-family prints of the concept.</param>
internal sealed record CatalogOracleFinalize(
    Guid OracleCardId,
    Guid FeaturedPrintId,
    int PrintCount,
    int StandardFamilyPrintCount);

/// <summary>
/// The in-memory pass outputs the finalize SQL consumes.
/// </summary>
/// <param name="VariationRoots">The normalized <c>variation_root_print_id</c> of every print.</param>
/// <param name="Oracles">One entry per Oracle concept, ordered by Oracle id in UUID order.</param>
/// <param name="PrintCount">The audit's <c>print_count</c> and <c>card_count</c>: distinct prints.</param>
/// <param name="StandardFamilyPrintCount">The audit's <c>standard_family_print_count</c>, over distinct prints.</param>
internal sealed record CatalogFinalizePlan(
    IReadOnlyDictionary<Guid, Guid> VariationRoots,
    IReadOnlyList<CatalogOracleFinalize> Oracles,
    int PrintCount,
    int StandardFamilyPrintCount)
{
    /// <summary>The audit's <c>oracle_count</c>.</summary>
    public int OracleCount => Oracles.Count;
}

/// <summary>
/// The variation and featured-print passes that finish an import.
/// </summary>
internal static class CatalogFinalizePlanner
{
    public static CatalogFinalizePlan Plan(IReadOnlyList<CompactCatalogPrint> prints, DateOnly today)
    {
        ArgumentNullException.ThrowIfNull(prints);

        var roots = ResolveVariationRoots(prints);
        var oracles = new List<CatalogOracleFinalize>();
        var standardFamilyPrints = 0;

        foreach (var concept in prints
                     .GroupBy(static print => print.OracleCardId)
                     .OrderBy(static group => DisplayPrintProductRule.IdKey(group.Key), StringComparer.Ordinal))
        {
            var members = concept.ToList();
            var featured = DisplayPrintProductRule.FamilyRepresentatives(
                members,
                print => Facts(print, roots[print.Id]),
                today)[0];
            var standard = members.Count(static print => print.IsStandardFamilyPrint);
            standardFamilyPrints += standard;
            oracles.Add(new CatalogOracleFinalize(concept.Key, featured.Id, members.Count, standard));
        }

        return new CatalogFinalizePlan(roots, oracles, prints.Count, standardFamilyPrints);
    }

    /// <summary>
    /// Each print's family root: follow <c>variation_of</c> while the parent is a print
    /// of this import; the root is the first print with no parent, or the first parent
    /// outside the import. A cycle, and every print that leads into it, resolves to the
    /// cycle's smallest print id in UUID order, so the result never depends on row order.
    /// </summary>
    public static IReadOnlyDictionary<Guid, Guid> ResolveVariationRoots(IReadOnlyList<CompactCatalogPrint> prints)
    {
        ArgumentNullException.ThrowIfNull(prints);

        var parents = new Dictionary<Guid, Guid?>(prints.Count);
        foreach (var print in prints)
        {
            parents[print.Id] = print.VariationOfPrintId;
        }

        var roots = new Dictionary<Guid, Guid>(prints.Count);
        var path = new List<Guid>();
        var onPath = new Dictionary<Guid, int>();
        foreach (var print in prints)
        {
            if (roots.ContainsKey(print.Id))
            {
                continue;
            }

            path.Clear();
            onPath.Clear();
            var current = print.Id;
            Guid root;
            while (true)
            {
                if (roots.TryGetValue(current, out var known))
                {
                    root = known;
                    break;
                }

                if (onPath.TryGetValue(current, out var cycleStart))
                {
                    root = path.Skip(cycleStart).MinBy(DisplayPrintProductRule.IdKey, StringComparer.Ordinal);
                    break;
                }

                if (!parents.TryGetValue(current, out var parent))
                {
                    // A parent outside the import is the root.
                    root = current;
                    break;
                }

                onPath.Add(current, path.Count);
                path.Add(current);
                if (parent is not { } next)
                {
                    root = current;
                    break;
                }

                current = next;
            }

            foreach (var member in path)
            {
                roots[member] = root;
            }
        }

        return roots;
    }

    /// <summary>
    /// The display-key facts of a staged print. These facts are read without
    /// <c>payload</c>, so the special-print rule sees an empty payload: a print is special
    /// when its set type is <c>memorabilia</c> or <c>art_series</c>, its layout is
    /// <c>art_series</c> or <c>token</c>, or its set name contains "art series". A
    /// <c>reversible_card</c> print is also special in this pick only, because its payload has
    /// no top-level Oracle text for the concept to take.
    /// </summary>
    public static PrintOrderFacts Facts(CompactCatalogPrint print, Guid variationRoot)
    {
        ArgumentNullException.ThrowIfNull(print);

        return new PrintOrderFacts(
            print.Id,
            SpecialPrintProductRule.IsSpecial(ProviderPayload.Empty, print.Layout, print.SetType, print.SetName) ||
                string.Equals(print.Layout, CatalogPrintNormalizer.ReversibleCardLayout, StringComparison.Ordinal),
            print.IsStandardFamilyPrint,
            print.ReleasedAt,
            print.StandardReleaseRootCode,
            print.SetCode,
            print.CollectorNumber,
            print.IsVariation,
            print.VariationOfPrintId,
            variationRoot);
    }
}
