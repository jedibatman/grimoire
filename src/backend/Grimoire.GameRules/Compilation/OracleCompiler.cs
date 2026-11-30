using System.Collections.Immutable;
using System.Globalization;
using Grimoire.GameRules.Canonical;
using Grimoire.GameRules.Capabilities;
using Grimoire.GameRules.Snapshots;

namespace Grimoire.GameRules.Compilation;

/// <summary>
/// Compiles a card's stored Oracle text into a tree of ability nodes and lowers each node to
/// capability records. It runs in shadow mode: nothing it returns grants support.
/// </summary>
internal static class OracleCompiler
{
    /// <summary>The permanent types whose word a <c>self</c> slot accepts after <c>this</c>, in preference order.</summary>
    private static ImmutableArray<string> SelfTypes { get; } = ["Creature", "Artifact", "Enchantment"];

    public static CompiledCard Compile(CatalogCardFacts facts) => Compile(facts, OracleGrammar.Starter);

    /// <summary>Compiles under <paramref name="grammar"/>; tests pass grammars with test-only productions.</summary>
    internal static CompiledCard Compile(CatalogCardFacts facts, Grammar grammar)
    {
        ArgumentNullException.ThrowIfNull(facts);
        ArgumentNullException.ThrowIfNull(grammar);
        var snapshot = CardSnapshotNormalizer.Normalize(facts);
        var context = new OracleMatchContext(grammar.Keywords, SelfTypeWord(snapshot));
        var reasons = ImmutableArray.CreateBuilder<CompilationReason>();
        var faces = ImmutableArray.CreateBuilder<CompiledFace>();
        var failed = false;
        var stored = StoredFaces(facts);
        for (var index = 0; index < stored.Length; index++)
        {
            var (name, text) = stored[index];
            var selfNames = OracleNormalizer.SelfNames(facts.Name, name, snapshot.IsLegendary);
            var normalized = OracleNormalizer.Normalize(text, selfNames);
            if (normalized.Failure is { } failure)
            {
                reasons.Add(new CompilationReason(failure, index, null, null, null));
                failed = true;
                continue;
            }

            var nodes = ImmutableArray.CreateBuilder<OracleNode>();
            foreach (var line in normalized.Lines)
            {
                var span = new OracleSpan(line.Start, line.End);
                var matches = OracleMatcher.Matches(grammar.Productions, line, context);
                if (matches.Length == 0)
                {
                    reasons.Add(new CompilationReason(CompilationReasons.UnmappedSpan, index, span, null, null));
                    continue;
                }

                if (matches.Length > 1)
                {
                    var detail = string.Join(",", matches.Select(static match => match.Rule.Id));
                    reasons.Add(new CompilationReason(CompilationReasons.AmbiguousProduction, index, span, null, detail));
                    continue;
                }

                var node = Lower(matches[0], span, grammar.Keywords);
                nodes.Add(node);
                if (!node.Lowerable)
                {
                    ImmutableArray<string?> capabilities = node.NotLowerableCapabilities.IsEmpty ? [null] : [.. node.NotLowerableCapabilities];
                    foreach (var capability in capabilities)
                    {
                        reasons.Add(new CompilationReason(CompilationReasons.NotLowerable, index, span, capability, null));
                    }
                }

                if (!OracleMatcher.RoundTrips(line, OracleMatcher.Render(matches[0].Rule, matches[0].Variant, matches[0].Slots), selfNames))
                {
                    reasons.Add(new CompilationReason(CompilationReasons.RoundTripMismatch, index, span, null, null));
                }
            }

            faces.Add(new CompiledFace(name, TextDigest(text), nodes.ToImmutable()));
        }

        var outcome = failed ? CompilationOutcome.Failed : reasons.Count > 0 ? CompilationOutcome.Partial : CompilationOutcome.Complete;
        return new CompiledCard(
            facts.OracleCardId,
            OracleGrammar.ParserVersion,
            grammar.Digest,
            outcome,
            CompilationReason.Ordered(failed ? reasons.Where(static reason => reason.Code == CompilationReasons.MalformedText) : reasons),
            failed ? [] : faces.ToImmutable());
    }

    /// <summary>The digest of a face's stored text under the caller tag <c>oracle-text</c>; absent text is empty.</summary>
    public static string TextDigest(string? text) => CanonicalHash.Compute(OracleGrammar.TextTag, text ?? "");

    public static string NameOf(CompilationOutcome value) => value switch
    {
        CompilationOutcome.Complete => "complete",
        CompilationOutcome.Partial => "partial",
        CompilationOutcome.Failed => "failed",
        _ => throw new ArgumentOutOfRangeException(nameof(value), value, null),
    };

    /// <summary>Each face's name and stored text (<c>face.OracleText ?? facts.OracleText</c>), or the card's own text as one unnamed face.</summary>
    internal static ImmutableArray<(string? Name, string? Text)> StoredFaces(CatalogCardFacts facts) =>
        facts.CardFaces is { Length: > 0 } cardFaces
            ? [.. cardFaces.Select(face => (face.Name, face.OracleText ?? facts.OracleText))]
            : [(null, facts.OracleText)];

    private static string? SelfTypeWord(CatalogCardSnapshot snapshot) =>
        SelfTypes.FirstOrDefault(type => snapshot.CardTypes.Contains(type, StringComparer.Ordinal))?.ToLowerInvariant();

    /// <summary>Lowers one matched production; the switch over the closed lowering kinds is the only lowering code.</summary>
    private static OracleNode Lower(OracleMatch match, OracleSpan span, ImmutableArray<KeywordEntry> keywords)
    {
        var rule = match.Rule;
        var slots = match.Slots;
        return rule.Lowering switch
        {
            OracleLoweringKind.KeywordAbilities => LowerKeywords(match, span, keywords),
            OracleLoweringKind.EnchantCreature => Node(match, span, [], [new AttachmentEffect("creature")]),
            OracleLoweringKind.AttachedHostModifier => LowerModifier(match, span, keywords),
            OracleLoweringKind.SelfEntersDraw => Node(
                match,
                span,
                [
                    new TriggeredAbility(
                        "enters_battlefield",
                        "self",
                        new DrawCardsEffect(long.Parse(Slot(slots, OracleSlotKind.CardCount).Values[0], CultureInfo.InvariantCulture), false, "controller", null)),
                ],
                []),
            OracleLoweringKind.CreatureCharacteristics or OracleLoweringKind.BasicLandMana or OracleLoweringKind.PermanentCard =>
                throw new InvalidOperationException("Lowering " + OracleGrammar.NameOf(rule.Lowering) + " belongs to a characteristic rule, not production " + rule.Id + "."),
            _ => throw new ArgumentOutOfRangeException(nameof(match), rule.Lowering, null),
        };
    }

    private static OracleNode LowerKeywords(OracleMatch match, OracleSpan span, ImmutableArray<KeywordEntry> keywords)
    {
        var names = Slot(match.Slots, OracleSlotKind.KeywordList).Values;
        var blocked = Blocked(names, keywords);
        return blocked.IsEmpty
            ? Node(match, span, [.. names.Distinct(StringComparer.Ordinal).Select(static name => new KeywordAbility(name))], [])
            : NotLowerable(match, span, blocked);
    }

    private static OracleNode LowerModifier(OracleMatch match, OracleSpan span, ImmutableArray<KeywordEntry> keywords)
    {
        var effects = ImmutableArray.CreateBuilder<CapabilityEffect>();
        var blocked = ImmutableArray.CreateBuilder<string>();
        if (match.Slots.FirstOrDefault(static slot => slot.Slot == OracleSlotKind.PtChange) is { } change)
        {
            if (PowerToughnessDelta(change.Printed[0].Text) is { } delta)
            {
                effects.Add(new PowerToughnessModifierEffect("attached_host", "static", delta.Power, delta.Toughness));
            }
            else
            {
                blocked.Add(OracleGrammar.ComputedAmounts);
            }
        }

        if (match.Slots.FirstOrDefault(static slot => slot.Slot == OracleSlotKind.Keyword) is { } keyword)
        {
            var keywordBlocked = Blocked(keyword.Values, keywords);
            if (keywordBlocked.IsEmpty)
            {
                effects.Add(new KeywordModifierEffect("attached_host", "static", keyword.Values));
            }
            else
            {
                blocked.AddRange(keywordBlocked);
            }
        }

        return blocked.Count == 0 ? Node(match, span, [], effects.ToImmutable()) : NotLowerable(match, span, [.. blocked.Distinct(StringComparer.Ordinal)]);
    }

    /// <summary>The distinct capabilities of the keywords that are not lowerable, in line order.</summary>
    private static ImmutableArray<string> Blocked(ImmutableArray<string> names, ImmutableArray<KeywordEntry> keywords) =>
    [
        .. names
            .Select(name => keywords.First(entry => entry.Name == name))
            .Where(static entry => !entry.Lowerable)
            .Select(static entry => entry.Capability)
            .Distinct(StringComparer.Ordinal),
    ];

    /// <summary>Both parts of a printed change as optionally signed integers, or null when either is X.</summary>
    internal static (long Power, long Toughness)? PowerToughnessDelta(string printed)
    {
        var slash = printed.IndexOf('/', StringComparison.Ordinal);
        return slash > 0 &&
            long.TryParse(printed[..slash], NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out var power) &&
            long.TryParse(printed[(slash + 1)..], NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out var toughness)
            ? (power, toughness)
            : null;
    }

    private static OracleSlotValue Slot(ImmutableArray<OracleSlotValue> slots, OracleSlotKind kind) => slots.First(slot => slot.Slot == kind);

    private static OracleNode Node(OracleMatch match, OracleSpan span, ImmutableArray<CapabilityAbility> abilities, ImmutableArray<CapabilityEffect> effects) =>
        new(match.Rule.Id, match.Rule.NodeKind, match.Variant, span, match.Slots, true, abilities, effects, []);

    private static OracleNode NotLowerable(OracleMatch match, OracleSpan span, ImmutableArray<string> capabilities) =>
        new(match.Rule.Id, match.Rule.NodeKind, match.Variant, span, match.Slots, false, [], [], capabilities);
}
