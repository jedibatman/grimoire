using System.Collections.Immutable;
using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using Grimoire.GameRules.Canonical;

namespace Grimoire.GameRules.Provenance;

/// <summary>
/// One numbered rule: its number, place in the hierarchy, heading title, line digest, text, and
/// examples.
/// </summary>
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

    /// <summary>
    /// The trimmed text after the rule number, followed, each after one line feed, by the rule's
    /// continuation lines. It is rules text: store it, never print or log it.
    /// </summary>
    public required string Body { get; init; }

    /// <summary>
    /// The rule's trimmed <c>Example:</c> lines in source order, each keeping its prefix; a default
    /// array is stored as empty.
    /// </summary>
    public ImmutableArray<string> Examples
    {
        get => examples;
        init => examples = value.IsDefault ? [] : value;
    }

    private readonly ImmutableArray<string> examples = [];

    /// <summary>Equal when every field is equal, comparing examples by their sequence.</summary>
    public bool Equals(RulesetRuleEntry? other) =>
        ReferenceEquals(this, other) ||
        (other is not null &&
         string.Equals(Number, other.Number, StringComparison.Ordinal) &&
         string.Equals(ParentNumber, other.ParentNumber, StringComparison.Ordinal) &&
         string.Equals(Title, other.Title, StringComparison.Ordinal) &&
         Depth == other.Depth &&
         OrderIndex == other.OrderIndex &&
         string.Equals(EntryDigest, other.EntryDigest, StringComparison.Ordinal) &&
         string.Equals(Body, other.Body, StringComparison.Ordinal) &&
         Examples.SequenceEqual(other.Examples, StringComparer.Ordinal));

    /// <summary>The order index; equal entries have equal hashes.</summary>
    public override int GetHashCode() => unchecked((int)OrderIndex);

    /// <summary>Prints the numbers, order, digest, and example count, never the title, text, or examples.</summary>
    private bool PrintMembers(StringBuilder builder)
    {
        builder.Append("Number = ").Append(Number)
            .Append(", ParentNumber = ").Append(ParentNumber)
            .Append(", Depth = ").Append(Depth.ToString(CultureInfo.InvariantCulture))
            .Append(", OrderIndex = ").Append(OrderIndex.ToString(CultureInfo.InvariantCulture))
            .Append(", EntryDigest = ").Append(EntryDigest)
            .Append(", ExampleCount = ").Append(Examples.Length.ToString(CultureInfo.InvariantCulture));
        return true;
    }
}

/// <summary>
/// Parses comprehensive-rules source text into rule numbering, hierarchy, headings, line digests,
/// and rule text with examples. It returns rule text for storage; callers must never print it.
/// </summary>
/// <remarks>
/// A source whose first number recurs before its first subrule (a number with a period) opens
/// with a table of contents, and every line before that recurrence is skipped. Every line after
/// the last subrule is dropped, which drops an end-of-file glossary. Of the remaining numbered
/// lines, the first occurrence of each number is kept, with its continuation lines and examples.
/// </remarks>
public static class RulesetStructureParser
{
    /// <summary>The prefix of an example line.</summary>
    private const string ExamplePrefix = "Example:";

    /// <summary>The parser version recorded in ruleset provenance.</summary>
    public static string Version => "structural-v2";

    /// <summary>Parses the source; returns false when it holds no rule entries.</summary>
    public static bool TryParse(string text, out ImmutableArray<RulesetRuleEntry> entries)
    {
        ArgumentNullException.ThrowIfNull(text);
        var lines = LineBreak.Split(text);
        var matches = new Match?[lines.Length];
        var numbered = ImmutableArray.CreateBuilder<int>();
        for (var index = 0; index < lines.Length; index++)
        {
            lines[index] = lines[index].Trim();
            var match = RuleLine.Match(lines[index]);
            if (match.Success)
            {
                matches[index] = match;
                numbered.Add(index);
            }
        }

        if (numbered.Count == 0)
        {
            entries = [];
            return false;
        }

        var (start, end) = Span(numbered.ToImmutable(), matches, lines.Length);
        var parsed = ImmutableArray.CreateBuilder<EntryBuilder>();
        var seen = SortedKeyed.EmptySet();
        EntryBuilder? current = null;
        for (var index = start; index <= end; index++)
        {
            var line = lines[index];
            if (matches[index] is { } match)
            {
                var number = match.Groups["number"].Value;
                current = seen.Contains(number) ? null : new EntryBuilder(index, line, match);
                if (current is not null)
                {
                    seen = seen.Add(number);
                    parsed.Add(current);
                }
            }
            else if (line.Length == 0 || current is null)
            {
                continue;
            }
            else if (line.StartsWith(ExamplePrefix, StringComparison.Ordinal))
            {
                current.Examples.Add(line);
            }
            else
            {
                current.Body.Append('\n').Append(line);
            }
        }

        entries = [.. parsed.Select(static builder => builder.Build())];
        return true;
    }

    /// <summary>
    /// The first and last line index kept. The span starts at the second occurrence of the first
    /// number when it recurs before the first subrule, and otherwise at the first numbered line.
    /// It ends at the last subrule, or at the last line when the source has no subrule.
    /// </summary>
    private static (int Start, int End) Span(ImmutableArray<int> numbered, Match?[] matches, int lineCount)
    {
        string Number(int index) => matches[index]!.Groups["number"].Value;
        bool IsSubrule(int index) => Number(index).Contains('.', StringComparison.Ordinal);

        var subrules = numbered.Where(IsSubrule).ToImmutableArray();
        if (subrules.IsEmpty)
        {
            return (numbered[0], lineCount - 1);
        }

        var first = Number(numbered[0]);
        var recurrence = numbered.Skip(1)
            .TakeWhile(index => index < subrules[0])
            .Where(index => string.Equals(Number(index), first, StringComparison.Ordinal))
            .DefaultIfEmpty(numbered[0])
            .First();
        return (recurrence, subrules[^1]);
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

    /// <summary>One kept numbered line, collecting its continuation lines and examples.</summary>
    private sealed class EntryBuilder(int index, string line, Match match)
    {
        public StringBuilder Body { get; } = new(match.Groups["body"].Value.Trim());

        public ImmutableArray<string>.Builder Examples { get; } = ImmutableArray.CreateBuilder<string>();

        public RulesetRuleEntry Build()
        {
            var number = match.Groups["number"].Value;
            var segments = number.Count(static symbol => symbol == '.') + 1;
            var lettered = char.IsAsciiLetterLower(number[^1]);
            return new RulesetRuleEntry
            {
                Number = number,
                ParentNumber = ParentNumber(number, lettered),
                Title = IsTopLevel(number) ? EmptyAsNull(match.Groups["body"].Value.Trim().TrimEnd('.')) : null,
                Depth = lettered ? segments + 1 : segments,
                OrderIndex = index,
                EntryDigest = Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(line))),
                Body = Body.ToString(),
                Examples = Examples.ToImmutable(),
            };
        }
    }
}
