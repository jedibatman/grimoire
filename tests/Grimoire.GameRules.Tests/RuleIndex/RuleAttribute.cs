using Xunit.v3;

namespace Grimoire.GameRules.Tests.RuleIndex;

/// <summary>
/// Declares a Comprehensive Rules number a test checks, by number only. The test gets the trait
/// <c>Rule</c> for the number and each ancestor, so <c>--filter-trait "Rule=704"</c> selects every
/// test under 704. The index test refuses a malformed number.
/// </summary>
[AttributeUsage(AttributeTargets.Method, AllowMultiple = true)]
public sealed class RuleAttribute(string number) : Attribute, ITraitAttribute
{
    /// <summary>The trait name both rule-index attributes use.</summary>
    public const string TraitName = "Rule";

    public string Number { get; } = number;

    /// <summary>
    /// The number and each ancestor, most specific first. xUnit calls this during discovery, so it
    /// never throws: a malformed number is returned as its raw value with no ancestors.
    /// </summary>
    public IReadOnlyCollection<KeyValuePair<string, string>> GetTraits()
    {
        var values = RuleNumbers.IsValid(Number) ? RuleNumbers.SelfAndAncestors(Number) : [Number ?? string.Empty];
        return [.. values.Select(static value => new KeyValuePair<string, string>(TraitName, value))];
    }
}
