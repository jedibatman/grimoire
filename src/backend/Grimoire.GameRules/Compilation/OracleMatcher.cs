using System.Collections.Immutable;
using System.Globalization;
using System.Text;

namespace Grimoire.GameRules.Compilation;

/// <summary>One rule that matched a whole line: the rule, the variant that matched first, and its slot values.</summary>
internal sealed record OracleMatch(GrammarRule Rule, int Variant, ImmutableArray<OracleSlotValue> Slots);

/// <summary>What slot matching needs to know about the card: the keyword table, its self-type phrases, and its catalog keywords.</summary>
/// <param name="Keywords">The grammar's keyword table.</param>
/// <param name="SelfTypePhrases">
/// The phrases a <c>self</c> slot accepts after <c>this</c>, each as lowercase words: every card type
/// and subtype on the card's own type line, and <c>spell</c> on an instant or sorcery.
/// </param>
/// <param name="CatalogKeywords">The card's catalog keywords, which the keyword slot also accepts.</param>
internal sealed record OracleMatchContext(ImmutableArray<KeywordEntry> Keywords, ImmutableArray<ImmutableArray<string>> SelfTypePhrases, ImmutableArray<string> CatalogKeywords)
{
    /// <summary>A context with the keyword table alone: no self-type phrase and no catalog keyword.</summary>
    public OracleMatchContext(ImmutableArray<KeywordEntry> keywords)
        : this(keywords, [], [])
    {
    }

    /// <summary>The keywords the keyword slot accepts: the table's entries, then each catalog keyword the table lacks, lowercased.</summary>
    public ImmutableArray<(string Name, ImmutableArray<string> Words)> AcceptedKeywords { get; } = Accepted(keywords: Keywords, catalog: CatalogKeywords);

    private static ImmutableArray<(string Name, ImmutableArray<string> Words)> Accepted(ImmutableArray<KeywordEntry> keywords, ImmutableArray<string> catalog)
    {
        var accepted = ImmutableArray.CreateBuilder<(string Name, ImmutableArray<string> Words)>();
        accepted.AddRange(keywords.Select(static entry => (entry.Name, entry.Words)));
        foreach (var keyword in catalog.IsDefault ? [] : catalog)
        {
            var name = keyword.ToLowerInvariant();
            if (name.Length > 0 && !accepted.Any(entry => entry.Name == name))
            {
                accepted.Add((name, OracleGrammar.SpaceSeparated(name)));
            }
        }

        return accepted.ToImmutable();
    }
}

/// <summary>
/// Matches whole ability lines against rule templates and renders matches back to text. Literals
/// compare by token class and lowercased text; slots match their closed shapes. A rule matches a
/// line when any of its variants covers every token; its first such variant is the one recorded.
/// </summary>
internal static class OracleMatcher
{
    /// <summary>Every rule that matches the whole line, in declared order.</summary>
    public static ImmutableArray<OracleMatch> Matches(ImmutableArray<GrammarRule> rules, OracleLine line, OracleMatchContext context)
    {
        ArgumentNullException.ThrowIfNull(line);
        ArgumentNullException.ThrowIfNull(context);
        var matches = ImmutableArray.CreateBuilder<OracleMatch>();
        foreach (var rule in rules)
        {
            if (Match(rule, line, context) is { } match)
            {
                matches.Add(match);
            }
        }

        return matches.ToImmutable();
    }

    /// <summary>The rule's first variant that matches the whole line, or null.</summary>
    public static OracleMatch? Match(GrammarRule rule, OracleLine line, OracleMatchContext context)
    {
        ArgumentNullException.ThrowIfNull(rule);
        ArgumentNullException.ThrowIfNull(line);
        for (var variant = 0; variant < rule.Variants.Length; variant++)
        {
            if (MatchFrom(rule.Variants[variant], 0, line.Tokens, 0, [], context) is { } slots)
            {
                return new OracleMatch(rule, variant, slots);
            }
        }

        return null;
    }

    /// <summary>
    /// The line a match renders to: literals as written, slots as printed, one space between tokens
    /// except before <c>,</c>, <c>.</c>, <c>:</c>, and a possessive, and the first character
    /// capitalized when it is a letter.
    /// </summary>
    public static string Render(GrammarRule rule, int variant, ImmutableArray<OracleSlotValue> slots)
    {
        ArgumentNullException.ThrowIfNull(rule);
        var text = new StringBuilder();
        var slot = 0;
        foreach (var element in rule.Variants[variant])
        {
            if (element.Slot is not null)
            {
                foreach (var token in slots[slot].Printed)
                {
                    Append(text, token.Class, token.Text);
                }

                slot++;
            }
            else
            {
                Append(text, element.LiteralClass!.Value, element.Literal!);
            }
        }

        CapitalizeFirstLetter(text);
        return text.ToString();
    }

    /// <summary>Whether the rendered line tokenizes back to the line's own tokens, compared on class and printed text.</summary>
    public static bool RoundTrips(OracleLine line, string rendered, ImmutableArray<string> selfNames)
    {
        ArgumentNullException.ThrowIfNull(line);
        var face = OracleNormalizer.Normalize(rendered, selfNames);
        return face.Failure is null && face.Lines.Length == 1 && OracleTokens.SameText(line.Tokens, face.Lines[0].Tokens);
    }

    /// <summary>Capitalizes the first letter outside a brace symbol, so a line opening with <c>{T}</c> is unchanged.</summary>
    private static void CapitalizeFirstLetter(StringBuilder text)
    {
        var inSymbol = false;
        for (var index = 0; index < text.Length; index++)
        {
            var character = text[index];
            if (character == '{' || character == '}')
            {
                inSymbol = character == '{';
            }
            else if (!inSymbol && char.IsLetter(character))
            {
                text[index] = char.ToUpperInvariant(character);
                return;
            }
        }
    }

    private static void Append(StringBuilder text, OracleTokenClass tokenClass, string printed)
    {
        var joined = tokenClass == OracleTokenClass.Possessive ||
            (tokenClass == OracleTokenClass.Punctuation && printed is "," or "." or ":");
        if (text.Length > 0 && !joined)
        {
            text.Append(' ');
        }

        text.Append(printed);
    }

    /// <summary>Backtracking over each slot's candidate lengths; the first assignment that covers the line wins.</summary>
    private static ImmutableArray<OracleSlotValue>? MatchFrom(
        ImmutableArray<TemplateElement> template,
        int element,
        ImmutableArray<OracleToken> tokens,
        int at,
        ImmutableArray<OracleSlotValue> filled,
        OracleMatchContext context)
    {
        if (element == template.Length)
        {
            return at == tokens.Length ? filled : null;
        }

        var current = template[element];
        if (current.Slot is not { } slot)
        {
            return at < tokens.Length && tokens[at].Class == current.LiteralClass &&
                string.Equals(tokens[at].Lowered, current.Literal!.ToLowerInvariant(), StringComparison.Ordinal)
                ? MatchFrom(template, element + 1, tokens, at + 1, filled, context)
                : null;
        }

        foreach (var (length, values) in Candidates(slot, tokens, at, context))
        {
            var value = new OracleSlotValue(slot, tokens.Slice(at, length), values);
            if (MatchFrom(template, element + 1, tokens, at + length, filled.Add(value), context) is { } result)
            {
                return result;
            }
        }

        return null;
    }

    /// <summary>The token counts a slot can cover at <paramref name="at"/>, each with its values, shortest first.</summary>
    private static ImmutableArray<(int Length, ImmutableArray<string> Values)> Candidates(
        OracleSlotKind slot,
        ImmutableArray<OracleToken> tokens,
        int at,
        OracleMatchContext context) => slot switch
        {
            OracleSlotKind.Keyword => KeywordCandidates(tokens, at, context.AcceptedKeywords),
            OracleSlotKind.KeywordList => KeywordListCandidates(tokens, at, context.AcceptedKeywords),
            OracleSlotKind.PtChange => at < tokens.Length && tokens[at].Class == OracleTokenClass.PtChange ? [(1, [])] : [],
            OracleSlotKind.CardCount => CardCountCandidates(tokens, at),
            OracleSlotKind.Self => SelfCandidates(tokens, at, context.SelfTypePhrases),
            OracleSlotKind.ManaSymbol => at < tokens.Length && tokens[at].Class == OracleTokenClass.Symbol &&
                tokens[at].Text.Length == 3 && OracleGrammar.ManaSymbolColors.Contains(tokens[at].Text[1..2])
                ? [(1, [tokens[at].Text[1..2]])]
                : [],
            _ => throw new ArgumentOutOfRangeException(nameof(slot), slot, null),
        };

    private static ImmutableArray<(int Length, ImmutableArray<string> Values)> KeywordCandidates(
        ImmutableArray<OracleToken> tokens,
        int at,
        ImmutableArray<(string Name, ImmutableArray<string> Words)> keywords)
    {
        var candidates = ImmutableArray.CreateBuilder<(int Length, ImmutableArray<string> Values)>();
        foreach (var keyword in keywords)
        {
            var words = keyword.Words;
            var matches = at + words.Length <= tokens.Length;
            for (var offset = 0; offset < words.Length && matches; offset++)
            {
                var token = tokens[at + offset];
                matches = token.Class == OracleTokenClass.Word && string.Equals(token.Lowered, words[offset], StringComparison.Ordinal);
            }

            if (matches)
            {
                candidates.Add((words.Length, [keyword.Name]));
            }
        }

        return candidates.ToImmutable();
    }

    /// <summary>One or more keywords separated by commas; each prefix that ends on a keyword is a candidate.</summary>
    private static ImmutableArray<(int Length, ImmutableArray<string> Values)> KeywordListCandidates(
        ImmutableArray<OracleToken> tokens,
        int at,
        ImmutableArray<(string Name, ImmutableArray<string> Words)> keywords)
    {
        var candidates = ImmutableArray.CreateBuilder<(int Length, ImmutableArray<string> Values)>();
        var frontier = ImmutableArray.Create((Length: 0, Values: ImmutableArray<string>.Empty));
        while (!frontier.IsEmpty)
        {
            var next = ImmutableArray.CreateBuilder<(int Length, ImmutableArray<string> Values)>();
            foreach (var (length, values) in frontier)
            {
                var start = at + length;
                if (length > 0)
                {
                    if (start >= tokens.Length || tokens[start].Class != OracleTokenClass.Punctuation || tokens[start].Text != ",")
                    {
                        continue;
                    }

                    start++;
                }

                foreach (var (keywordLength, keyword) in KeywordCandidates(tokens, start, keywords))
                {
                    var candidate = (Length: start - at + keywordLength, Values: values.AddRange(keyword));
                    candidates.Add(candidate);
                    next.Add(candidate);
                }
            }

            frontier = next.ToImmutable();
        }

        return [.. candidates.OrderBy(static candidate => candidate.Length)];
    }

    private static ImmutableArray<(int Length, ImmutableArray<string> Values)> CardCountCandidates(ImmutableArray<OracleToken> tokens, int at)
    {
        if (at + 1 >= tokens.Length || tokens[at].Class != OracleTokenClass.Word || tokens[at + 1].Class != OracleTokenClass.Word)
        {
            return [];
        }

        var count = tokens[at].Lowered;
        var noun = tokens[at + 1].Lowered;
        if (count == "a" && noun == "card")
        {
            return [(2, ["1"])];
        }

        var index = OracleGrammar.NumberWords.IndexOf(count);
        return index >= 0 && noun == "cards" ? [(2, [(index + 2).ToString(CultureInfo.InvariantCulture)])] : [];
    }

    private static ImmutableArray<(int Length, ImmutableArray<string> Values)> SelfCandidates(
        ImmutableArray<OracleToken> tokens,
        int at,
        ImmutableArray<ImmutableArray<string>> selfTypePhrases)
    {
        if (at < tokens.Length && tokens[at].Class == OracleTokenClass.Self)
        {
            return [(1, ["self"])];
        }

        if (at >= tokens.Length || tokens[at].Class != OracleTokenClass.Word || tokens[at].Lowered != "this")
        {
            return [];
        }

        var candidates = ImmutableArray.CreateBuilder<(int Length, ImmutableArray<string> Values)>();
        foreach (var phrase in selfTypePhrases.IsDefault ? [] : selfTypePhrases)
        {
            var matches = at + phrase.Length < tokens.Length;
            for (var offset = 0; offset < phrase.Length && matches; offset++)
            {
                var token = tokens[at + 1 + offset];
                matches = token.Class == OracleTokenClass.Word && token.Lowered == phrase[offset];
            }

            if (matches && !candidates.Any(candidate => candidate.Length == phrase.Length + 1))
            {
                candidates.Add((phrase.Length + 1, ["this", .. phrase]));
            }
        }

        return [.. candidates.OrderBy(static candidate => candidate.Length)];
    }
}
