using System.Collections.Frozen;
using Grimoire.GameRules.Compilation;
using Grimoire.Server.Features.Catalog.Contracts;

namespace Grimoire.Server.Features.Catalog.Internal.RulesSupport;

/// <summary>
/// The tier names the rules support read writes. The rules library keeps them internal, so
/// Catalog owns them; a test holds them equal to the committed manifest header's tier keys.
/// </summary>
internal static class RulesSupportTiers
{
    public const string Verified = "verified";
    public const string Covered = "covered";
    public const string NotSupported = "not_supported";

    public static FrozenSet<string> All { get; } = FrozenSet.Create(StringComparer.Ordinal, Verified, Covered, NotSupported);
}

/// <summary>
/// The compilation outcome names the rules support read writes, owned by Catalog for the same
/// reason as <see cref="RulesSupportTiers"/> and held equal to the header's outcome keys.
/// </summary>
internal static class RulesSupportOutcomes
{
    public const string Complete = "complete";
    public const string Partial = "partial";
    public const string Failed = "failed";

    public static FrozenSet<string> All { get; } = FrozenSet.Create(StringComparer.Ordinal, Complete, Partial, Failed);
}

/// <summary>The written form of a card's support assessment; the library gives it none.</summary>
internal static class RulesSupportAssessments
{
    public const string Current = "current";
    public const string Stale = "stale";
    public const string NotAssessed = "not_assessed";

    /// <summary>The token for <paramref name="state"/>, or null for <see cref="SupportAssessmentState.Unavailable"/>, which answers as unavailable instead.</summary>
    public static string? ToToken(SupportAssessmentState state) => state switch
    {
        SupportAssessmentState.Current => Current,
        SupportAssessmentState.Stale => Stale,
        SupportAssessmentState.NotAssessed => NotAssessed,
        SupportAssessmentState.Unavailable => null,
        _ => throw new ArgumentOutOfRangeException(nameof(state), state, null),
    };
}

/// <summary>Why a card was not assessed, from its stored Commander legality (design Decision 2).</summary>
internal static class RulesSupportNotAssessedReasons
{
    public const string NotCommanderLegal = "not_commander_legal";
    public const string NotInSeed = "not_in_seed";

    /// <summary>
    /// <see cref="NotInSeed"/> when the stored Commander legality is <c>legal</c>, otherwise
    /// <see cref="NotCommanderLegal"/>. The stored value is read even when the facts' legalities
    /// are withheld, so an unsettled release does not read as not Commander-legal.
    /// </summary>
    public static string For(string? storedCommanderLegality) =>
        string.Equals(storedCommanderLegality, "legal", StringComparison.Ordinal) ? NotInSeed : NotCommanderLegal;
}

/// <summary>
/// The reasons rules support is unavailable (design Decisions 1 and 5): the loader's three
/// manifest reasons, written as the loader writes them, and a failed snapshot build.
/// </summary>
internal static class RulesSupportUnavailableReasons
{
    public const string ManifestMissing = CatalogSupportManifestAvailabilityTokens.ManifestMissing;
    public const string ManifestMalformed = CatalogSupportManifestAvailabilityTokens.ManifestMalformed;
    public const string ManifestVersionMismatch = CatalogSupportManifestAvailabilityTokens.ManifestVersionMismatch;
    public const string SnapshotFailed = "snapshot_failed";

    public static FrozenSet<string> All { get; } =
        FrozenSet.Create(StringComparer.Ordinal, ManifestMissing, ManifestMalformed, ManifestVersionMismatch, SnapshotFailed);

    /// <summary>The reason the manifest's availability gives, or null when it is available.</summary>
    public static string? ForManifest(CatalogSupportManifestAvailability availability) =>
        availability == CatalogSupportManifestAvailability.Available
            ? null
            : CatalogSupportManifestAvailabilityTokens.ToToken(availability);
}
