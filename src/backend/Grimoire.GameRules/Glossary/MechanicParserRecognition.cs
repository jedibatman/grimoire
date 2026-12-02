namespace Grimoire.GameRules.Glossary;

/// <summary>How the Oracle compiler's grammar reads a mechanic's catalog keywords.</summary>
public enum MechanicParserRecognition
{
    /// <summary>A lowerable keyword-table entry names one, or a production declares one among its keyword facts.</summary>
    Lowerable,

    /// <summary>A keyword-table entry that is not lowerable names one, and no production declares one.</summary>
    Recognized,

    /// <summary>Only the grammar's generic keyword node, which carries no capability, would read it.</summary>
    CatalogOnly,
}
