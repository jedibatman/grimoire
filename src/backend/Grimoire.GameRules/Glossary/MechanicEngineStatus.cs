namespace Grimoire.GameRules.Glossary;

/// <summary>
/// How much of a mechanic the engine implements, from its capabilities' presence. It describes the
/// mechanic and never grants any card support.
/// </summary>
public enum MechanicEngineStatus
{
    /// <summary>The mechanic has at least one capability, and every one is present.</summary>
    Implemented,

    /// <summary>Some of the mechanic's capabilities are present, and some are not.</summary>
    Partial,

    /// <summary>The mechanic has no capability, and the compiler lowers it without one.</summary>
    NoCapabilityNeeded,

    /// <summary>None of the mechanic's capabilities is present, or it has none and is not lowerable.</summary>
    NotImplemented,
}
