using System.Text.RegularExpressions;

namespace Grimoire.GameRules.Tests.RuleIndex;

/// <summary>
/// Comprehensive Rules numbers as tests declare them: three digits, an optional numbered
/// subrule, and an optional lowercase letter, such as 704, 704.5, or 704.5g.
/// </summary>
internal static partial class RuleNumbers
{
    /// <summary>Whether <paramref name="number"/> has the form of a rule number.</summary>
    public static bool IsValid(string? number) => number is not null && Format().IsMatch(number);

    /// <summary>
    /// The number and each ancestor, most specific first: 704.5g gives 704.5g, 704.5, and 704.
    /// The hierarchy is the one <c>RulesetStructureParser</c> uses for its parent numbers.
    /// </summary>
    public static IReadOnlyList<string> SelfAndAncestors(string number)
    {
        if (!IsValid(number))
        {
            throw new ArgumentException("The value is not a rule number.", nameof(number));
        }

        var chain = new List<string> { number };
        var current = number;
        while (current.Length > 3)
        {
            current = char.IsAsciiLetterLower(current[^1]) ? current[..^1] : current[..current.LastIndexOf('.')];
            chain.Add(current);
        }

        return chain;
    }

    /// <summary>Whether a test declaring <paramref name="number"/> covers <paramref name="anchor"/>.</summary>
    public static bool Covers(string anchor, string number)
    {
        if (!IsValid(anchor))
        {
            throw new ArgumentException("The anchor is not a rule number.", nameof(anchor));
        }

        return SelfAndAncestors(number).Contains(anchor, StringComparer.Ordinal);
    }

    [GeneratedRegex(@"\A[1-9][0-9]{2}(\.[1-9][0-9]*[a-z]?)?\z", RegexOptions.CultureInvariant)]
    private static partial Regex Format();
}
