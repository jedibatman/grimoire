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
    /// <summary>The characteristic rules that give a card its shape; a Complete card is claimed by exactly one.</summary>
    private static ImmutableArray<string> ShapeRules { get; } = [OracleGrammar.PermanentCard, OracleGrammar.BasicLandMana, OracleGrammar.LandCard];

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

        var context = new OracleMatchContext(grammar.Keywords, SelfTypePhrases(snapshot), snapshot.Keywords);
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

                var node = Lower(matches[0], span, grammar.Keywords, snapshot);
                nodes.Add(node);
                if (!node.Lowerable)
                {
                    var unlisted = UnlistedKeywords(node, grammar.Keywords);
                    foreach (var capability in node.NotLowerableCapabilities)
                    {
                        reasons.Add(new CompilationReason(CompilationReasons.NotLowerable, index, span, capability, null));
                    }

                    foreach (var keyword in unlisted)
                    {
                        reasons.Add(new CompilationReason(CompilationReasons.NotLowerable, index, span, null, OracleGrammar.KeywordDetailPrefix + keyword));
                    }

                    if (node.NotLowerableCapabilities.IsEmpty && unlisted.IsEmpty)
                    {
                        reasons.Add(new CompilationReason(CompilationReasons.NotLowerable, index, span, null, null));
                    }
                }

                CheckRoundTrip(matches[0], line, selfNames, index, span, reasons);
            }

            faces.Add(new CompiledFace(name, TextDigest(text), nodes.ToImmutable()));
        }

        ImmutableArray<OracleNode> allNodes = [.. faces.SelectMany(static face => face.Nodes)];
        var rules = Rules(grammar, snapshot, basicLandApplies);
        var applied = rules.Select(static rule => rule.Rule).ToImmutableArray();
        foreach (var blocker in OracleCharacteristics.Blockers(snapshot, grammar.Blockers, applied, applied.Any(static rule => ShapeRules.Contains(rule, StringComparer.Ordinal))))
        {
            reasons.Add(new CompilationReason(CompilationReasons.CharacteristicNotModeled, 0, null, blocker.Capability, blocker.Detail));
        }

        if (!OracleCharacteristics.KeywordFactsAgree(snapshot, allNodes, grammar))
        {
            reasons.Add(new CompilationReason(CompilationReasons.KeywordFactsMismatch, 0, null, null, null));
        }

        CardCapability? lowered = null;
        if (reasons.Count == 0)
        {
            lowered = Assemble(snapshot, allNodes, rules, grammar.Keywords);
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

    /// <summary>
    /// Each face's name and its own stored text, absent when the face has none, or the card's own text
    /// as one unnamed face when the card has no faces. A face never borrows the card-level text.
    /// </summary>
    internal static ImmutableArray<(string? Name, string? Text)> StoredFaces(CatalogCardFacts facts) =>
        facts.CardFaces is { IsDefaultOrEmpty: false } cardFaces
            ? [.. cardFaces.Select(static face => (face.Name, face.OracleText))]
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
                case OracleLoweringKind.LandCard when OracleCharacteristics.LandCardApplies(snapshot):
                    rules.Add(new OracleRuleApplication(rule.Id, [], []));
                    break;
            }
        }

        return rules.ToImmutable();
    }

    /// <summary>
    /// The card's one capability in the record order of design Decision 5. Abilities: a keyword ability
    /// for each catalog keyword whose table entry lowers to one, in catalog order; then mana abilities,
    /// characteristic rules first and then lines in order; then non-mana activated abilities in line
    /// order; then triggered abilities in line order. Effects: the attachment, power and toughness
    /// modifiers, one keyword modifier with the distinct modifier keywords in line order, the
    /// creature's stats, then every other effect in line order. A record a node or rule lowers to
    /// that this order does not place throws.
    /// </summary>
    private static CardCapability Assemble(
        CatalogCardSnapshot snapshot,
        ImmutableArray<OracleNode> nodes,
        ImmutableArray<OracleRuleApplication> rules,
        ImmutableArray<KeywordEntry> keywords)
    {
        foreach (var node in nodes)
        {
            foreach (var ability in node.Abilities)
            {
                if (!Placed(node.Kind, ability))
                {
                    throw new InvalidOperationException("Assembly does not place a " + KindName(ability) + " from a " + OracleGrammar.NameOf(node.Kind) + " node of " + node.Rule + ".");
                }
            }
        }

        foreach (var rule in rules)
        {
            if (rule.Abilities.FirstOrDefault(static ability => ability is not ManaAbility) is { } ability)
            {
                throw new InvalidOperationException("Assembly does not place a " + KindName(ability) + " from characteristic rule " + rule.Rule + ".");
            }

            if (rule.Effects.FirstOrDefault(static effect => effect is not CreatureCharacteristicsEffect) is { } effect)
            {
                throw new InvalidOperationException("Assembly places only creature characteristics among the effects of characteristic rule " + rule.Rule + ".");
            }
        }

        var abilities = ImmutableArray.CreateBuilder<CapabilityAbility>();
        abilities.AddRange(ProviderSupport.Distinct(snapshot.Keywords.Select(static keyword => keyword.ToLowerInvariant()))
            .Where(keyword => keywords.FirstOrDefault(entry => entry.Name == keyword)?.Lowering == OracleKeywordLowering.KeywordAbility)
            .Select(static keyword => new KeywordAbility(keyword)));
        var nodeAbilities = nodes.SelectMany(static node => node.Abilities).ToImmutableArray();
        abilities.AddRange(rules.SelectMany(static rule => rule.Abilities));
        abilities.AddRange(nodeAbilities.OfType<ManaAbility>());
        abilities.AddRange(nodeAbilities.OfType<ActivatedAbility>());
        abilities.AddRange(nodeAbilities.OfType<TriggeredAbility>());

        var nodeEffects = nodes.SelectMany(static node => node.Effects).ToImmutableArray();
        var effects = ImmutableArray.CreateBuilder<CapabilityEffect>();
        effects.AddRange(nodeEffects.OfType<AttachmentEffect>());
        effects.AddRange(nodeEffects.OfType<PowerToughnessModifierEffect>());
        if (nodeEffects.OfType<KeywordModifierEffect>().FirstOrDefault(static effect => effect is not { AppliesTo: "attached_host", Duration: "static" }) is { } unmerged)
        {
            throw new InvalidOperationException("Assembly merges only static keyword modifiers of the attached host, not one for " + unmerged.AppliesTo + ".");
        }

        var modifierKeywords = ProviderSupport.Distinct(nodeEffects.OfType<KeywordModifierEffect>().SelectMany(static effect => effect.AddKeywords));
        if (!modifierKeywords.IsEmpty)
        {
            effects.Add(new KeywordModifierEffect("attached_host", "static", modifierKeywords));
        }

        effects.AddRange(rules.SelectMany(static rule => rule.Effects));
        effects.AddRange(nodeEffects.Where(static effect => effect is not (AttachmentEffect or PowerToughnessModifierEffect or KeywordModifierEffect)));
        return ProviderSupport.Supported(snapshot, abilities.ToImmutable(), effects.ToImmutable());
    }

    /// <summary>
    /// Whether assembly places an ability a node of this kind lowered to. A keyword node's keyword
    /// abilities come from the catalog keyword list, so they are placed by being left out.
    /// </summary>
    private static bool Placed(OracleNodeKind kind, CapabilityAbility ability) => (kind, ability) switch
    {
        (OracleNodeKind.Keyword, KeywordAbility or ActivatedAbility) => true,
        (OracleNodeKind.Triggered, TriggeredAbility) => true,
        (OracleNodeKind.Activated, ManaAbility or ActivatedAbility) => true,
        _ => false,
    };

    /// <summary>The record kind of an ability, named in assembly errors without reflection.</summary>
    private static string KindName(CapabilityAbility ability) => ability switch
    {
        KeywordAbility => nameof(KeywordAbility),
        ManaAbility => nameof(ManaAbility),
        ActivatedAbility => nameof(ActivatedAbility),
        TriggeredAbility => nameof(TriggeredAbility),
        _ => nameof(CapabilityAbility),
    };

    /// <summary>Whether the capability survives <c>CapabilityBundle.FromCapabilities</c>'s schema validation as supported.</summary>
    private static bool Accepted(CardCapability capability) =>
        CapabilityBundle.FromCapabilities(ImmutableArray.Create(capability), OracleGrammar.ParserVersion, default)
            .CardsByOracleId[capability.OracleCardId].SupportStatus == SupportStatus.Supported;

    /// <summary>
    /// The phrases a <c>self</c> slot accepts after <c>this</c>: each card type and subtype on the
    /// card's own type line, lowercased, then <c>spell</c> on an instant or sorcery.
    /// </summary>
    internal static ImmutableArray<ImmutableArray<string>> SelfTypePhrases(CatalogCardSnapshot snapshot)
    {
        ArgumentNullException.ThrowIfNull(snapshot);
        var phrases = ImmutableArray.CreateBuilder<string>();
        phrases.AddRange(snapshot.CardTypes.Concat(snapshot.Subtypes).Select(static type => type.ToLowerInvariant()));
        if (snapshot.CardTypes.Any(static type => type is "Instant" or "Sorcery"))
        {
            phrases.Add("spell");
        }

        return [.. phrases.Distinct(StringComparer.Ordinal).Select(OracleGrammar.SpaceSeparated)];
    }

    /// <summary>Lowers one matched production; the switch over the closed lowering kinds is the only lowering code.</summary>
    private static OracleNode Lower(OracleMatch match, OracleSpan span, ImmutableArray<KeywordEntry> keywords, CatalogCardSnapshot snapshot)
    {
        var rule = match.Rule;
        var slots = match.Slots;
        return rule.Lowering switch
        {
            OracleLoweringKind.KeywordAbilities => LowerKeywords(match, span, keywords, snapshot.IsCreature),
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
            OracleLoweringKind.CreatureCharacteristics or OracleLoweringKind.BasicLandMana or OracleLoweringKind.PermanentCard or OracleLoweringKind.LandCard =>
                throw new InvalidOperationException("Lowering " + OracleGrammar.NameOf(rule.Lowering) + " belongs to a characteristic rule, not production " + rule.Id + "."),
            _ => throw new ArgumentOutOfRangeException(nameof(match), rule.Lowering, null),
        };
    }

    /// <summary>
    /// A keyword line: each distinct keyword lowers by its table entry, a combat keyword only on a
    /// creature card (otherwise it waits for <c>cap.type-changing</c>). The line is not lowerable when
    /// any keyword is not, naming the capabilities they wait for; a keyword the table lacks names none.
    /// </summary>
    private static OracleNode LowerKeywords(OracleMatch match, OracleSpan span, ImmutableArray<KeywordEntry> keywords, bool creature)
    {
        var abilities = ImmutableArray.CreateBuilder<CapabilityAbility>();
        var effects = ImmutableArray.CreateBuilder<CapabilityEffect>();
        var blocked = ImmutableArray.CreateBuilder<string>();
        var lowerable = true;
        foreach (var name in Slot(match.Slots, OracleSlotKind.KeywordList).Values.Distinct(StringComparer.Ordinal))
        {
            var entry = keywords.FirstOrDefault(entry => entry.Name == name);
            switch (entry?.Lowering)
            {
                case null:
                    lowerable = false;
                    break;
                case OracleKeywordLowering.NotLowerable:
                    lowerable = false;
                    blocked.AddRange(entry.Capabilities);
                    break;
                case OracleKeywordLowering.KeywordAbility when !creature:
                    lowerable = false;
                    blocked.Add(OracleGrammar.TypeChanging);
                    break;
                case OracleKeywordLowering.KeywordAbility:
                    abilities.Add(new KeywordAbility(name));
                    break;
                case OracleKeywordLowering.IndestructibleEffect:
                    effects.Add(new IndestructibleEffect());
                    break;
                case OracleKeywordLowering.NoRecords:
                    break;
                default:
                    throw new ArgumentOutOfRangeException(nameof(keywords), entry.Lowering, null);
            }
        }

        return lowerable
            ? Node(match, span, abilities.ToImmutable(), effects.ToImmutable())
            : NotLowerable(match, span, [.. blocked.Distinct(StringComparer.Ordinal)]);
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

        var lowerable = blocked.Count == 0;
        if (match.Slots.FirstOrDefault(static slot => slot.Slot == OracleSlotKind.Keyword) is { } keyword)
        {
            // Only a keyword the engine reads as a keyword ability can be granted to the host.
            var entry = keywords.FirstOrDefault(entry => entry.Name == keyword.Values[0]);
            if (entry?.Lowering == OracleKeywordLowering.KeywordAbility)
            {
                effects.Add(new KeywordModifierEffect("attached_host", "static", keyword.Values));
            }
            else
            {
                lowerable = false;
                blocked.AddRange(entry?.Capabilities ?? []);
            }
        }

        return lowerable ? Node(match, span, [], effects.ToImmutable()) : NotLowerable(match, span, [.. blocked.Distinct(StringComparer.Ordinal)]);
    }

    /// <summary>The keywords a node's keyword slots name that the keyword table lacks, in line order.</summary>
    private static ImmutableArray<string> UnlistedKeywords(OracleNode node, ImmutableArray<KeywordEntry> keywords) =>
    [
        .. node.Slots
            .Where(static slot => slot.Slot is OracleSlotKind.Keyword or OracleSlotKind.KeywordList)
            .SelectMany(static slot => slot.Values)
            .Where(name => !keywords.Any(entry => entry.Name == name))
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
