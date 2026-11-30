using Grimoire.GameRules.Canonical;
using Grimoire.GameRules.Capabilities;
using Grimoire.GameRules.Compilation;
using Grimoire.GameRules.Snapshots;

namespace Grimoire.GameRules.Tests.Compilation;

/// <summary>
/// Compares a compiled card with the provider-built capability (design Decision 12). The compiled
/// side counts as supported only when the card is Complete; the provider side is the record
/// <c>CapabilityBundle.Build</c> validates with the default providers. When both are supported,
/// their canonical bytes decide between <c>same</c> and <c>records_differ</c>.
/// </summary>
public static class ProviderComparison
{
    public const string Same = "same";
    public const string RecordsDiffer = "records_differ";
    public const string ProviderOnly = "provider_only";
    public const string CompilerOnly = "compiler_only";
    public const string Neither = "neither";

    private const string BundleVersion = "provider-comparison";

    /// <summary>The capability the default providers build for the snapshot, after schema validation.</summary>
    internal static CardCapability ProviderCapability(CatalogCardSnapshot snapshot) =>
        CapabilityBundle.Build([snapshot], BundleVersion, includeInitialCapabilities: true, default).CardsByOracleId[snapshot.OracleCardId];

    internal static string Compare(CatalogCardFacts facts) =>
        Compare(OracleCompiler.Compile(facts), ProviderCapability(CardSnapshotNormalizer.Normalize(facts)));

    internal static string Compare(CompiledCard compiled, CardCapability provider)
    {
        var compiledSupported = compiled.Outcome == CompilationOutcome.Complete && compiled.Capability is not null;
        var providerSupported = provider.SupportStatus == SupportStatus.Supported;
        return (compiledSupported, providerSupported) switch
        {
            (true, true) => CanonicalWriter.BytesOf(compiled.Capability!).AsSpan().SequenceEqual(CanonicalWriter.BytesOf(provider)) ? Same : RecordsDiffer,
            (false, true) => ProviderOnly,
            (true, false) => CompilerOnly,
            (false, false) => Neither,
        };
    }
}
