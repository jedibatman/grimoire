using System.Collections.Immutable;
using Grimoire.GameRules.Canonical;
using Grimoire.GameRules.Capabilities;
using Grimoire.GameRules.Snapshots;

namespace Grimoire.GameRules.Compilation;

/// <summary>A UTF-16 span of a face's stored Oracle text.</summary>
internal sealed record OracleSpan(int Start, int End) : ICanonicalRecord
{
    void ICanonicalRecord.WriteCanonical(CanonicalWriter writer) => writer.BeginObject()
        .Field("start", Start)
        .Field("end", End)
        .EndObject();
}

/// <summary>
/// One filled slot: its kind, the tokens it matched as printed, and its values. A keyword slot's
/// values are its keyword names; <c>card_count</c>'s is the count; <c>self</c>'s is the form that
/// matched (<c>self</c>, or <c>this</c> and the type word); <c>mana_symbol</c>'s is the color.
/// </summary>
internal sealed record OracleSlotValue(OracleSlotKind Slot, ImmutableArray<OracleToken> Printed, ImmutableArray<string> Values) : ICanonicalRecord
{
    void ICanonicalRecord.WriteCanonical(CanonicalWriter writer) => writer.BeginObject()
        .Field("slot", OracleGrammar.NameOf(Slot))
        .FieldRecords("printed", Printed)
        .Field("values", Values)
        .EndObject();
}

/// <summary>
/// One ability node: the rule that made it, its kind, the template variant that matched, its span,
/// its slot values, and either its lowered records or a not-lowerable marker. The marker names the
/// taxonomy capabilities that would lower it, in line order, or none.
/// </summary>
internal sealed record OracleNode(
    string Rule,
    OracleNodeKind Kind,
    int Variant,
    OracleSpan Span,
    ImmutableArray<OracleSlotValue> Slots,
    bool Lowerable,
    ImmutableArray<CapabilityAbility> Abilities,
    ImmutableArray<CapabilityEffect> Effects,
    ImmutableArray<string> NotLowerableCapabilities) : ICanonicalRecord
{
    void ICanonicalRecord.WriteCanonical(CanonicalWriter writer) => writer.BeginObject()
        .Field("rule", Rule)
        .Field("kind", OracleGrammar.NameOf(Kind))
        .Field("variant", Variant)
        .Field("span", Span)
        .FieldRecords("slots", Slots)
        .Field("lowerable", Lowerable)
        .FieldRecords("abilities", Abilities)
        .FieldRecords("effects", Effects)
        .Field("notLowerableCapabilities", NotLowerableCapabilities)
        .EndObject();
}

/// <summary>One face's tree: its name, the digest of its stored text, and its nodes in line order.</summary>
internal sealed record CompiledFace(string? Name, string TextDigest, ImmutableArray<OracleNode> Nodes) : ICanonicalRecord
{
    /// <summary>The canonical hash of the face under the caller tag <c>oracle-tree</c>.</summary>
    public string TreeDigest => CanonicalHash.OfRecord(OracleGrammar.TreeTag, this);

    void ICanonicalRecord.WriteCanonical(CanonicalWriter writer) => writer.BeginObject()
        .Field("name", Name)
        .Field("textDigest", TextDigest)
        .FieldRecords("nodes", Nodes)
        .EndObject();
}

/// <summary>
/// One reason a card is not Complete: its code, its face, its span and capability when it has them,
/// and a detail for <c>characteristic_not_modeled</c> and <c>ambiguous_production</c>.
/// </summary>
internal sealed record CompilationReason(string Code, int Face, OracleSpan? Span, string? Capability, string? Detail) : ICanonicalRecord
{
    void ICanonicalRecord.WriteCanonical(CanonicalWriter writer) => writer.BeginObject()
        .Field("code", Code)
        .Field("face", Face)
        .Field("span", Span)
        .Field("capability", Capability)
        .Field("detail", Detail)
        .EndObject();

    /// <summary>Reasons in their canonical order: face, span start, code, then capability and detail.</summary>
    public static ImmutableArray<CompilationReason> Ordered(IEnumerable<CompilationReason> reasons) =>
    [
        .. reasons
            .OrderBy(static reason => reason.Face)
            .ThenBy(static reason => reason.Span?.Start ?? -1)
            .ThenBy(static reason => reason.Code, StringComparer.Ordinal)
            .ThenBy(static reason => reason.Capability ?? "", StringComparer.Ordinal)
            .ThenBy(static reason => reason.Detail ?? "", StringComparer.Ordinal),
    ];
}

/// <summary>A card's compilation outcome.</summary>
internal enum CompilationOutcome
{
    /// <summary>Every face has a tree and nothing fails.</summary>
    Complete,

    /// <summary>A tree exists and at least one condition fails.</summary>
    Partial,

    /// <summary>No tree.</summary>
    Failed,
}

/// <summary>One characteristic rule that applies to a card, and the records it lowers to.</summary>
internal sealed record OracleRuleApplication(string Rule, ImmutableArray<CapabilityAbility> Abilities, ImmutableArray<CapabilityEffect> Effects) : ICanonicalRecord
{
    void ICanonicalRecord.WriteCanonical(CanonicalWriter writer) => writer.BeginObject()
        .Field("rule", Rule)
        .FieldRecords("abilities", Abilities)
        .FieldRecords("effects", Effects)
        .EndObject();
}

/// <summary>
/// One compiled card: its identity, the versions that made it, its outcome and reasons, its faces,
/// the characteristic rules that apply, and, when Complete, its lowered capability.
/// </summary>
internal sealed record CompiledCard(
    string OracleCardId,
    string ParserVersion,
    string GrammarDigest,
    CompilationOutcome Outcome,
    ImmutableArray<CompilationReason> Reasons,
    ImmutableArray<CompiledFace> Faces,
    ImmutableArray<OracleRuleApplication> Rules,
    CardCapability? Capability) : ICanonicalRecord
{
    /// <summary>
    /// The canonical hash, under the caller tag <c>oracle-records</c>, of the card's printed mana costs
    /// and its lowered abilities and effects, or null unless the card is Complete (design Decision 8).
    /// It leaves out identity, name, and legalities, so two copies of a card with the same printed
    /// facts give the same digest.
    /// </summary>
    public string? RecordsDigest => Outcome == CompilationOutcome.Complete && Capability is { } capability
        ? CanonicalHash.OfRecord(OracleGrammar.RecordsTag, new OracleRecords(capability.ManaCosts, capability.Abilities, capability.Effects))
        : null;

    void ICanonicalRecord.WriteCanonical(CanonicalWriter writer) => writer.BeginObject()
        .Field("oracleCardId", OracleCardId)
        .Field("parserVersion", ParserVersion)
        .Field("grammarDigest", GrammarDigest)
        .Field("outcome", OracleCompiler.NameOf(Outcome))
        .FieldRecords("reasons", Reasons)
        .FieldRecords("faces", Faces)
        .FieldRecords("rules", Rules)
        .Field("capability", Capability)
        .EndObject();
}

/// <summary>The records a card's records digest covers: its printed mana costs and its lowered abilities and effects.</summary>
internal sealed record OracleRecords(ImmutableArray<string> ManaCosts, ImmutableArray<CapabilityAbility> Abilities, ImmutableArray<CapabilityEffect> Effects) : ICanonicalRecord
{
    void ICanonicalRecord.WriteCanonical(CanonicalWriter writer) => writer.BeginObject()
        .Field("manaCosts", ManaCosts)
        .FieldRecords("abilities", Abilities)
        .FieldRecords("effects", Effects)
        .EndObject();
}

/// <summary>Every fact the compiler reads for one card: its snapshot and its stored Oracle texts, card and faces.</summary>
internal sealed record OracleCompilationInput(CatalogCardSnapshot Snapshot, string? OracleText, ImmutableArray<string?> FaceOracleTexts) : ICanonicalRecord
{
    /// <summary>The canonical hash of the inputs under the caller tag <c>oracle-input</c>.</summary>
    public string Digest => CanonicalHash.OfRecord(OracleGrammar.InputTag, this);

    public static OracleCompilationInput Of(CatalogCardFacts facts)
    {
        ArgumentNullException.ThrowIfNull(facts);
        return new(
            CardSnapshotNormalizer.Normalize(facts),
            facts.OracleText,
            [.. (facts.CardFaces ?? []).Select(static face => face.OracleText)]);
    }

    void ICanonicalRecord.WriteCanonical(CanonicalWriter writer) => writer.BeginObject()
        .Field("snapshot", Snapshot)
        .Field("oracleText", OracleText)
        .FieldArray("faceOracleTexts", FaceOracleTexts, static (inner, text) => inner.WriteString(text))
        .EndObject();
}
