using System.Collections.Immutable;
using System.Globalization;
using Grimoire.GameRules.Canonical;
using Grimoire.GameRules.Capabilities;
using Grimoire.GameRules.Capabilities.Providers;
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
        var stored = StoredFaces(facts);
        if (!OracleCharacteristics.CompilableLayout(facts))
        {
            return Failed(facts, grammar, [.. stored.Select(static (_, index) => new CompilationReason(CompilationReasons.UnsupportedLayout, index, null, null, null))]);
        }

        if (!ProviderSupport.StructurallyAuthored(snapshot))
        {
            return Failed(facts, grammar, [new CompilationReason(CompilationReasons.CatalogFactsInsufficient, 0, null, null, null)]);
        }

        var context = new OracleMatchContext(grammar.Keywords, SelfTypeWord(snapshot));
        var basicLand = OracleCharacteristics.BasicLandMayApply(snapshot) ? grammar.CharacteristicRules.FirstOrDefault(static rule => rule.Id == OracleGrammar.BasicLandMana) : null;
        var basicLandApplies = false;
        var reasons = ImmutableArray.CreateBuilder<CompilationReason>();
        var faces = ImmutableArray.CreateBuilder<CompiledFace>();
        for (var index = 0; index < stored.Length; index++)
        {
            var (name, text) = stored[index];
            var selfNames = OracleNormalizer.SelfNames(facts.Name, name, snapshot.IsLegendary);
            var normalized = OracleNormalizer.Normalize(text, selfNames);
            if (normalized.Failure is { } failure)
            {
                return Failed(facts, grammar, [new CompilationReason(failure, index, null, null, null)]);
            }

            basicLandApplies |= basicLand is not null && normalized.Lines.IsEmpty;
            var nodes = ImmutableArray.CreateBuilder<OracleNode>();
            foreach (var line in normalized.Lines)
            {
                var span = new OracleSpan(line.Start, line.End);
                if (basicLand is not null && normalized.Lines.Length == 1 && Claim(basicLand, line, context, snapshot) is { } claim)
                {
                    // A claimed line is a characteristic node with no records of its own; the rule emits the card's one mana ability.
                    nodes.Add(new OracleNode(basicLand.Id, OracleNodeKind.Characteristic, claim.Variant, span, claim.Slots, true, [], [], []));
                    basicLandApplies = true;
                    CheckRoundTrip(claim, line, selfNames, index, span, reasons);
                    continue;
                }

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

                CheckRoundTrip(matches[0], line, selfNames, index, span, reasons);
            }

            faces.Add(new CompiledFace(name, TextDigest(text), nodes.ToImmutable()));
        }

        ImmutableArray<OracleNode> allNodes = [.. faces.SelectMany(static face => face.Nodes)];
        var rules = Rules(grammar, snapshot, basicLandApplies);
        foreach (var blocker in OracleCharacteristics.Blockers(snapshot, grammar.Blockers))
        {
            reasons.Add(new CompilationReason(CompilationReasons.CharacteristicNotModeled, 0, null, blocker.Capability, blocker.Detail));
        }

        if (!OracleCharacteristics.KeywordFactsAgree(snapshot, allNodes))
        {
            reasons.Add(new CompilationReason(CompilationReasons.KeywordFactsMismatch, 0, null, null, null));
        }

        CardCapability? lowered = null;
        if (reasons.Count == 0)
        {
            lowered = Assemble(snapshot, allNodes, rules);
            if (!Accepted(lowered))
            {
                reasons.Add(new CompilationReason(CompilationReasons.LoweringRejected, 0, null, null, null));
                lowered = null;
            }
        }

        return new CompiledCard(
            facts.OracleCardId,
            OracleGrammar.ParserVersion,
            grammar.Digest,
            reasons.Count > 0 ? CompilationOutcome.Partial : CompilationOutcome.Complete,
            CompilationReason.Ordered(reasons),
            faces.ToImmutable(),
            rules,
            lowered);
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
        facts.CardFaces is { IsDefaultOrEmpty: false } cardFaces
            ? [.. cardFaces.Select(face => (face.Name, face.OracleText ?? facts.OracleText))]
            : [(null, facts.OracleText)];

    private static CompiledCard Failed(CatalogCardFacts facts, Grammar grammar, ImmutableArray<CompilationReason> reasons) =>
        new(facts.OracleCardId, OracleGrammar.ParserVersion, grammar.Digest, CompilationOutcome.Failed, CompilationReason.Ordered(reasons), [], [], null);

    /// <summary>The basic-land rule's claim on a face's only line: its template, with the symbol of the card's one produced color.</summary>
    private static OracleMatch? Claim(GrammarRule rule, OracleLine line, OracleMatchContext context, CatalogCardSnapshot snapshot) =>
        OracleMatcher.Match(rule, line, context) is { } claim &&
        snapshot.ProducedManaColors is [var color] &&
        claim.Slots.FirstOrDefault(static slot => slot.Slot == OracleSlotKind.ManaSymbol)?.Values is [var symbol] &&
        symbol == color
            ? claim
            : null;

    private static void CheckRoundTrip(OracleMatch match, OracleLine line, ImmutableArray<string> selfNames, int face, OracleSpan span, ImmutableArray<CompilationReason>.Builder reasons)
    {
        if (!OracleMatcher.RoundTrips(line, OracleMatcher.Render(match.Rule, match.Variant, match.Slots), selfNames))
        {
            reasons.Add(new CompilationReason(CompilationReasons.RoundTripMismatch, face, span, null, null));
        }
    }

    /// <summary>The characteristic rules that apply, in the grammar's order, each with the records it lowers to.</summary>
    private static ImmutableArray<OracleRuleApplication> Rules(Grammar grammar, CatalogCardSnapshot snapshot, bool basicLandApplies)
    {
        var rules = ImmutableArray.CreateBuilder<OracleRuleApplication>();
        foreach (var rule in grammar.CharacteristicRules)
        {
            switch (rule.Lowering)
            {
                case OracleLoweringKind.CreatureCharacteristics when OracleCharacteristics.CreatureStatsApply(snapshot):
                    rules.Add(new OracleRuleApplication(rule.Id, [], [new CreatureCharacteristicsEffect(snapshot.Power!, snapshot.Toughness!)]));
                    break;
                case OracleLoweringKind.BasicLandMana when basicLandApplies:
                    rules.Add(new OracleRuleApplication(rule.Id, [ProviderSupport.TapFor([.. snapshot.ProducedManaColors.Select(static color => ProviderSupport.Mana(color))])], []));
                    break;
                case OracleLoweringKind.PermanentCard when OracleCharacteristics.PermanentCardApplies(snapshot):
                    rules.Add(new OracleRuleApplication(rule.Id, [], []));
                    break;
            }
        }

        return rules.ToImmutable();
    }

    /// <summary>
    /// The card's one capability in the record order of design Decision 7. Abilities: keyword
    /// abilities in the catalog keywords' order, triggered abilities in line order, then the basic
    /// land's mana ability. Effects: the attachment, power and toughness modifiers in line order, one
    /// keyword modifier with the distinct modifier keywords in line order, then the creature's stats.
    /// </summary>
    private static CardCapability Assemble(CatalogCardSnapshot snapshot, ImmutableArray<OracleNode> nodes, ImmutableArray<OracleRuleApplication> rules)
    {
        var abilities = ImmutableArray.CreateBuilder<CapabilityAbility>();
        abilities.AddRange(ProviderSupport.Distinct(snapshot.Keywords.Select(static keyword => keyword.ToLowerInvariant()))
            .Where(static keyword => keyword != "enchant")
            .Select(static keyword => new KeywordAbility(keyword)));
        abilities.AddRange(nodes.Where(static node => node.Kind == OracleNodeKind.Triggered).SelectMany(static node => node.Abilities));
        abilities.AddRange(rules.Where(static rule => rule.Rule == OracleGrammar.BasicLandMana).SelectMany(static rule => rule.Abilities));

        var nodeEffects = nodes.SelectMany(static node => node.Effects).ToImmutableArray();
        var effects = ImmutableArray.CreateBuilder<CapabilityEffect>();
        effects.AddRange(nodeEffects.OfType<AttachmentEffect>());
        effects.AddRange(nodeEffects.OfType<PowerToughnessModifierEffect>());
        var modifierKeywords = ProviderSupport.Distinct(nodeEffects.OfType<KeywordModifierEffect>().SelectMany(static effect => effect.AddKeywords));
        if (!modifierKeywords.IsEmpty)
        {
            effects.Add(new KeywordModifierEffect("attached_host", "static", modifierKeywords));
        }

        effects.AddRange(rules.SelectMany(static rule => rule.Effects));
        return ProviderSupport.Supported(snapshot, abilities.ToImmutable(), effects.ToImmutable());
    }

    /// <summary>Whether the capability survives <c>CapabilityBundle.FromCapabilities</c>'s schema validation as supported.</summary>
    private static bool Accepted(CardCapability capability) =>
        CapabilityBundle.FromCapabilities(ImmutableArray.Create(capability), OracleGrammar.ParserVersion, default)
            .CardsByOracleId[capability.OracleCardId].SupportStatus == SupportStatus.Supported;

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
