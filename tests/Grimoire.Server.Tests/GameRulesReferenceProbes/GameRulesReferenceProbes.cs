using Grimoire.GameRules.Capabilities;
using Grimoire.GameRules.Compilation;
using Grimoire.GameRules.Engine;
using Grimoire.GameRules.Snapshots;

// Probe consumers of the pure rules library. GameRulesReferenceBoundaryTests must report exactly
// the violations these hold: Catalog consumers outside the read surface, one through a signature
// and the rest only inside method bodies (one of them async); a Collection consumer, which may
// not reference the library at all; and a Decks consumer of the support manifest's row builders,
// which no server type may reference. The Catalog read-surface consumer and the plain Decks
// consumer must not be reported. They live in the test assembly under their own feature root, so
// the server's feature rules never see them.

namespace Grimoire.Server.Tests.GameRulesReferenceProbes.Features.Decks
{
    internal static class DecksGameRulesConsumer
    {
        internal static Format Marker() => Format.Commander;
    }

    internal static class DecksSupportRowsConsumer
    {
        internal static SupportManifest Rows(CatalogCardFacts facts) =>
            SupportManifest.FromRows([SupportManifestRows.FromCompilation(facts, "covered")]);
    }
}

namespace Grimoire.Server.Tests.GameRulesReferenceProbes.Features.Catalog
{
    internal static class CatalogGameRulesConsumer
    {
        internal static Format Marker() => Format.Commander;
    }

    internal static class CatalogAsyncGameRulesConsumer
    {
        internal static async Task<string> ReadAsync()
        {
            await Task.Yield();
            return RulesContract.HashFormat;
        }
    }

    /// <summary>Everything the read surface admits, including in an async method.</summary>
    internal static class CatalogReadSurfaceConsumer
    {
        internal static (bool Granted, string? Reason, int Reasons) Read(IEnumerable<string> lines)
        {
            var parse = SupportManifest.Parse(lines);
            var manifest = parse.Availability == SupportManifestAvailability.Available ? parse.Manifest : SupportManifest.Unavailable;
            var facts = new CatalogCardFacts
            {
                OracleCardId = "probe",
                Name = "Probe // Card",
                CardFaces = [new CatalogCardFace { Name = "Probe" }, new CatalogCardFace { Name = "Card" }],
            };
            var decision = CapabilityBundle.Decide(facts with { Layout = "split" }, manifest);
            var header = manifest.Header?.ParserVersion ?? parse.Header?.GrammarDigest;
            var rows = manifest.Rows.Values.Count(static row => row.Tier == "covered");
            return (
                decision.Granted && decision.Assessment.State == SupportAssessmentState.Current &&
                decision.Capability.SupportStatus == SupportStatus.Supported && header is not null,
                decision.UnsupportedReason ?? decision.CatalogBlocker,
                rows + CapabilityUnsupportedReasons.All.Count + SupportTierReasons.All.Count + CompilationReasons.All.Count);
        }

        internal static async Task<bool> ReadAsync(SupportManifest manifest, CatalogCardFacts facts)
        {
            await Task.Yield();
            return manifest.IsAvailable && CapabilityBundle.Decide(facts, manifest).Capability.Abilities.IsEmpty;
        }
    }

    internal static class CatalogAssessConsumer
    {
        internal static bool Current(SupportManifest manifest, CatalogCardFacts facts) =>
            manifest.Assess(facts).State == SupportAssessmentState.Current;
    }

    internal static class CatalogCapabilityConstructor
    {
        internal static string Name(CardSupportDecision decision) =>
            new CardCapability { OracleCardId = decision.Capability.OracleCardId, Name = "Probe" }.Name;
    }

    internal static class CatalogBundleCompiler
    {
        internal static async Task<int> CountAsync(SupportManifest manifest, CatalogCardFacts facts)
        {
            await Task.Yield();
            return CapabilityBundle.Compile([facts], manifest, DateTimeOffset.UnixEpoch).UnsupportedCardIds.Length;
        }
    }
}

namespace Grimoire.Server.Tests.GameRulesReferenceProbes.Features.Collection
{
    internal static class CollectionSupportManifestConsumer
    {
        internal static SupportManifest Marker() => SupportManifest.Unavailable;
    }
}
