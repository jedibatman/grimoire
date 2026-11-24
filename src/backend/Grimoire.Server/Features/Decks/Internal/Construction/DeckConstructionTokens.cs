namespace Grimoire.Server.Features.Decks.Internal.Construction;

/// <summary>
/// The stored and wire tokens of deck construction. Every token is lowercase snake_case and
/// is stored in the deck tables as written here.
/// </summary>
internal static class DeckConstructionTokens
{
    /// <summary>The format a deck gets when a create request names none.</summary>
    public const string DefaultFormat = "commander";

    /// <summary>The role a commander designation gets when a request names none.</summary>
    public const string DefaultCommanderRole = "commander";

    /// <summary>The thirteen deck formats, in the order a format picker lists them.</summary>
    public static IReadOnlyList<string> Formats { get; } =
    [
        "commander",
        "standard",
        "pioneer",
        "modern",
        "legacy",
        "vintage",
        "pauper",
        "explorer",
        "historic",
        "timeless",
        "alchemy",
        "brawl",
        "oathbreaker"
    ];

    /// <summary>The three entry sections, in section priority order. The command zone is not one.</summary>
    public static IReadOnlyList<string> EntrySections { get; } = ["mainboard", "sideboard", "maybeboard"];

    /// <summary>The four stored commander roles.</summary>
    public static IReadOnlyList<string> CommanderRoles { get; } = ["commander", "partner", "background", "special"];

    /// <summary>The token of a section: its snake_case name.</summary>
    public static string ToToken(DeckSection section) => section switch
    {
        DeckSection.Mainboard => "mainboard",
        DeckSection.Sideboard => "sideboard",
        DeckSection.Maybeboard => "maybeboard",
        DeckSection.Commander => "commander",
        _ => throw new ArgumentOutOfRangeException(nameof(section), section, null)
    };
}

/// <summary>
/// The camelCase field keys of deck validation failures. The transport uses them for
/// request-syntax failures and the services for value failures, so one field always has one
/// key on the wire.
/// </summary>
internal static class DeckRequestFields
{
    public const string Name = "name";
    public const string Format = "format";
    public const string Notes = "notes";
    public const string ImportText = "importText";
    public const string Section = "section";
    public const string OracleCardId = "oracleCardId";
    public const string CatalogPrintId = "catalogPrintId";
    public const string Quantity = "quantity";
    public const string Role = "role";
    public const string Mode = "mode";
    public const string Text = "text";
    public const string DeckFingerprint = "deckFingerprint";
    public const string PreviewFingerprint = "previewFingerprint";
    public const string File = "file";
}
