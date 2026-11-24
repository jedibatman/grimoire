using System.Collections.Immutable;
using System.Text;
using System.Text.RegularExpressions;
using Grimoire.GameRules.Tests.Architecture;

namespace Grimoire.GameRules.Tests.CodeSets;

internal enum CodeTokenKind
{
    Identifier,
    Literal,
    Punctuation,
}

/// <summary>An identifier, a string literal's text without its quotes, or one punctuation character.</summary>
internal sealed record CodeToken(CodeTokenKind Kind, string Text, int Line);

/// <summary>A source file, read once, with its path relative to the directory it was found under.</summary>
internal sealed record SourceFile(string RelativePath, string Text);

/// <summary>Reads source files and finds where they name code-set constants or spell code text.</summary>
internal static partial class CodeSetSources
{
    public static ImmutableArray<SourceFile> LibraryFiles { get; } = Read(RepositoryPaths.LibraryDirectory);

    public static ImmutableArray<SourceFile> TestFiles { get; } = Read(RepositoryPaths.TestDirectory);

    /// <summary>
    /// The constants of <paramref name="set"/> a file names: qualified by the class name or a
    /// <c>using</c> alias of it, or bare under a <c>using static</c> of it. Identifiers come from the
    /// shared source lexer, so comments and string literals never count.
    /// </summary>
    public static ImmutableSortedSet<string> ConstantsNamed(string text, CodeSet set)
    {
        var qualifiers = new HashSet<string>(StringComparer.Ordinal) { set.Name };
        var bare = false;
        foreach (Match directive in UsingDirective().Matches(text))
        {
            if (directive.Groups["target"].Value.Split('.')[^1] != set.Name)
            {
                continue;
            }

            if (directive.Groups["static"].Success)
            {
                bare = true;
            }
            else if (directive.Groups["alias"].Success)
            {
                qualifiers.Add(directive.Groups["alias"].Value);
            }
        }

        var identifiers = SourceLexer.Tokens(text)
            .Where(static token => token.Kind == SourceTokenKind.Identifier)
            .Select(static token => token.Text)
            .ToImmutableArray();
        var named = ImmutableSortedSet.CreateBuilder<string>(StringComparer.Ordinal);
        for (var index = 0; index < identifiers.Length; index++)
        {
            var identifier = identifiers[index];
            if (qualifiers.Contains(identifier) && index + 1 < identifiers.Length && set.Constants.ContainsKey(identifiers[index + 1]))
            {
                named.Add(identifiers[index + 1]);
            }
            else if (bare && set.Constants.ContainsKey(identifier))
            {
                named.Add(identifier);
            }
        }

        return named.ToImmutable();
    }

    /// <summary>
    /// Tokens of C# source: identifiers, string literals (regular, verbatim, raw, and interpolated,
    /// whole), and single punctuation characters. Comments, whitespace, character literals, and
    /// numbers are dropped. It recognizes only what the code-set scans need and is not a parser.
    /// </summary>
    public static ImmutableArray<CodeToken> Tokens(string text)
    {
        var tokens = ImmutableArray.CreateBuilder<CodeToken>();
        var line = 1;
        var position = 0;
        while (position < text.Length)
        {
            var current = text[position];
            var next = position + 1 < text.Length ? text[position + 1] : '\0';
            var start = position;
            if (current == '/' && next == '/')
            {
                position = text.IndexOf('\n', position) is var end and >= 0 ? end : text.Length;
            }
            else if (current == '/' && next == '*')
            {
                position = text.IndexOf("*/", position + 2, StringComparison.Ordinal) is var end and >= 0 ? end + 2 : text.Length;
            }
            else if (current == '\'')
            {
                position++;
                while (position < text.Length && text[position] != '\'')
                {
                    position += text[position] == '\\' ? 2 : 1;
                }

                position++;
            }
            else if (StringStart(text, position) is { } literalStart)
            {
                position = SkipString(text, position);
                tokens.Add(new CodeToken(CodeTokenKind.Literal, LiteralText(text, literalStart, position), line));
            }
            else if (char.IsLetter(current) || current == '_' || (current == '@' && (char.IsLetter(next) || next == '_')))
            {
                position += current == '@' ? 1 : 0;
                var identifierStart = position;
                while (position < text.Length && (char.IsLetterOrDigit(text[position]) || text[position] == '_'))
                {
                    position++;
                }

                tokens.Add(new CodeToken(CodeTokenKind.Identifier, text[identifierStart..position], line));
            }
            else if (char.IsDigit(current))
            {
                while (position < text.Length && (char.IsLetterOrDigit(text[position]) || text[position] is '_' or '.'))
                {
                    position++;
                }
            }
            else
            {
                if (!char.IsWhiteSpace(current))
                {
                    tokens.Add(new CodeToken(CodeTokenKind.Punctuation, current.ToString(), line));
                }

                position++;
            }

            line += CountNewLines(text, start, position);
        }

        return tokens.ToImmutable();
    }

    /// <summary>Whether <paramref name="file"/>, a library file, is the one that declares <paramref name="set"/>.</summary>
    public static bool Declares(SourceFile file, CodeSet set) => file.RelativePath == set.SourceFile;

    private static ImmutableArray<SourceFile> Read(string directory) =>
    [
        .. RepositoryPaths.SourceFiles(directory).Select(path => new SourceFile(
            Path.GetRelativePath(directory, path).Replace('\\', '/'),
            File.ReadAllText(path, Encoding.UTF8))),
    ];

    /// <summary>When a string literal starts here, the index of its first quote; otherwise null.</summary>
    private static int? StringStart(string text, int position)
    {
        var index = position;
        while (index < text.Length && text[index] is '$' or '@')
        {
            index++;
        }

        return index < text.Length && text[index] == '"' && (index == position || IsPrefixStart(text, position)) ? index : null;
    }

    private static bool IsPrefixStart(string text, int position) =>
        position == 0 || !(char.IsLetterOrDigit(text[position - 1]) || text[position - 1] == '_');

    /// <summary>Skips the string literal starting at <paramref name="position"/> and returns the index after it.</summary>
    private static int SkipString(string text, int position)
    {
        var dollars = 0;
        var verbatim = false;
        while (text[position] is '$' or '@')
        {
            dollars += text[position] == '$' ? 1 : 0;
            verbatim |= text[position] == '@';
            position++;
        }

        var quotes = 0;
        while (position + quotes < text.Length && text[position + quotes] == '"')
        {
            quotes++;
        }

        if (!verbatim && quotes >= 3)
        {
            var closing = text.IndexOf(new string('"', quotes), position + quotes, StringComparison.Ordinal);
            return closing < 0 ? text.Length : closing + quotes;
        }

        if (!verbatim && quotes == 2)
        {
            return position + 2;
        }

        position++;
        var depth = 0;
        while (position < text.Length)
        {
            var current = text[position];
            if (depth > 0 && StringStart(text, position) is not null)
            {
                position = SkipString(text, position);
                continue;
            }

            if (!verbatim && current == '\\')
            {
                position += 2;
            }
            else if (dollars > 0 && current == '{' && depth == 0 && position + 1 < text.Length && text[position + 1] == '{')
            {
                position += 2;
            }
            else if (dollars > 0 && current == '{')
            {
                depth++;
                position++;
            }
            else if (depth > 0 && current == '}')
            {
                depth--;
                position++;
            }
            else if (depth == 0 && current == '"')
            {
                if (verbatim && position + 1 < text.Length && text[position + 1] == '"')
                {
                    position += 2;
                    continue;
                }

                return position + 1;
            }
            else
            {
                position++;
            }
        }

        return position;
    }

    /// <summary>The text between a literal's quotes; for a raw literal, between its quote runs.</summary>
    private static string LiteralText(string text, int firstQuote, int end)
    {
        var quotes = 0;
        while (firstQuote + quotes < end && text[firstQuote + quotes] == '"')
        {
            quotes++;
        }

        quotes = quotes >= 3 ? quotes : 1;
        return end - quotes >= firstQuote + quotes ? text[(firstQuote + quotes)..(end - quotes)] : string.Empty;
    }

    private static int CountNewLines(string text, int start, int end)
    {
        var count = 0;
        for (var index = start; index < end && index < text.Length; index++)
        {
            count += text[index] == '\n' ? 1 : 0;
        }

        return count;
    }

    [GeneratedRegex(@"^\s*using\s+(?:(?<static>static)\s+|(?<alias>\w+)\s*=\s*)?(?<target>[\w.]+)\s*;", RegexOptions.Multiline | RegexOptions.CultureInvariant)]
    private static partial Regex UsingDirective();
}
