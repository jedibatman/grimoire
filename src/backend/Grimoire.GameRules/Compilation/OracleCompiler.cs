using System.Collections.Immutable;
using System.Globalization;
using Grimoire.GameRules.Canonical;
using Grimoire.GameRules.Capabilities;
using Grimoire.GameRules.Engine;
using Grimoire.GameRules.Snapshots;

namespace Grimoire.GameRules.Compilation;

/// <summary>
/// Compiles a card's stored Oracle text into a tree of ability nodes and lowers each node to
/// capability records. Its output grants nothing by itself: <c>CapabilityBundle.Decide</c> grants a
/// card's lowered records only when the support manifest's row for it is current and supported.
/// </summary>
internal static class OracleCompiler
{
    /// <summary>The characteristic rules that give a card its shape; a Complete card is claimed by exactly one.</summary>
    private static ImmutableArray<string> ShapeRules { get; } = [OracleGrammar.PermanentCard, OracleGrammar.BasicLandMana, OracleGrammar.SpellCard, OracleGrammar.LandCard];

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

        if (!CapabilityBuilders.StructurallyAuthored(snapshot))
        {
            return Failed(facts, grammar, [new CompilationReason(CompilationReasons.CatalogFactsInsufficient, 0, null, null, null)]);
        }

        var context = new OracleMatchContext(grammar.Keywords, SelfTypePhrases(snapshot), snapshot.Keywords);
        var basicLand = OracleCharacteristics.BasicLandMayApply(snapshot) ? grammar.CharacteristicRules.FirstOrDefault(static rule => rule.Id == OracleGrammar.BasicLandMana) : null;
        var basicLandApplies = false;

        // Spell productions are offered only to a card whose card types are exactly Instant or exactly Sorcery.
        ImmutableArray<GrammarRule> productions = OracleCharacteristics.SpellTyped(snapshot)
            ? grammar.Productions
            : [.. grammar.Productions.Where(static rule => rule.NodeKind != OracleNodeKind.Spell)];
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

                var matches = OracleMatcher.Matches(productions, line, context);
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
        var rules = Rules(grammar, snapshot, basicLandApplies, allNodes);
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
            DigestOf(grammar),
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
        new(facts.OracleCardId, OracleGrammar.ParserVersion, DigestOf(grammar), CompilationOutcome.Failed, CompilationReason.Ordered(reasons), [], [], null);

    /// <summary>The grammar's digest, computed once for the starter grammar, which every catalog card compiles under.</summary>
    private static string DigestOf(Grammar grammar) => ReferenceEquals(grammar, OracleGrammar.Starter) ? OracleCompilation.GrammarDigest : grammar.Digest;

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
    private static ImmutableArray<OracleRuleApplication> Rules(Grammar grammar, CatalogCardSnapshot snapshot, bool basicLandApplies, ImmutableArray<OracleNode> nodes)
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
                    rules.Add(new OracleRuleApplication(rule.Id, [CapabilityBuilders.TapFor([.. snapshot.ProducedManaColors.Select(static color => CapabilityBuilders.Mana(color))])], []));
                    break;
                case OracleLoweringKind.PermanentCard when OracleCharacteristics.PermanentCardApplies(snapshot):
                    rules.Add(new OracleRuleApplication(rule.Id, [], []));
                    break;
                case OracleLoweringKind.LandCard when OracleCharacteristics.LandCardApplies(snapshot):
                    rules.Add(new OracleRuleApplication(rule.Id, [], []));
                    break;
                case OracleLoweringKind.LegendaryPermanent when OracleCharacteristics.LegendaryPermanentApplies(snapshot):
                    rules.Add(new OracleRuleApplication(rule.Id, [], []));
                    break;
                case OracleLoweringKind.SpellCard when OracleCharacteristics.SpellCardApplies(snapshot) && nodes.Any(static node => node.Kind == OracleNodeKind.Spell):
                    // The shape is claimed after matching: a spell production must have read a line.
                    rules.Add(new OracleRuleApplication(rule.Id, [], []));
                    break;
                case OracleLoweringKind.LandTypeMana when OracleCharacteristics.LandTypeManaApplies(snapshot):
                    var colors = OracleCharacteristics.LandTypeColors(snapshot);
                    rules.Add(new OracleRuleApplication(
                        rule.Id,
                        [CapabilityBuilders.TapFor(colors is [var color] ? CapabilityBuilders.Mana(color) : CapabilityBuilders.ChoiceOf(colors))],
                        []));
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
        abilities.AddRange(CapabilityBuilders.Distinct(snapshot.Keywords.Select(static keyword => keyword.ToLowerInvariant()))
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

        var modifierKeywords = CapabilityBuilders.Distinct(nodeEffects.OfType<KeywordModifierEffect>().SelectMany(static effect => effect.AddKeywords));
        if (!modifierKeywords.IsEmpty)
        {
            effects.Add(new KeywordModifierEffect("attached_host", "static", modifierKeywords));
        }

        effects.AddRange(rules.SelectMany(static rule => rule.Effects));
        effects.AddRange(nodeEffects.Where(static effect => effect is not (AttachmentEffect or PowerToughnessModifierEffect or KeywordModifierEffect)));
        return CapabilityBuilders.Supported(snapshot, abilities.ToImmutable(), effects.ToImmutable());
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
        CapabilityBundle.FromCapabilities(ImmutableArray.Create(capability), default)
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
            OracleLoweringKind.ActivatedMana => LowerMana(match, span, null, []),
            OracleLoweringKind.ActivatedManaLandCount => Amount(slots) is { } lands
                ? LowerMana(match, span, new LandCountCondition(lands), [])
                : NotLowerable(match, span, [OracleGrammar.XCosts]),
            OracleLoweringKind.ActivatedManaSelfDamage => LowerMana(match, span, null, [new DamageEffect(1, null, "controller")]),
            OracleLoweringKind.ActivatedDraw => LowerActivated(match, span, new DrawCardsEffect(Count(slots), false, "controller", null)),
            OracleLoweringKind.ActivatedScry => LowerActivated(match, span, new ScryEffect(1)),
            OracleLoweringKind.ActivatedSearchBasicLand => slots.Any(static slot => slot.Slot == OracleSlotKind.Amount) && Amount(slots) is null
                ? NotLowerable(match, span, [OracleGrammar.XCosts])
                : LowerActivated(
                    match,
                    span,
                    new SearchLibraryToBattlefieldEffect(
                        new SearchSelector("basic_land", []),
                        true,
                        true,
                        Amount(slots) is { } untapAt ? new LandCountCondition(untapAt) : null)),
            OracleLoweringKind.ActivatedFetch => LowerActivated(
                match,
                span,
                new SearchLibraryToBattlefieldEffect(new SearchSelector("land_subtype", Slot(slots, OracleSlotKind.LandSubtypes).Values), false, true, null)),
            OracleLoweringKind.ActivatedUntapArtifact => LowerActivated(match, span, new UntapEffect("artifact")),
            OracleLoweringKind.Cycling => LowerCycling(match, span),
            OracleLoweringKind.SelfEntersScry => Node(match, span, [new TriggeredAbility("enters_battlefield", "self", new ScryEffect(1))], []),
            OracleLoweringKind.SelfEntersExileGraveyard => Node(match, span, [new TriggeredAbility("enters_battlefield", "self", new ExileGraveyardEffect("player"))], []),
            OracleLoweringKind.EntersTapped => Node(match, span, [], [new EntersTappedEffect()]),
            OracleLoweringKind.EntersTappedUnlessControlSubtype =>
                Node(match, span, [], [new EntersTappedUnlessControllerControlsLandSubtypeEffect(Slot(slots, OracleSlotKind.LandSubtypes).Values)]),
            OracleLoweringKind.EntersTappedUnlessBasicLands => WithAmount(match, span, static amount => new EntersTappedUnlessControllerControlsBasicLandsEffect(amount)),
            OracleLoweringKind.EntersTappedUnlessOtherLands => WithAmount(match, span, static amount => new EntersTappedUnlessControllerControlsOtherLandsEffect(amount)),
            OracleLoweringKind.EntersTappedUnlessOpponentsLands => WithAmount(match, span, static amount => new EntersTappedUnlessOpponentsControlLandsEffect(amount)),
            OracleLoweringKind.EntersPayLifeOrTapped => WithAmount(match, span, static amount => new EntersTappedUnlessPaysLifeEffect(amount)),
            OracleLoweringKind.EntersRevealOrTapped =>
                Node(match, span, [], [new EntersTappedUnlessRevealsLandSubtypeEffect(Slot(slots, OracleSlotKind.LandSubtypes).Values)]),
            OracleLoweringKind.NoMaximumHandSize => Node(match, span, [], [new NoMaximumHandSizeEffect()]),
            OracleLoweringKind.CostReduction => Node(
                match,
                span,
                [],
                [new CostReductionEffect(match.Variant == 0 ? "controller_artifact_spells" : "controller_aura_spells", 1)]),
            OracleLoweringKind.StaticUntapArtifacts => Node(match, span, [], [new StaticUntapEffect("controller_artifacts", "each_other_player_untap_step")]),
            OracleLoweringKind.SpellDestroyTarget => Node(match, span, [], [new DestroyEffect(OracleGrammar.DestroyTargets[match.Variant].Target)]),
            OracleLoweringKind.SpellExileTarget => Node(match, span, [], [new ExileEffect(OracleGrammar.ExileTargets[match.Variant].Target, null)]),
            OracleLoweringKind.SpellDestroyTargetLoseLife => WithAmount(
                match,
                span,
                amount => [new DestroyEffect(OracleGrammar.DestroyTargets[match.Variant].Target), new LoseLifeEffect(amount, "controller")]),
            OracleLoweringKind.SpellExileTargetLoseLife => WithAmount(
                match,
                span,
                amount => [new ExileEffect(OracleGrammar.ExileTargets[match.Variant].Target, null), new LoseLifeEffect(amount, "controller")]),
            OracleLoweringKind.SpellExileControllerGainsLife => Node(match, span, [], [new ExileEffect("creature", "power")]),
            OracleLoweringKind.SpellCounterTarget => Node(match, span, [], [new CounterSpellEffect("spell")]),
            OracleLoweringKind.SpellDamageAnyTarget => WithAmount(match, span, static amount => [new DamageEffect(amount, "any_target", null)]),
            OracleLoweringKind.SpellDraw => Node(match, span, [], [new DrawCardsEffect(Count(slots), false, "controller", null)]),
            OracleLoweringKind.SpellDrawLoseLife => WithAmount(
                match,
                span,
                amount => [new DrawCardsEffect(Count(slots), false, "controller", null), new LoseLifeEffect(amount, "controller")]),
            OracleLoweringKind.SpellYouAndOpponentDraw => Node(
                match,
                span,
                [],
                [new DrawCardsEffect(Count(slots), false, "controller", null), new DrawCardsEffect(Count(slots), false, "target_player", "opponent_player")]),
            // X lowers here, into the draw record's X field.
            OracleLoweringKind.SpellTargetPlayerDrawsX => Node(
                match,
                span,
                [],
                [Amount(slots) is { } cards ? new DrawCardsEffect(cards, false, "target_player", "player") : new DrawCardsEffect(0, true, "target_player", "player")]),
            OracleLoweringKind.SpellDestroyAllCreatures => Node(match, span, [], [new DestroyAllCreaturesEffect("all_creatures", null, null)]),
            OracleLoweringKind.SpellDestroyAllCreaturesGainLife => WithAmount(match, span, static amount => [new DestroyAllCreaturesEffect("all_creatures", amount, null)]),
            OracleLoweringKind.SpellDestroyUnenchantedCreatures => Node(match, span, [], [new DestroyAllCreaturesEffect("unenchanted_creatures", null, "prevented")]),
            OracleLoweringKind.SpellDamageEachCreatureByCount => Node(match, span, [], [new DynamicDamageEffect("creatures_on_battlefield", "all_creatures")]),
            OracleLoweringKind.SpellSearchLandSubtype => Node(
                match,
                span,
                [],
                [new SearchLibraryToBattlefieldEffect(new SearchSelector("land_subtype", Slot(slots, OracleSlotKind.LandSubtypes).Values), false, true, null)]),
            OracleLoweringKind.CreatureCharacteristics or OracleLoweringKind.BasicLandMana or OracleLoweringKind.PermanentCard or OracleLoweringKind.LandCard or OracleLoweringKind.LegendaryPermanent or OracleLoweringKind.LandTypeMana or OracleLoweringKind.SpellCard =>
                throw new InvalidOperationException("Lowering " + OracleGrammar.NameOf(rule.Lowering) + " belongs to a characteristic rule, not production " + rule.Id + "."),
            _ => throw new ArgumentOutOfRangeException(nameof(match), rule.Lowering, null),
        };
    }

    /// <summary>
    /// A mana ability. The cost is a tap, a mana payment, and life, in any combination; a sacrifice or
    /// a commander-colors life payment has no mana-ability record. A single hybrid symbol as the whole
    /// mana payment expands, as the filter lands do, to one ability per hybrid color and output group,
    /// each group's colors grouped and in ordinal order. Otherwise one fixed group adds its colors in
    /// printed order with their counts, and a choice of single symbols adds one of them.
    /// </summary>
    private static OracleNode LowerMana(OracleMatch match, OracleSpan span, LandCountCondition? condition, ImmutableArray<CapabilityEffect> effects)
    {
        var cost = ParseCost(match.Slots);
        if (cost.HasX)
        {
            return NotLowerable(match, span, [OracleGrammar.XCosts]);
        }

        if (!cost.Valid || cost.Sacrifice || cost.CommanderLife)
        {
            return NotLowerable(match, span, []);
        }

        var output = Slot(match.Slots, OracleSlotKind.ManaOutput).Values;
        if (!cost.Hybrid.IsEmpty)
        {
            ImmutableArray<string> groups = output[0] switch
            {
                "fixed" or "choice" => output[1..],
                _ => [],
            };
            if (groups.IsEmpty)
            {
                return NotLowerable(match, span, []);
            }

            var expanded = ImmutableArray.CreateBuilder<CapabilityAbility>();
            foreach (var color in cost.Hybrid)
            {
                foreach (var group in groups)
                {
                    ImmutableArray<ManaProduction> grouped =
                    [
                        .. group.Select(static symbol => symbol.ToString())
                            .GroupBy(static symbol => symbol, StringComparer.Ordinal)
                            .OrderBy(static grouping => grouping.Key, StringComparer.Ordinal)
                            .Select(static grouping => CapabilityBuilders.Mana(grouping.Key, grouping.Count())),
                    ];
                    expanded.Add(new ManaAbility(new ManaAbilityCost(cost.Tap, OneOf(color), cost.Life), grouped, condition, effects));
                }
            }

            return Node(match, span, expanded.ToImmutable(), []);
        }

        ImmutableArray<ManaProduction>? production = output switch
        {
            ["commander_identity_choice"] => [CapabilityBuilders.Mana("commander_identity_choice")],
            ["opponent_land_choice"] => [CapabilityBuilders.Mana("opponent_land_choice")],
            ["fixed", var group] =>
            [
                .. group.Select(static symbol => symbol.ToString())
                    .GroupBy(static symbol => symbol, StringComparer.Ordinal)
                    .Select(static grouping => CapabilityBuilders.Mana(grouping.Key, grouping.Count())),
            ],
            ["choice", .. var groups] when groups.All(static group => group.Length == 1) => [CapabilityBuilders.ChoiceOf([.. groups])],
            _ => null,
        };
        return production is { } produces
            ? Node(match, span, [new ManaAbility(new ManaAbilityCost(cost.Tap, cost.Mana, cost.Life), produces, condition, effects)], [])
            : NotLowerable(match, span, []);
    }

    /// <summary>A non-mana ability activated from the battlefield, with the cost the line prints.</summary>
    private static OracleNode LowerActivated(OracleMatch match, OracleSpan span, CapabilityEffect effect)
    {
        var cost = ParseCost(match.Slots);
        if (cost.HasX)
        {
            return NotLowerable(match, span, [OracleGrammar.XCosts]);
        }

        return cost.Valid && cost.Hybrid.IsEmpty
            ? Node(match, span, [new ActivatedAbility(new ActivationCost(cost.Tap, cost.Sacrifice, false, cost.Mana, cost.Life, cost.CommanderLife), [effect], Zone.Battlefield)], [])
            : NotLowerable(match, span, []);
    }

    /// <summary>Cycling: a mana payment and discarding the card from hand to draw a card.</summary>
    private static OracleNode LowerCycling(OracleMatch match, OracleSpan span)
    {
        var cost = ParseCost(match.Slots);
        if (cost.HasX)
        {
            return NotLowerable(match, span, [OracleGrammar.XCosts]);
        }

        return cost is { Valid: true, Tap: false, Sacrifice: false, Life: null, CommanderLife: false, Mana: not null } && cost.Hybrid.IsEmpty
            ? Node(
                match,
                span,
                [new ActivatedAbility(new ActivationCost(false, false, true, cost.Mana, null, false), [new DrawCardsEffect(1, false, "controller", null)], Zone.Hand)],
                [])
            : NotLowerable(match, span, []);
    }

    /// <summary>A static effect whose amount the line prints; an <c>X</c> amount waits for <c>cap.x-costs</c>.</summary>
    private static OracleNode WithAmount(OracleMatch match, OracleSpan span, Func<long, CapabilityEffect> effect) =>
        WithAmount(match, span, amount => [effect(amount)]);

    /// <summary>Effects whose amount the line prints; an <c>X</c> amount waits for <c>cap.x-costs</c>.</summary>
    private static OracleNode WithAmount(OracleMatch match, OracleSpan span, Func<long, ImmutableArray<CapabilityEffect>> effects) =>
        Amount(match.Slots) is { } amount ? Node(match, span, [], effects(amount)) : NotLowerable(match, span, [OracleGrammar.XCosts]);

    /// <summary>The <c>amount</c> slot's value, or null when it is <c>X</c> or absent.</summary>
    private static long? Amount(ImmutableArray<OracleSlotValue> slots) =>
        slots.FirstOrDefault(static slot => slot.Slot == OracleSlotKind.Amount) is { Values: [var value] } &&
        long.TryParse(value, NumberStyles.None, CultureInfo.InvariantCulture, out var amount)
            ? amount
            : null;

    private static long Count(ImmutableArray<OracleSlotValue> slots) =>
        long.Parse(Slot(slots, OracleSlotKind.CardCount).Values[0], CultureInfo.InvariantCulture);

    /// <summary>
    /// A cost slot's parts, or a tap alone without one. It is invalid when a part repeats or a mana payment holds a symbol the
    /// cost record cannot hold; a lone two-color hybrid symbol is kept as its two colors.
    /// </summary>
    private static ParsedCost ParseCost(ImmutableArray<OracleSlotValue> slots)
    {
        // A production whose template prints the {T} cost itself has no cost slot.
        ImmutableArray<string> parts = slots.FirstOrDefault(static slot => slot.Slot == OracleSlotKind.Cost) is { } slot ? slot.Values : ["tap"];
        var cost = new ParsedCost(false, false, null, [], null, false, false, parts.Distinct(StringComparer.Ordinal).Count() == parts.Length);
        foreach (var part in parts)
        {
            if (part == "tap")
            {
                cost = cost with { Tap = true };
            }
            else if (part == "sacrifice")
            {
                cost = cost with { Sacrifice = true };
            }
            else if (part == "life:commander_colors")
            {
                cost = cost with { CommanderLife = true };
            }
            else if (part.StartsWith("life:", StringComparison.Ordinal))
            {
                cost = cost with { Life = long.Parse(part["life:".Length..], CultureInfo.InvariantCulture) };
            }
            else if (part.StartsWith("mana:", StringComparison.Ordinal))
            {
                var symbols = part["mana:".Length..];
                if (symbols.Contains("{X}", StringComparison.Ordinal))
                {
                    cost = cost with { HasX = true };
                }
                else if (symbols is ['{', var first, '/', var second, '}'] && IsColor(first) && IsColor(second))
                {
                    cost = cost with { Hybrid = [first.ToString(), second.ToString()] };
                }
                else if (ManaPayment.TryParseCost(symbols, out var mana))
                {
                    cost = cost with { Mana = mana };
                }
                else
                {
                    cost = cost with { Valid = false };
                }
            }
        }

        return cost;
    }

    private static bool IsColor(char symbol) => symbol is 'W' or 'U' or 'B' or 'R' or 'G';

    private static Cost OneOf(string color) => color switch
    {
        "W" => new Cost { White = 1 },
        "U" => new Cost { Blue = 1 },
        "B" => new Cost { Black = 1 },
        "R" => new Cost { Red = 1 },
        "G" => new Cost { Green = 1 },
        _ => throw new ArgumentOutOfRangeException(nameof(color), color, "Not a colored mana symbol."),
    };

    /// <summary>An activated ability's cost parts as read from its <c>cost</c> slot.</summary>
    private sealed record ParsedCost(bool Tap, bool Sacrifice, Cost? Mana, ImmutableArray<string> Hybrid, long? Life, bool CommanderLife, bool HasX, bool Valid);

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
