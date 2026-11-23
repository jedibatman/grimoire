using Grimoire.GameRules.Snapshots;

namespace Grimoire.GameRules.Capabilities;

public sealed partial record CapabilityBundle
{
    /// <summary>
    /// Builds a bundle from normalized snapshots. It never reads a clock: <paramref name="builtAt"/>
    /// is the caller's build time.
    /// </summary>
    public static CapabilityBundle Build(
        IEnumerable<CatalogCardSnapshot> snapshots,
        string bundleVersion,
        bool includeInitialCapabilities,
        DateTimeOffset builtAt) => throw new NotImplementedException();
}
