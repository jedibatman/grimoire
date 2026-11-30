// Probe methods for the rule-index checks. None carries a fact attribute, so xUnit never runs
// them and the assembly-wide checks never see them; the probes pass them to each check directly.

namespace Grimoire.GameRules.Tests.RuleIndex.Probes
{
    /// <summary>Probes outside the probe scope namespace.</summary>
    internal static class OutOfScopeProbes
    {
        [LibraryContract]
        internal static void Contract()
        {
        }

        internal static void UnclassifiedButOutOfScope()
        {
        }
    }

    /// <summary>A class and a method carrying a trait other than Rule, for the trait collector's probe.</summary>
    [Trait("Probe", "class")]
    internal static class TraitProbes
    {
        [Trait("Probe", "method")]
        internal static void Method()
        {
        }
    }
}

namespace Grimoire.GameRules.Tests.RuleIndex.Probes.EngineSibling
{
    /// <summary>Probes in a namespace that shares the scope's prefix but is not beneath it.</summary>
    internal static class SiblingProbes
    {
        [LibraryContract]
        internal static void Contract()
        {
        }

        internal static void UnclassifiedButOutOfScope()
        {
        }
    }
}

namespace Grimoire.GameRules.Tests.RuleIndex.Probes.Engine
{
    /// <summary>Probes inside the probe scope namespace.</summary>
    internal static class InScopeProbes
    {
        [Rule("704.5g")]
        [Rule("903.8")]
        internal static void WellFormed()
        {
        }

        [LibraryContract]
        internal static void Contract()
        {
        }

        internal static void Unclassified()
        {
        }

        [Rule("704.5g")]
        [LibraryContract]
        internal static void Both()
        {
        }

        [Rule("7045")]
        [Rule("704.5G")]
        internal static void Malformed()
        {
        }

        [Rule("704.5g")]
        [Rule("704.5g")]
        internal static void Repeated()
        {
        }
    }
}
