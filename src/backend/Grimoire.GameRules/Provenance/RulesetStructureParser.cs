using System.Collections.Immutable;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;

namespace Grimoire.GameRules.Provenance;

/// <summary>One numbered rule line: its number, place in the hierarchy, heading title, and line digest.</summary>
public sealed record RulesetRuleEntry
{
    public required string Number { get; init; }

    public string? ParentNumber { get; init; }

    /// <summary>The heading text of a top-level rule; null for every other rule.</summary>
    public string? Title { get; init; }

    public long Depth { get; init; }

    public long OrderIndex { get; init; }

    /// <summary>The lowercase hex SHA-256 of the trimmed source line.</summary>
    public required string EntryDigest { get; init; }
}

/// <summary>
/// Parses comprehensive-rules source text into rule numbering, hierarchy, headings, and line
/// digests. It never returns rule bodies.
/// </summary>
public static class RulesetStructureParser
{
    /// <summary>The parser version recorded in ruleset provenance.</summary>
    public static string Version => "structural-v1";

    /// <summary>Parses the source; returns false when it holds no rule entries.</summary>
    public static bool TryParse(string text, out ImmutableArray<RulesetRuleEntry> entries)
    {
        ArgumentNullException.ThrowIfNull(text);
        var lines = LineBreak.Split(text);
        var parsed = ImmutableArray.CreateBuilder<RulesetRuleEntry>();
        for (var index = 0; index < lines.Length; index++)
        {
            var line = lines[index].Trim();
            var match = RuleLine.Match(line);
            if (!match.Success)
            {
                continue;
            }

            var number = match.Groups["number"].Value;
            var segments = number.Count(static symbol => symbol == '.') + 1;
            var lettered = char.IsAsciiLetterLower(number[^1]);
            parsed.Add(new RulesetRuleEntry
            {
                Number = number,
                ParentNumber = ParentNumber(number, lettered),
                Title = IsTopLevel(number) ? EmptyAsNull(match.Groups["body"].Value.Trim().TrimEnd('.')) : null,
                Depth = lettered ? segments + 1 : segments,
                OrderIndex = index,
                EntryDigest = Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(line))),
            });
        }

        entries = parsed.ToImmutable();
        return !entries.IsEmpty;
    }

    /// <summary>Any line break: CRLF, LF, VT, FF, CR, NEL, LS, or PS.</summary>
    private static readonly Regex LineBreak = new(@"\r\n|[\n\v\f\r\u0085\u2028\u2029]", RegexOptions.CultureInvariant, Regex.InfiniteMatchTimeout);

    /// <summary>A rule number such as 100, 100.1, or 100.1a, an optional period, whitespace, and a body.</summary>
    private static readonly Regex RuleLine = new(
        @"^(?<number>[0-9]+(?:\.[0-9]+)*(?:[a-z])?)\.?[ \t\n\v\f\r]+(?<body>[^\n]+)$",
        RegexOptions.CultureInvariant,
        Regex.InfiniteMatchTimeout);

    private static bool IsTopLevel(string number) => number.All(char.IsAsciiDigit);

    /// <summary>A top-level rule has no parent; 100.1a's parent is 100.1; 100.1's parent is 100.</summary>
    private static string? ParentNumber(string number, bool lettered)
    {
        if (IsTopLevel(number))
        {
            return null;
        }

        return lettered ? number[..^1] : EmptyAsNull(number[..Math.Max(0, number.LastIndexOf('.'))]);
    }

    private static string? EmptyAsNull(string value) => value.Length == 0 ? null : value;
}
