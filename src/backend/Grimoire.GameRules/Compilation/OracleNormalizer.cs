using System.Collections.Immutable;
using System.Globalization;

namespace Grimoire.GameRules.Compilation;

/// <summary>
/// Normalizes one face's stored Oracle text into ability lines of closed-class tokens: reminder
/// text removed with the space before it, spaces and tabs collapsed, lines trimmed, empty lines
/// dropped, and the card's own names turned into self tokens. Every token keeps its UTF-16 span in
/// the stored text. Only explicit, culture-free character tests are used; no regular expression.
/// </summary>
internal static class OracleNormalizer
{
    /// <summary>Normalizes <paramref name="stored"/>; absent text is empty.</summary>
    /// <param name="stored">The face's Oracle text as the catalog facts store it.</param>
    /// <param name="selfNames">The names that refer to the card itself, matched whole-word and case-sensitively.</param>
    public static NormalizedFace Normalize(string? stored, ImmutableArray<string> selfNames)
    {
        var text = stored ?? "";
        if (IsMalformed(text))
        {
            return new NormalizedFace(text, [], CompilationReasons.MalformedText);
        }

        ImmutableArray<string> names =
        [
            .. selfNames.Where(static name => name.Length > 0)
                .Distinct(StringComparer.Ordinal)
                .OrderByDescending(static name => name.Length)
                .ThenBy(static name => name, StringComparer.Ordinal),
        ];
        var lines = ImmutableArray.CreateBuilder<OracleLine>();
        foreach (var line in Lines(WithoutReminders(text)))
        {
            lines.Add(new OracleLine(Tokenize(line, names)));
        }

        return new NormalizedFace(text, lines.ToImmutable(), null);
    }

    /// <summary>
    /// The names a face's text uses for the card itself: the face name, the card name, and for a
    /// legendary card the part of each before the first <c>", "</c>.
    /// </summary>
    public static ImmutableArray<string> SelfNames(string cardName, string? faceName, bool legendary)
    {
        ArgumentNullException.ThrowIfNull(cardName);
        ImmutableArray<string> full = faceName is null || faceName == cardName ? [cardName] : [faceName, cardName];
        if (!legendary)
        {
            return full;
        }

        var names = full.ToBuilder();
        foreach (var name in full)
        {
            if (name.IndexOf(", ", StringComparison.Ordinal) is var comma and > 0)
            {
                names.Add(name[..comma]);
            }
        }

        return names.ToImmutable();
    }

    /// <summary>
    /// A control character other than a line break or tab, a lone surrogate, an unbalanced or nested
    /// parenthesis or brace, or a brace group that holds a line break or a parenthesis.
    /// </summary>
    public static bool IsMalformed(string text)
    {
        var parentheses = 0;
        var braces = 0;
        for (var index = 0; index < text.Length; index++)
        {
            var character = text[index];
            if (char.IsControl(character) && character is not '\n' and not '\r' and not '\t')
            {
                return true;
            }

            if (char.IsLowSurrogate(character) ||
                (char.IsHighSurrogate(character) && (index + 1 == text.Length || !char.IsLowSurrogate(text[index + 1]))))
            {
                return true;
            }

            if (char.IsHighSurrogate(character))
            {
                index++;
                continue;
            }

            switch (character)
            {
                case '(' when parentheses > 0:
                case ')' when parentheses == 0:
                case '{' when braces > 0:
                case '}' when braces == 0:
                case '(' or ')' or '\n' or '\r' when braces > 0:
                    return true;
                case '(':
                    parentheses++;
                    break;
                case ')':
                    parentheses--;
                    break;
                case '{':
                    braces++;
                    break;
                case '}':
                    braces--;
                    break;
            }
        }

        return parentheses != 0 || braces != 0;
    }

    /// <summary>The text's characters with their offsets, each parenthesized segment and the one space before it removed.</summary>
    private static ImmutableArray<(char Character, int At)> WithoutReminders(string text)
    {
        var kept = ImmutableArray.CreateBuilder<(char Character, int At)>(text.Length);
        var inReminder = false;
        for (var index = 0; index < text.Length; index++)
        {
            var character = text[index];
            if (character == '(')
            {
                inReminder = true;
                if (kept.Count > 0 && kept[^1].Character == ' ')
                {
                    kept.RemoveAt(kept.Count - 1);
                }
            }
            else if (character == ')')
            {
                inReminder = false;
            }
            else if (!inReminder)
            {
                kept.Add((character, index));
            }
        }

        return kept.ToImmutable();
    }

    /// <summary>Ability lines: split at line breaks, spaces and tabs collapsed to one space, trimmed, empty lines dropped.</summary>
    private static ImmutableArray<ImmutableArray<(char Character, int At)>> Lines(ImmutableArray<(char Character, int At)> characters)
    {
        var lines = ImmutableArray.CreateBuilder<ImmutableArray<(char Character, int At)>>();
        var line = ImmutableArray.CreateBuilder<(char Character, int At)>();
        for (var index = 0; index <= characters.Length; index++)
        {
            var end = index == characters.Length;
            var character = end ? '\n' : characters[index].Character;
            if (character is '\n' or '\r')
            {
                while (line.Count > 0 && line[^1].Character == ' ')
                {
                    line.RemoveAt(line.Count - 1);
                }

                if (line.Count > 0)
                {
                    lines.Add(line.ToImmutable());
                }

                line.Clear();
                continue;
            }

            if (character is ' ' or '\t')
            {
                if (line.Count > 0 && line[^1].Character != ' ')
                {
                    line.Add((' ', characters[index].At));
                }

                continue;
            }

            line.Add(characters[index]);
        }

        return lines.ToImmutable();
    }

    private static ImmutableArray<OracleToken> Tokenize(ImmutableArray<(char Character, int At)> line, ImmutableArray<string> names)
    {
        var tokens = ImmutableArray.CreateBuilder<OracleToken>();
        var index = 0;
        while (index < line.Length)
        {
            var character = line[index].Character;
            int length;
            OracleTokenClass tokenClass;
            if (character == ' ')
            {
                index++;
                continue;
            }

            if (SelfLength(line, index, names) is { } selfLength)
            {
                tokens.Add(Token(line, index, selfLength, OracleTokenClass.Self));
                index += selfLength;
                if (PossessiveLength(line, index) is { } possessive)
                {
                    tokens.Add(Token(line, index, possessive, OracleTokenClass.Possessive));
                    index += possessive;
                }

                continue;
            }

            if (character == '{' && SymbolLength(line, index) is { } symbolLength)
            {
                length = symbolLength;
                tokenClass = OracleTokenClass.Symbol;
            }
            else if (PtChangeLength(line, index) is { } ptLength)
            {
                length = ptLength;
                tokenClass = OracleTokenClass.PtChange;
            }
            else if (char.IsAsciiDigit(character))
            {
                length = 1;
                while (index + length < line.Length && char.IsAsciiDigit(line[index + length].Character))
                {
                    length++;
                }

                tokenClass = OracleTokenClass.Number;
            }
            else if (char.IsLetter(character))
            {
                length = WordLength(line, index);
                tokenClass = OracleTokenClass.Word;
            }
            else
            {
                // One token per scalar value, so a surrogate pair stays whole and canonical text stays valid UTF-16.
                length = char.IsHighSurrogate(character) && index + 1 < line.Length && char.IsLowSurrogate(line[index + 1].Character) ? 2 : 1;
                tokenClass = length == 1 && IsPunctuationOrSymbol(character) ? OracleTokenClass.Punctuation : OracleTokenClass.Other;
            }

            tokens.Add(Token(line, index, length, tokenClass));
            index += length;
        }

        return tokens.ToImmutable();
    }

    private static OracleToken Token(ImmutableArray<(char Character, int At)> line, int index, int length, OracleTokenClass tokenClass)
    {
        var text = new string([.. line.Skip(index).Take(length).Select(static entry => entry.Character)]);
        return new OracleToken(tokenClass, text, line[index].At, line[index + length - 1].At + 1);
    }

    /// <summary>
    /// The length of the longest self name that starts at <paramref name="index"/> as a whole word:
    /// not followed by a letter or digit, nor by a hyphen or apostrophe that joins a letter, except a possessive.
    /// </summary>
    private static int? SelfLength(ImmutableArray<(char Character, int At)> line, int index, ImmutableArray<string> names)
    {
        if (index > 0 && char.IsLetterOrDigit(line[index - 1].Character))
        {
            return null;
        }

        foreach (var name in names)
        {
            var end = index + name.Length;
            if (end > line.Length || (end < line.Length && (char.IsLetterOrDigit(line[end].Character) || JoinsWord(line, end))))
            {
                continue;
            }

            var matches = true;
            for (var offset = 0; offset < name.Length && matches; offset++)
            {
                matches = line[index + offset].Character == name[offset];
            }

            if (matches)
            {
                return name.Length;
            }
        }

        return null;
    }

    /// <summary>
    /// A brace group closed on the same line. The malformed check already fails a group that holds
    /// a line break or a parenthesis, so an unclosed group here is only a defensive fallback to the
    /// punctuation class.
    /// </summary>
    private static int? SymbolLength(ImmutableArray<(char Character, int At)> line, int index)
    {
        for (var at = index + 1; at < line.Length; at++)
        {
            if (line[at].Character == '}')
            {
                return at - index + 1;
            }

            if (line[at].Character == '{')
            {
                return null;
            }
        }

        return null;
    }

    /// <summary>A hyphen or apostrophe at <paramref name="index"/> that joins a following letter into a word, other than a possessive.</summary>
    private static bool JoinsWord(ImmutableArray<(char Character, int At)> line, int index) =>
        (line[index].Character == '-' || IsApostrophe(line[index].Character)) &&
        index + 1 < line.Length && char.IsLetter(line[index + 1].Character) &&
        PossessiveLength(line, index) is null;

    /// <summary><c>'s</c> or a lone apostrophe ending a self reference.</summary>
    private static int? PossessiveLength(ImmutableArray<(char Character, int At)> line, int index)
    {
        if (index >= line.Length || !IsApostrophe(line[index].Character))
        {
            return null;
        }

        if (index + 1 < line.Length && line[index + 1].Character == 's' &&
            (index + 2 == line.Length || !char.IsLetterOrDigit(line[index + 2].Character)))
        {
            return 2;
        }

        return index + 1 == line.Length || !char.IsLetterOrDigit(line[index + 1].Character) ? 1 : null;
    }

    /// <summary>
    /// An optionally signed number or X, a slash, and an optionally signed number or X, not
    /// next to a letter, digit, or another slash.
    /// </summary>
    private static int? PtChangeLength(ImmutableArray<(char Character, int At)> line, int index)
    {
        if (index > 0 && (char.IsLetterOrDigit(line[index - 1].Character) || line[index - 1].Character == '/'))
        {
            return null;
        }

        var at = index;
        if (!Part(line, ref at) || at >= line.Length || line[at].Character != '/')
        {
            return null;
        }

        at++;
        if (!Part(line, ref at))
        {
            return null;
        }

        if (at < line.Length && (char.IsLetterOrDigit(line[at].Character) || line[at].Character == '/'))
        {
            return null;
        }

        return at - index;

        static bool Part(ImmutableArray<(char Character, int At)> line, ref int at)
        {
            if (at < line.Length && line[at].Character is '+' or '-')
            {
                at++;
            }

            if (at < line.Length && line[at].Character == 'X')
            {
                at++;
                return true;
            }

            var start = at;
            while (at < line.Length && char.IsAsciiDigit(line[at].Character))
            {
                at++;
            }

            return at > start;
        }
    }

    /// <summary>Letters, with internal apostrophes or hyphens between letters.</summary>
    private static int WordLength(ImmutableArray<(char Character, int At)> line, int index)
    {
        var at = index;
        while (true)
        {
            while (at < line.Length && char.IsLetter(line[at].Character))
            {
                at++;
            }

            if (at + 1 < line.Length && (IsApostrophe(line[at].Character) || line[at].Character == '-') && char.IsLetter(line[at + 1].Character))
            {
                at++;
                continue;
            }

            return at - index;
        }
    }

    private static bool IsApostrophe(char character) => character is '\'' or '’';

    private static bool IsPunctuationOrSymbol(char character) => char.GetUnicodeCategory(character) is
        UnicodeCategory.ConnectorPunctuation or UnicodeCategory.DashPunctuation or UnicodeCategory.OpenPunctuation or
        UnicodeCategory.ClosePunctuation or UnicodeCategory.InitialQuotePunctuation or UnicodeCategory.FinalQuotePunctuation or
        UnicodeCategory.OtherPunctuation or UnicodeCategory.MathSymbol or UnicodeCategory.CurrencySymbol or
        UnicodeCategory.ModifierSymbol or UnicodeCategory.OtherSymbol;
}
