using System.Globalization;

namespace Grimoire.Server.Features.Decks.Internal.Construction;

/// <summary>The field error messages of construction value validation.</summary>
internal static class DeckConstructionMessages
{
    public const string Blank = "can't be blank";
    public const string Invalid = "is invalid";
    public const string NameTooLong = "should be at most 120 character(s)";
    public const string NotesTooLong = "should be at most 1000 character(s)";
    public const string QuantityNotPositive = "must be greater than 0";
    public const string QuantityNegative = "must be greater than or equal to 0";
    public const string QuantityTooLarge = "must be less than or equal to 2147483647";
    public const string DoesNotExist = "does not exist";
    public const string AlreadyCommander = "is already selected as a commander";
    public const string AlreadyDesignated = "has already been taken";
    public const string PrintOfAnotherCard = "does not belong to the selected card";
}

/// <summary>
/// Value validation for deck metadata, entries, and commanders: trimming, grapheme-counted
/// lengths, and exact token matching. Errors accumulate per <see cref="DeckRequestFields"/> key.
/// </summary>
internal static class DeckConstructionRules
{
    public const int MaxNameLength = 120;
    public const int MaxNotesLength = 1_000;

    /// <summary>Trims with <see cref="string.Trim()"/>; the stored name and notes never carry outer whitespace.</summary>
    public static string? Trim(string? value) => value?.Trim();

    /// <summary>Trimmed notes, or null for absent, empty, or whitespace-only notes.</summary>
    public static string? Notes(string? value) => string.IsNullOrWhiteSpace(value) ? null : value.Trim();

    /// <summary>The number of extended grapheme clusters (<see cref="StringInfo"/> text elements).</summary>
    public static int Graphemes(string value) => new StringInfo(value).LengthInTextElements;

    public static void Name(string? trimmed, Dictionary<string, List<string>> errors)
    {
        if (string.IsNullOrEmpty(trimmed))
        {
            Add(errors, DeckRequestFields.Name, DeckConstructionMessages.Blank);
        }
        else if (Graphemes(trimmed) > MaxNameLength)
        {
            Add(errors, DeckRequestFields.Name, DeckConstructionMessages.NameTooLong);
        }
    }

    public static void Format(string format, Dictionary<string, List<string>> errors)
    {
        if (!DeckConstructionTokens.Formats.Contains(format, StringComparer.Ordinal))
        {
            Add(errors, DeckRequestFields.Format, DeckConstructionMessages.Invalid);
        }
    }

    public static void NotesLength(string? notes, Dictionary<string, List<string>> errors)
    {
        if (notes is not null && Graphemes(notes) > MaxNotesLength)
        {
            Add(errors, DeckRequestFields.Notes, DeckConstructionMessages.NotesTooLong);
        }
    }

    public static bool IsEntrySection(string? section) =>
        section is not null && DeckConstructionTokens.EntrySections.Contains(section, StringComparer.Ordinal);

    public static bool IsRole(string role) => DeckConstructionTokens.CommanderRoles.Contains(role, StringComparer.Ordinal);

    public static void Add(Dictionary<string, List<string>> errors, string field, string message)
    {
        if (!errors.TryGetValue(field, out var messages))
        {
            messages = [];
            errors[field] = messages;
        }

        messages.Add(message);
    }

    public static IReadOnlyDictionary<string, IReadOnlyList<string>> Freeze(Dictionary<string, List<string>> errors) =>
        errors.ToDictionary(
            static pair => pair.Key,
            static pair => (IReadOnlyList<string>)pair.Value.AsReadOnly(),
            StringComparer.Ordinal);
}
