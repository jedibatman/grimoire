using Grimoire.GameRules.Engine;

// Probe consumers of the pure rules library. GameRulesReferenceBoundaryTests must report exactly
// the Catalog consumers: one through a signature and one only inside an async method body. They
// live in the test assembly under their own feature root, so the server's feature rules never
// see them.

namespace Grimoire.Server.Tests.GameRulesReferenceProbes.Features.Decks
{
    internal static class DecksGameRulesConsumer
    {
        internal static Format Marker() => Format.Commander;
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
}
