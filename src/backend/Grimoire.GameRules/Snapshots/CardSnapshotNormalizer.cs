namespace Grimoire.GameRules.Snapshots;

/// <summary>Normalizes raw catalog card facts into engine-facing snapshots.</summary>
public static class CardSnapshotNormalizer
{
    /// <summary>Builds the snapshot of one card; an absent fact and a null fact normalize the same way.</summary>
    public static CatalogCardSnapshot Normalize(CatalogCardFacts facts) => throw new NotImplementedException();
}
