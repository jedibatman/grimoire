using System.Collections.Immutable;
using Grimoire.GameRules.Canonical;
using Grimoire.GameRules.Compilation;
using Grimoire.GameRules.Snapshots;

namespace Grimoire.GameRules.Glossary;

/// <summary>One keyword rule of an edition, before duplicates are dropped.</summary>
internal sealed record KeywordRule(string Number, MechanicKind Kind, string Name, string NormalizedName);

/// <summary>
/// Derives the glossary's mechanics from a rules edition, the keyword alias table, and the Oracle
/// compiler's grammar, and searches them. Every keyword comparison lowers both sides with
/// <c>ToLowerInvariant</c> and compares ordinally (keyword equality).
/// </summary>
public static class MechanicGlossary
{
    /// <summary>The longest search query, in Unicode code points, after trimming.</summary>
    public const int MaxQueryCodePoints = 100;

    /// <summary>
    /// The glossary of an edition with text, in state <see cref="GlossaryRulesState.Available"/>.
    /// <paramref name="capabilities"/> is every taxonomy capability in taxonomy order, with its
    /// presence and rule anchors. A capability the grammar names that the list lacks counts as not
    /// present and sorts after the listed ones.
    /// </summary>
    public static MechanicGlossaryModel Build(GlossaryEdition edition, ImmutableArray<GlossaryCapability> capabilities) =>
        Build(edition, capabilities, KeywordAliases.All, OracleGrammar.Starter.Keywords, OracleGrammar.Starter.Productions);

    /// <summary>The same derivation over a given alias table, keyword table, and productions.</summary>
    internal static MechanicGlossaryModel Build(
        GlossaryEdition edition,
        ImmutableArray<GlossaryCapability> capabilities,
        ImmutableSortedDictionary<string, KeywordAlias> aliases,
        ImmutableArray<KeywordEntry> keywords,
        ImmutableArray<GrammarRule> productions)
    {
        ArgumentNullException.ThrowIfNull(edition);
        var rules = SourceOrder(edition.Rules);
        var taxonomy = TaxonomyIndex(capabilities);
        var keywordTable = KeywordTable(keywords);
        var declaring = DeclaringProductions(productions);
        var names = SortedKeyed.EmptySet();
        var identifiers = SortedKeyed.EmptySet();
        var mechanics = ImmutableArray.CreateBuilder<Mechanic>();
        foreach (var keywordRule in KeywordRules(rules))
        {
            if (names.Contains(keywordRule.NormalizedName))
            {
                continue;
            }

            names = names.Add(keywordRule.NormalizedName);
            var id = Identifier(keywordRule.NormalizedName);
            if (identifiers.Contains(id))
            {
                id = id + "-" + keywordRule.Number.Replace('.', '-');
            }

            identifiers = identifiers.Add(id);
            mechanics.Add(Derive(keywordRule, id, rules, capabilities, taxonomy, aliases, keywordTable, declaring));
        }

        return new MechanicGlossaryModel(GlossaryRulesState.Available, edition.Ruleset, mechanics.ToImmutable());
    }

    /// <summary>An empty glossary that names why it has no mechanics.</summary>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="state"/> is <see cref="GlossaryRulesState.Available"/>.</exception>
    public static MechanicGlossaryModel Empty(GlossaryRulesState state, RulesetManifest? ruleset)
    {
        if (state == GlossaryRulesState.Available)
        {
            throw new ArgumentOutOfRangeException(nameof(state), state, "An available glossary is built from an edition.");
        }

        return new MechanicGlossaryModel(state, ruleset, []);
    }

    /// <summary>Whether a query, trimmed, has at most <see cref="MaxQueryCodePoints"/> code points; no query is valid.</summary>
    public static bool IsQueryValid(string? query) => CodePoints((query ?? string.Empty).Trim()) <= MaxQueryCodePoints;

    /// <summary>
    /// The mechanics of the given kind and engine status (null for any) that match a query, ordered
    /// by match kind, then exact name before name prefix before other matches, then by lowered
    /// name. Without a query (null or blank), every such mechanic by lowered name, with no match kind.
    /// </summary>
    /// <exception cref="ArgumentException">The query is longer than <see cref="MaxQueryCodePoints"/> code points.</exception>
    public static ImmutableArray<MechanicMatch> Search(MechanicGlossaryModel model, string? query, MechanicKind? kind, MechanicEngineStatus? status)
    {
        ArgumentNullException.ThrowIfNull(model);
        if (!IsQueryValid(query))
        {
            throw new ArgumentException("The query is longer than 100 code points.", nameof(query));
        }

        var filtered = model.Mechanics.Where(mechanic =>
            (kind is null || mechanic.Kind == kind) && (status is null || mechanic.EngineStatus == status));
        var trimmed = (query ?? string.Empty).Trim();
        if (trimmed.Length == 0)
        {
            return [.. StableSort.ByOrdinal(filtered, static mechanic => mechanic.NormalizedName).Select(static mechanic => new MechanicMatch(mechanic, null))];
        }

        var lowered = Key(trimmed);
        var number = RuleNumberForm(lowered);
        var matched = filtered
            .Select(mechanic => (Mechanic: mechanic, Kind: MatchOf(mechanic, lowered, number)))
            .Where(static pair => pair.Kind is not null)
            .Select(static pair => new MechanicMatch(pair.Mechanic, pair.Kind));
        var byName = StableSort.ByOrdinal(matched, static match => match.Mechanic.NormalizedName);
        var byRank = StableSort.By(byName, match => NameRank(match, lowered), StableSort.Integers);
        return StableSort.By(byRank, static match => (int)match.Match!.Value, StableSort.Integers);
    }

    /// <summary>Keyword equality's key: the keyword lowered with <c>ToLowerInvariant</c>.</summary>
    internal static string Key(string keyword) => keyword.ToLowerInvariant();

    /// <summary>
    /// The normalized name with every run of characters other than ASCII letters and digits replaced
    /// by one hyphen, and hyphens trimmed from both ends.
    /// </summary>
    internal static string Identifier(string normalizedName)
    {
        var builder = new System.Text.StringBuilder(normalizedName.Length);
        var pendingHyphen = false;
        foreach (var character in normalizedName)
        {
            if (char.IsAsciiLetterLower(character) || char.IsAsciiDigit(character))
            {
                if (pendingHyphen && builder.Length > 0)
                {
                    builder.Append('-');
                }

                pendingHyphen = false;
                builder.Append(character);
            }
            else
            {
                pendingHyphen = true;
            }
        }

        return builder.ToString();
    }

    /// <summary>
    /// Every keyword rule (<c>701.N</c> or <c>702.N</c>, <c>N</c> of 2 or more) of rules in source
    /// order, duplicates included.
    /// </summary>
    internal static ImmutableArray<KeywordRule> KeywordRules(IEnumerable<GlossaryEditionRule> rules) =>
    [
        .. rules
            .Select(static rule => (Rule: rule, Kind: KeywordKind(rule.Number)))
            .Where(static pair => pair.Kind is not null)
            .Select(static pair => new KeywordRule(pair.Rule.Number, pair.Kind!.Value, NameOf(pair.Rule.Body), Key(NameOf(pair.Rule.Body)))),
    ];

    /// <summary>Rules ordered by order position, keeping the first rule of each number.</summary>
    internal static ImmutableArray<GlossaryEditionRule> SourceOrder(ImmutableArray<GlossaryEditionRule> rules)
    {
        var seen = SortedKeyed.EmptySet();
        var kept = ImmutableArray.CreateBuilder<GlossaryEditionRule>();
        foreach (var rule in StableSort.By(rules, static rule => rule.OrderIndex, LongOrder.Instance))
        {
            if (!seen.Contains(rule.Number))
            {
                seen = seen.Add(rule.Number);
                kept.Add(rule);
            }
        }

        return kept.ToImmutable();
    }

    private static Mechanic Derive(
        KeywordRule keywordRule,
        string id,
        ImmutableArray<GlossaryEditionRule> rules,
        ImmutableArray<GlossaryCapability> capabilities,
        ImmutableSortedDictionary<string, int> taxonomy,
        ImmutableSortedDictionary<string, KeywordAlias> aliases,
        ImmutableSortedDictionary<string, KeywordEntry> keywordTable,
        ImmutableSortedDictionary<string, ImmutableArray<GrammarRule>> declaring)
    {
        var subtree = rules.Where(rule => InSubtree(rule.Number, keywordRule.Number)).ToImmutableArray();
        var numbers = SortedKeyed.SetFrom(subtree.Select(static rule => rule.Number));
        var catalogKeywords = aliases
            .Where(pair => Key(pair.Value.Mechanic) == keywordRule.NormalizedName && pair.Key != keywordRule.NormalizedName)
            .Select(static pair => pair.Value.Form)
            .Prepend(keywordRule.Name)
            .ToImmutableArray();
        var lowered = SortedKeyed.SetFrom(catalogKeywords.Select(Key));

        var entries = lowered.Where(keywordTable.ContainsKey).Select(key => keywordTable[key]).ToImmutableArray();
        var producers = lowered.Where(declaring.ContainsKey).SelectMany(key => declaring[key]).ToImmutableArray();
        var anchored = capabilities.Where(capability => capability.Rules.Any(numbers.Contains)).Select(static capability => capability.Id);
        var ids = SortedKeyed.SetFrom(entries.SelectMany(static entry => entry.Capabilities)
            .Concat(producers.SelectMany(static production => production.Capabilities))
            .Concat(anchored));
        var present = SortedKeyed.SetFrom(capabilities.Where(static capability => capability.Present).Select(static capability => capability.Id));
        var ordered = StableSort.By(ids, capability => taxonomy.TryGetValue(capability, out var index) ? index : int.MaxValue, StableSort.Integers)
            .Select(capability => new MechanicCapability(capability, present.Contains(capability)))
            .ToImmutableArray();

        var recognition =
            entries.Any(static entry => entry.Lowerable) || !producers.IsEmpty ? MechanicParserRecognition.Lowerable
            : !entries.IsEmpty ? MechanicParserRecognition.Recognized
            : MechanicParserRecognition.CatalogOnly;

        var mechanicRules = subtree
            .Select(rule => new MechanicRule(rule.Number, Depth(rule.Number, keywordRule.Number), rule.Body, rule.Examples))
            .ToImmutableArray();
        return new Mechanic
        {
            Id = id,
            Name = keywordRule.Name,
            Kind = keywordRule.Kind,
            RuleNumber = keywordRule.Number,
            CatalogKeywords = catalogKeywords,
            Rules = mechanicRules,
            Capabilities = ordered,
            ParserRecognition = recognition,
            EngineStatus = StatusOf(ordered, recognition),
            LoweredKeywords = [.. lowered],
            LoweredTexts = [.. mechanicRules.SelectMany(static rule => rule.Examples.Prepend(rule.Text)).Select(Key)],
        };
    }

    private static MechanicEngineStatus StatusOf(ImmutableArray<MechanicCapability> capabilities, MechanicParserRecognition recognition)
    {
        if (capabilities.IsEmpty)
        {
            return recognition == MechanicParserRecognition.Lowerable ? MechanicEngineStatus.NoCapabilityNeeded : MechanicEngineStatus.NotImplemented;
        }

        var present = capabilities.Count(static capability => capability.Present);
        return present == capabilities.Length ? MechanicEngineStatus.Implemented
            : present > 0 ? MechanicEngineStatus.Partial
            : MechanicEngineStatus.NotImplemented;
    }

    private static MechanicMatchKind? MatchOf(Mechanic mechanic, string query, string? number)
    {
        if (mechanic.NormalizedName.Contains(query, StringComparison.Ordinal))
        {
            return MechanicMatchKind.Name;
        }

        if (mechanic.LoweredKeywords.Any(keyword => keyword.Contains(query, StringComparison.Ordinal)))
        {
            return MechanicMatchKind.Keyword;
        }

        if (number is not null && (Ancestors(mechanic.RuleNumber).Contains(number) || mechanic.Rules.Any(rule => rule.Number == number)))
        {
            return MechanicMatchKind.RuleNumber;
        }

        return mechanic.LoweredTexts.Any(text => text.Contains(query, StringComparison.Ordinal)) ? MechanicMatchKind.RuleText : null;
    }

    /// <summary>0 for an exact name match, 1 for a name prefix, and 2 for every other match.</summary>
    private static int NameRank(MechanicMatch match, string query) =>
        match.Match != MechanicMatchKind.Name ? 2
        : match.Mechanic.NormalizedName == query ? 0
        : match.Mechanic.NormalizedName.StartsWith(query, StringComparison.Ordinal) ? 1
        : 2;

    /// <summary>A keyword rule's top-level rule and section, such as <c>702</c> and <c>7</c> for <c>702.9</c>.</summary>
    private static ImmutableSortedSet<string> Ancestors(string number)
    {
        var top = number[..number.IndexOf('.', StringComparison.Ordinal)];
        return SortedKeyed.SetFrom([top, top[..1]]);
    }

    /// <summary>
    /// The query as a rule number when it has that form: digits, then any number of a period and
    /// digits, then at most one lowercase letter, with one optional trailing period removed.
    /// </summary>
    private static string? RuleNumberForm(string query)
    {
        var number = query.EndsWith('.') ? query[..^1] : query;
        var index = 0;
        while (true)
        {
            var start = index;
            while (index < number.Length && char.IsAsciiDigit(number[index]))
            {
                index++;
            }

            if (index == start)
            {
                return null;
            }

            if (index < number.Length && number[index] == '.')
            {
                index++;
                continue;
            }

            if (index < number.Length && char.IsAsciiLetterLower(number[index]))
            {
                index++;
            }

            return index == number.Length ? number : null;
        }
    }

    /// <summary>The kind of a keyword rule number, or null for any other number.</summary>
    private static MechanicKind? KeywordKind(string number)
    {
        var kind = number.StartsWith("701.", StringComparison.Ordinal) ? MechanicKind.KeywordAction
            : number.StartsWith("702.", StringComparison.Ordinal) ? MechanicKind.KeywordAbility
            : (MechanicKind?)null;
        var rest = number[Math.Min(4, number.Length)..];
        if (kind is null || rest.Length == 0 || !rest.All(char.IsAsciiDigit) || rest[0] == '0')
        {
            return null;
        }

        return rest.Length > 1 || rest[0] >= '2' ? kind : null;
    }

    /// <summary>A keyword rule's name: its first line, trimmed, with one trailing period removed.</summary>
    private static string NameOf(string body)
    {
        var newline = body.IndexOf('\n', StringComparison.Ordinal);
        var name = (newline < 0 ? body : body[..newline]).Trim();
        return name.EndsWith('.') ? name[..^1] : name;
    }

    private static bool InSubtree(string number, string root) =>
        number == root ||
        (number.Length > root.Length &&
         number.StartsWith(root, StringComparison.Ordinal) &&
         (number[root.Length] == '.' || char.IsAsciiLetterLower(number[root.Length])));

    /// <summary>0 for the keyword rule, and one more than the periods below it for every other rule.</summary>
    private static int Depth(string number, string root) =>
        number == root ? 0 : 1 + number[root.Length..].Count(static character => character == '.');

    private static int CodePoints(string text) => text.Count(static character => !char.IsLowSurrogate(character));

    private static ImmutableSortedDictionary<string, int> TaxonomyIndex(ImmutableArray<GlossaryCapability> capabilities)
    {
        var builder = SortedKeyed.Builder<int>();
        for (var index = 0; index < capabilities.Length; index++)
        {
            if (!builder.ContainsKey(capabilities[index].Id))
            {
                builder.Add(capabilities[index].Id, index);
            }
        }

        return builder.ToImmutable();
    }

    private static ImmutableSortedDictionary<string, KeywordEntry> KeywordTable(ImmutableArray<KeywordEntry> keywords)
    {
        var builder = SortedKeyed.Builder<KeywordEntry>();
        foreach (var entry in keywords)
        {
            var key = Key(entry.Name);
            if (!builder.ContainsKey(key))
            {
                builder.Add(key, entry);
            }
        }

        return builder.ToImmutable();
    }

    private static ImmutableSortedDictionary<string, ImmutableArray<GrammarRule>> DeclaringProductions(ImmutableArray<GrammarRule> productions)
    {
        var builder = SortedKeyed.Builder<ImmutableArray<GrammarRule>>();
        foreach (var production in productions)
        {
            foreach (var key in SortedKeyed.SetFrom(production.KeywordFacts.Select(Key)))
            {
                builder[key] = builder.TryGetValue(key, out var existing) ? existing.Add(production) : [production];
            }
        }

        return builder.ToImmutable();
    }

    /// <summary>Ascending order of 64-bit integers, named so no sort falls back to a default comparer.</summary>
    private sealed class LongOrder : IComparer<long>
    {
        public static LongOrder Instance { get; } = new();

        public int Compare(long x, long y) => x.CompareTo(y);
    }
}
