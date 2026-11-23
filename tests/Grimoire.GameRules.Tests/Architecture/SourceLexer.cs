using System.Collections.Immutable;

namespace Grimoire.GameRules.Tests.Architecture;

internal enum SourceTokenKind
{
    Identifier,
    Comment,
}

/// <summary>An identifier or a comment's text, with the 1-based line it starts on.</summary>
internal sealed record SourceToken(SourceTokenKind Kind, string Text, int Line);

/// <summary>
/// A small C# lexer that keeps identifiers and comments and drops string and character literal
/// text: regular, verbatim, raw, and the literal parts of interpolated strings. Interpolation
/// holes are lexed as code. It recognizes only what the vocabulary scan needs and is not a
/// parser.
/// </summary>
internal sealed class SourceLexer
{
    private readonly string text;
    private readonly List<SourceToken> tokens = [];
    private readonly ImmutableArray<int> lineStarts;
    private int position;

    private SourceLexer(string text)
    {
        this.text = text;
        var starts = ImmutableArray.CreateBuilder<int>();
        starts.Add(0);
        for (var index = 0; index < text.Length; index++)
        {
            if (text[index] == '\n')
            {
                starts.Add(index + 1);
            }
        }

        lineStarts = starts.ToImmutable();
    }

    public static ImmutableArray<SourceToken> Tokens(string text)
    {
        var lexer = new SourceLexer(text);
        lexer.Code(inHole: false);
        return [.. lexer.tokens];
    }

    /// <summary>Lexes code; inside an interpolation hole, stops before the unmatched closing brace.</summary>
    private void Code(bool inHole)
    {
        var depth = 0;
        while (position < text.Length)
        {
            var current = text[position];
            if (current == '/' && Peek(1) == '/')
            {
                var end = text.IndexOf('\n', position);
                end = end < 0 ? text.Length : end;
                Add(SourceTokenKind.Comment, position + 2, end);
                position = end;
            }
            else if (current == '/' && Peek(1) == '*')
            {
                var end = text.IndexOf("*/", position + 2, StringComparison.Ordinal);
                end = end < 0 ? text.Length : end;
                Add(SourceTokenKind.Comment, position + 2, end);
                position = Math.Min(text.Length, end + 2);
            }
            else if (current == '\'')
            {
                SkipCharacterLiteral();
            }
            else if (TryString())
            {
                continue;
            }
            else if (current == '@' && IsIdentifierStart(Peek(1)))
            {
                position++;
            }
            else if (IsIdentifierStart(current))
            {
                var start = position;
                while (position < text.Length && IsIdentifierPart(text[position]))
                {
                    position++;
                }

                Add(SourceTokenKind.Identifier, start, position);
            }
            else if (inHole && current == '{')
            {
                depth++;
                position++;
            }
            else if (inHole && current == '}')
            {
                if (depth == 0)
                {
                    return;
                }

                depth--;
                position++;
            }
            else
            {
                position++;
            }
        }
    }

    /// <summary>Consumes a string literal starting here, if one does; returns whether it did.</summary>
    private bool TryString()
    {
        var index = position;
        var dollars = 0;
        var verbatim = false;
        while (index < text.Length && (text[index] == '$' || text[index] == '@'))
        {
            if (text[index] == '$')
            {
                dollars++;
            }
            else
            {
                verbatim = true;
            }

            index++;
        }

        if (index >= text.Length || text[index] != '"')
        {
            return false;
        }

        var quotes = 0;
        while (index + quotes < text.Length && text[index + quotes] == '"')
        {
            quotes++;
        }

        if (!verbatim && quotes >= 3)
        {
            position = index + quotes;
            RawString(quotes, dollars);
        }
        else if (!verbatim && quotes == 2)
        {
            position = index + 2;
        }
        else
        {
            position = index + 1;
            QuotedString(verbatim, dollars > 0);
        }

        return true;
    }

    private void QuotedString(bool verbatim, bool interpolated)
    {
        while (position < text.Length)
        {
            var current = text[position];
            if (!verbatim && current == '\\')
            {
                position += 2;
            }
            else if (current == '"')
            {
                if (verbatim && Peek(1) == '"')
                {
                    position += 2;
                    continue;
                }

                position++;
                return;
            }
            else if (interpolated && current == '{')
            {
                if (Peek(1) == '{')
                {
                    position += 2;
                    continue;
                }

                position++;
                Code(inHole: true);
                position++;
            }
            else
            {
                position++;
            }
        }
    }

    private void RawString(int quotes, int dollars)
    {
        var closing = new string('"', quotes);
        while (position < text.Length)
        {
            if (string.CompareOrdinal(text, position, closing, 0, quotes) == 0)
            {
                position += quotes;
                return;
            }

            if (dollars > 0 && text[position] == '{')
            {
                var run = 0;
                while (position + run < text.Length && text[position + run] == '{')
                {
                    run++;
                }

                position += run;
                if (run >= dollars)
                {
                    Code(inHole: true);
                    while (position < text.Length && text[position] == '}')
                    {
                        position++;
                    }
                }

                continue;
            }

            position++;
        }
    }

    private void SkipCharacterLiteral()
    {
        position++;
        while (position < text.Length && text[position] != '\'' && text[position] != '\n')
        {
            position += text[position] == '\\' ? 2 : 1;
        }

        position++;
    }

    private void Add(SourceTokenKind kind, int start, int end)
    {
        var line = lineStarts.BinarySearch(start);
        line = line >= 0 ? line + 1 : ~line;
        tokens.Add(new SourceToken(kind, text[start..end], line));
    }

    private char Peek(int offset) => position + offset < text.Length ? text[position + offset] : '\0';

    private static bool IsIdentifierStart(char value) => char.IsLetter(value) || value == '_';

    private static bool IsIdentifierPart(char value) => char.IsLetterOrDigit(value) || value == '_';
}
