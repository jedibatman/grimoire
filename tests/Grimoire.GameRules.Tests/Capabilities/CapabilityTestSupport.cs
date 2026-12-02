using System.Collections.Immutable;
using System.Text;
using Grimoire.GameRules.Canonical;
using Grimoire.GameRules.Capabilities;
using Grimoire.GameRules.Engine;
using Grimoire.GameRules.Snapshots;
using Grimoire.GameRules.Tests.Compilation;

namespace Grimoire.GameRules.Tests.Capabilities;

/// <summary>Snapshot, capability, and bundle builders for the capability tests.</summary>
internal static class CapabilityTestSupport
{
    public static readonly DateTimeOffset BuiltAt = new(2026, 4, 17, 12, 0, 0, TimeSpan.Zero);

    public const string NotAuthored = CapabilityUnsupportedReasons.CapabilityNotAuthored;

    /// <summary>A structurally sound snapshot no capability has been authored for yet.</summary>
    public static CatalogCardSnapshot Snapshot(string id, string name) => new()
    {
        OracleCardId = id,
        Name = name,
        SupportStatus = SupportStatus.Unsupported,
        UnsupportedReasons = [NotAuthored],
    };

    /// <summary>A single-faced normal card with the given printed shape.</summary>
    public static CatalogCardSnapshot Card(
        string id,
        string name,
        string typeLine,
        ImmutableArray<string> cardTypes,
        string? oracleText,
        ImmutableArray<string> manaCosts = default,
        ImmutableArray<string> subtypes = default,
        ImmutableArray<string> keywords = default,
        string? power = null,
        string? toughness = null) => Snapshot(id, name) with
        {
            Layout = "normal",
            TypeLine = typeLine,
            CardTypes = cardTypes,
            Subtypes = subtypes.IsDefault ? [] : subtypes,
            Keywords = keywords.IsDefault ? [] : keywords,
            ManaCosts = manaCosts.IsDefault ? [] : manaCosts,
            OracleText = oracleText,
            Power = power,
            Toughness = toughness,
            FaceNames = [name],
            FaceOracleTexts = [oracleText ?? ""],
        };

    /// <summary>A bundle of the compiled capabilities of <paramref name="snapshots"/>; each must compile Complete.</summary>
    public static CapabilityBundle Build(params ImmutableArray<CatalogCardSnapshot> snapshots) => CompiledTestCards.Bundle(snapshots);

    /// <summary>Builds a bundle from explicit capabilities.</summary>
    public static CapabilityBundle FromCapabilities(params ImmutableArray<CardCapability> capabilities) =>
        CapabilityBundle.FromCapabilities(capabilities, BuiltAt);

    /// <summary>A supported capability with the given abilities and effects.</summary>
    public static CardCapability Supported(
        string id,
        ImmutableArray<CapabilityAbility> abilities = default,
        ImmutableArray<CapabilityEffect> effects = default) => new()
        {
            OracleCardId = id,
            Name = id,
            SupportStatus = SupportStatus.Supported,
            Abilities = abilities.IsDefault ? [] : abilities,
            Effects = effects.IsDefault ? [] : effects,
        };

    /// <summary>The schema error codes of a capability.</summary>
    public static ImmutableArray<string> Errors(CardCapability capability) =>
        [.. CapabilitySchema.Validate(capability).Select(static error => error.Code)];

    /// <summary>The canonical JSON of a record, for structural comparison.</summary>
    public static string Json(ICanonicalRecord record) => Encoding.UTF8.GetString(CanonicalWriter.BytesOf(record));

    /// <summary>The canonical JSON of each record.</summary>
    public static ImmutableArray<string> Json<T>(ImmutableArray<T> records)
        where T : ICanonicalRecord => [.. records.Select(static record => Json(record))];

    public static ManaAbility TapFor(params ImmutableArray<ManaProduction> produces) =>
        new(new ManaAbilityCost(true, null, null), produces, null, []);

    public static ManaProduction Mana(string color, long amount = 1) => new(color, amount, null, null);

    public static ManaProduction ChoiceOf(params ImmutableArray<string> choices) => new("choice", 1, choices, null);

    public static Cost Generic(long amount) => new() { Generic = amount };
}
