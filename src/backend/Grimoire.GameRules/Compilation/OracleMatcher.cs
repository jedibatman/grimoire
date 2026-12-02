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
            OracleSlotKind.Cost => CostCandidates(tokens, at, context.SelfTypePhrases),
            OracleSlotKind.ManaOutput => ManaOutputCandidates(tokens, at),
            OracleSlotKind.LandSubtypes => LandSubtypesCandidates(tokens, at),
            OracleSlotKind.Amount => AmountCandidates(tokens, at),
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

    /// <summary>The words of the life payment equal to the number of colors in the controller's commanders' color identity.</summary>
    private static ImmutableArray<string> CommanderColorLife { get; } =
        ["pay", "life", "equal", "to", "the", "number", "of", "colors", "in", "your", "commanders", "'", "color", "identity"];

    private static ImmutableArray<string> CommanderIdentityMana { get; } =
        ["one", "mana", "of", "any", "color", "in", "your", "commander's", "color", "identity"];

    private static ImmutableArray<string> OpponentLandMana { get; } =
        ["one", "mana", "of", "any", "color", "that", "a", "land", "an", "opponent", "controls", "could", "produce"];

    /// <summary>
    /// Cost parts joined by <c>,</c>; each prefix that ends on a part is a candidate. A part's value
    /// is <c>tap</c>, <c>mana:</c> and its symbols, <c>sacrifice</c>, <c>life:</c> and the amount, or
    /// <c>life:commander_colors</c>.
    /// </summary>
    private static ImmutableArray<(int Length, ImmutableArray<string> Values)> CostCandidates(
        ImmutableArray<OracleToken> tokens,
        int at,
        ImmutableArray<ImmutableArray<string>> selfTypePhrases)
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

                foreach (var (partLength, part) in CostPartCandidates(tokens, start, selfTypePhrases))
                {
                    var candidate = (Length: start - at + partLength, Values: values.Add(part));
                    candidates.Add(candidate);
                    next.Add(candidate);
                }
            }

            frontier = next.ToImmutable();
        }

        return [.. candidates.OrderBy(static candidate => candidate.Length)];
    }

    private static ImmutableArray<(int Length, string Value)> CostPartCandidates(
        ImmutableArray<OracleToken> tokens,
        int at,
        ImmutableArray<ImmutableArray<string>> selfTypePhrases)
    {
        if (at >= tokens.Length)
        {
            return [];
        }

        if (tokens[at].Class == OracleTokenClass.Symbol)
        {
            if (tokens[at].Text == "{T}")
            {
                return [(1, "tap")];
            }

            var end = at;
            while (end < tokens.Length && tokens[end].Class == OracleTokenClass.Symbol && tokens[end].Text != "{T}")
            {
                end++;
            }

            return [(end - at, "mana:" + string.Concat(tokens.Skip(at).Take(end - at).Select(static token => token.Text)))];
        }

        if (WordsAt(tokens, at, CommanderColorLife))
        {
            return [(CommanderColorLife.Length, "life:commander_colors")];
        }

        if (WordIs(tokens, at, "pay") && at + 2 < tokens.Length && tokens[at + 1].Class == OracleTokenClass.Number && WordIs(tokens, at + 2, "life"))
        {
            return [(3, "life:" + tokens[at + 1].Text)];
        }

        if (WordIs(tokens, at, "sacrifice"))
        {
            return [.. SelfCandidates(tokens, at + 1, selfTypePhrases).Select(static self => (self.Length + 1, "sacrifice"))];
        }

        return [];
    }

    /// <summary>
    /// One group of mana symbols (value <c>fixed</c> and the group), a choice of groups (value
    /// <c>choice</c> and each group), or one of the two named choices.
    /// </summary>
    private static ImmutableArray<(int Length, ImmutableArray<string> Values)> ManaOutputCandidates(ImmutableArray<OracleToken> tokens, int at)
    {
        if (WordsAt(tokens, at, CommanderIdentityMana))
        {
            return [(CommanderIdentityMana.Length, ["commander_identity_choice"])];
        }

        if (WordsAt(tokens, at, OpponentLandMana))
        {
            return [(OpponentLandMana.Length, ["opponent_land_choice"])];
        }

        var candidates = ImmutableArray.CreateBuilder<(int Length, ImmutableArray<string> Values)>();
        var groups = ImmutableArray.CreateBuilder<string>();
        var position = at;
        while (true)
        {
            var group = ManaGroupLength(tokens, position);
            if (group == 0)
            {
                break;
            }

            groups.Add(string.Concat(tokens.Skip(position).Take(group).Select(static token => token.Text[1..2])));
            position += group;
            if (groups.Count == 1)
            {
                candidates.Add((position - at, ["fixed", groups[0]]));
            }
            else if (IsChoiceList(tokens, at, groups.Count, position))
            {
                candidates.Add((position - at, ["choice", .. groups]));
            }

            // The next group follows "or", ", or", or ",".
            if (WordIs(tokens, position, "or"))
            {
                position++;
            }
            else if (position + 1 < tokens.Length && tokens[position].Text == "," && WordIs(tokens, position + 1, "or"))
            {
                position += 2;
            }
            else if (position < tokens.Length && tokens[position].Text == ",")
            {
                position++;
            }
            else
            {
                break;
            }
        }

        return [.. candidates.OrderBy(static candidate => candidate.Length)];
    }

    /// <summary>
    /// Whether the groups read as a choice: two joined by <c>or</c>, or three or more joined by
    /// <c>,</c> with <c>, or</c> before the last.
    /// </summary>
    private static bool IsChoiceList(ImmutableArray<OracleToken> tokens, int at, int count, int end)
    {
        var separators = ImmutableArray.CreateBuilder<string>();
        var position = at;
        for (var group = 0; group < count; group++)
        {
            position += ManaGroupLength(tokens, position);
            if (group == count - 1)
            {
                break;
            }

            if (WordIs(tokens, position, "or"))
            {
                separators.Add("or");
                position++;
            }
            else if (tokens[position].Text == "," && WordIs(tokens, position + 1, "or"))
            {
                separators.Add(", or");
                position += 2;
            }
            else
            {
                separators.Add(",");
                position++;
            }
        }

        return position == end && (count == 2
            ? separators is ["or"]
            : separators[^1] == ", or" && separators.Take(separators.Count - 1).All(static separator => separator == ","));
    }

    /// <summary>The number of single-color or colorless symbols in a row at <paramref name="at"/>.</summary>
    private static int ManaGroupLength(ImmutableArray<OracleToken> tokens, int at)
    {
        var end = at;
        while (end < tokens.Length && tokens[end].Class == OracleTokenClass.Symbol &&
            tokens[end].Text.Length == 3 && OracleGrammar.ManaSymbolColors.Contains(tokens[end].Text[1..2]))
        {
            end++;
        }

        return end - at;
    }

    /// <summary>One basic land type, or two joined by <c>or</c>, each optionally after <c>a</c> or <c>an</c>; the values are the types as printed.</summary>
    private static ImmutableArray<(int Length, ImmutableArray<string> Values)> LandSubtypesCandidates(ImmutableArray<OracleToken> tokens, int at)
    {
        var candidates = ImmutableArray.CreateBuilder<(int Length, ImmutableArray<string> Values)>();
        foreach (var (firstLength, first) in LandTypeAt(tokens, at))
        {
            candidates.Add((firstLength, [first]));
            if (WordIs(tokens, at + firstLength, "or"))
            {
                foreach (var (secondLength, second) in LandTypeAt(tokens, at + firstLength + 1))
                {
                    candidates.Add((firstLength + 1 + secondLength, [first, second]));
                }
            }
        }

        return [.. candidates.OrderBy(static candidate => candidate.Length)];
    }

    private static ImmutableArray<(int Length, string Type)> LandTypeAt(ImmutableArray<OracleToken> tokens, int at)
    {
        var index = WordIs(tokens, at, "a") || WordIs(tokens, at, "an") ? at + 1 : at;
        return index < tokens.Length && tokens[index].Class == OracleTokenClass.Word &&
            OracleGrammar.BasicLandColors.ContainsKey(tokens[index].Text)
            ? [(index - at + 1, tokens[index].Text)]
            : [];
    }

    /// <summary>A number word from one to ten or a run of digits (value: the digits), or <c>X</c>.</summary>
    private static ImmutableArray<(int Length, ImmutableArray<string> Values)> AmountCandidates(ImmutableArray<OracleToken> tokens, int at)
    {
        if (at >= tokens.Length)
        {
            return [];
        }

        var token = tokens[at];
        if (token.Class == OracleTokenClass.Number)
        {
            return [(1, [token.Text])];
        }

        if (token.Class == OracleTokenClass.Word && token.Text == "X")
        {
            return [(1, ["X"])];
        }

        var index = token.Class == OracleTokenClass.Word ? OracleGrammar.AmountWords.IndexOf(token.Lowered) : -1;
        return index >= 0 ? [(1, [(index + 1).ToString(CultureInfo.InvariantCulture)])] : [];
    }

    private static bool WordIs(ImmutableArray<OracleToken> tokens, int at, string word) =>
        at >= 0 && at < tokens.Length && tokens[at].Class == OracleTokenClass.Word && tokens[at].Lowered == word;

    /// <summary>Whether the tokens at <paramref name="at"/> read <paramref name="words"/>, compared lowercase; a lone apostrophe is punctuation.</summary>
    private static bool WordsAt(ImmutableArray<OracleToken> tokens, int at, ImmutableArray<string> words)
    {
        if (at + words.Length > tokens.Length)
        {
            return false;
        }

        for (var offset = 0; offset < words.Length; offset++)
        {
            var token = tokens[at + offset];
            var expected = words[offset] == "'" ? OracleTokenClass.Punctuation : OracleTokenClass.Word;
            if (token.Class != expected || token.Lowered != words[offset])
            {
                return false;
            }
        }

        return true;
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
