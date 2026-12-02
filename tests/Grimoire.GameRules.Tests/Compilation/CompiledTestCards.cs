using System.Collections.Immutable;
using Grimoire.GameRules.Capabilities;
using Grimoire.GameRules.Compilation;
using Grimoire.GameRules.Snapshots;

namespace Grimoire.GameRules.Tests.Compilation;

/// <summary>
/// The one way engine and capability tests reach the compiler (design Decision 12): a test card's
/// snapshot is mapped to card facts and compiled, and a Complete card's capability is granted
/// without a support manifest. These tests check what a card's wording lowers to and how the engine
/// plays it, not tier evidence, so no manifest is consulted.
/// </summary>
internal static class CompiledTestCards
{
    public static readonly DateTimeOffset BuiltAt = new(2026, 12, 1, 0, 0, 0, TimeSpan.Zero);

    /// <summary>
    /// The card facts a snapshot was normalized from, as far as the snapshot keeps them: one face of
    /// its name, first mana cost, and type line, or one face per face name when it has several.
    /// </summary>
    public static CatalogCardFacts Facts(CatalogCardSnapshot snapshot)
    {
        ArgumentNullException.ThrowIfNull(snapshot);
        return new CatalogCardFacts
        {
            OracleCardId = snapshot.OracleCardId,
            Name = snapshot.Name,
            FaceNames = snapshot.FaceNames,
            Layout = snapshot.Layout,
            OracleText = snapshot.OracleText,
            Power = snapshot.Power,
            Toughness = snapshot.Toughness,
            Loyalty = snapshot.Loyalty,
            Defense = snapshot.Defense,
            Keywords = snapshot.Keywords,
            ColorIdentity = snapshot.ColorIdentity,
            Cmc = snapshot.ManaValue,
            PayloadName = snapshot.Name,
            PayloadManaCost = snapshot.ManaCosts.IsDefaultOrEmpty ? null : snapshot.ManaCosts[0],
            PayloadTypeLine = snapshot.TypeLine,
            CardFaces = snapshot.FaceNames.Length > 1
                ? [.. snapshot.FaceNames.Select((name, index) => new CatalogCardFace
                {
                    Name = name,
                    OracleText = index < snapshot.FaceOracleTexts.Length ? snapshot.FaceOracleTexts[index] : null,
                })]
                : null,
        };
    }

    /// <summary>Compiles the snapshot's card, asserts the outcome is Complete, and returns its supported capability.</summary>
    public static CardCapability Capability(CatalogCardSnapshot snapshot)
    {
        var compiled = OracleCompiler.Compile(Facts(snapshot));
        Assert.True(
            compiled.Outcome == CompilationOutcome.Complete,
            $"{snapshot.Name} compiled {OracleCompiler.NameOf(compiled.Outcome)}: {string.Join(", ", compiled.Reasons.Select(static reason => reason.Code + (reason.Detail is null ? "" : ":" + reason.Detail)))}");
        var capability = compiled.Capability!;
        Assert.Equal(SupportStatus.Supported, capability.SupportStatus);
        return capability;
    }

    /// <summary>A bundle of the compiled capabilities of <paramref name="snapshots"/>.</summary>
    public static CapabilityBundle Bundle(params IEnumerable<CatalogCardSnapshot> snapshots) =>
        Bundle(snapshots.Select(Capability));

    /// <summary>A bundle of the given capabilities, compiled or hand-built.</summary>
    public static CapabilityBundle Bundle(IEnumerable<CardCapability> capabilities) =>
        CapabilityBundle.FromCapabilities(capabilities, BuiltAt);

    /// <summary>
    /// A test manifest whose row for each card agrees with its live compile: a Complete card at
    /// <paramref name="tier"/>, any other card at <c>not_supported</c>, the only tier its row can hold.
    /// </summary>
    public static SupportManifest Manifest(string tier, params IEnumerable<CatalogCardFacts> facts) =>
        SupportManifest.FromRows(facts.Select(card => SupportManifestRows.FromCompilation(
            card,
            OracleCompiler.Compile(card).Outcome == CompilationOutcome.Complete ? tier : SupportTiers.NotSupported)));

    /// <summary>
    /// A bundle built the way the server builds one, through <see cref="CapabilityBundle.Compile"/>,
    /// with a test manifest that assesses every card current (see <see cref="Manifest"/>).
    /// </summary>
    public static CapabilityBundle Compile(string tier, params ImmutableArray<CatalogCardFacts> facts) =>
        CapabilityBundle.Compile(facts, Manifest(tier, facts), BuiltAt);
}
