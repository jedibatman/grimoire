using Xunit.v3;

namespace Grimoire.GameRules.Tests.RuleIndex;

/// <summary>
/// Marks a test that checks a library contract, such as hashing, replay, viewer projection, trusted
/// input, memoization, the seeded walker, or code-set naming, rather than a game rule. The test gets
/// the trait <c>Rule=none</c>.
/// </summary>
[AttributeUsage(AttributeTargets.Method)]
public sealed class LibraryContractAttribute : Attribute, ITraitAttribute
{
    /// <summary>The trait value of a library-contract test.</summary>
    public const string TraitValue = "none";

    public IReadOnlyCollection<KeyValuePair<string, string>> GetTraits() =>
        [new(RuleAttribute.TraitName, TraitValue)];
}
