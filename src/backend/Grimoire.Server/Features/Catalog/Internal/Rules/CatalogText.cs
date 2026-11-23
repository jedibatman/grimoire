using Grimoire.Server.Features.Catalog.Contracts;

namespace Grimoire.Server.Features.Catalog.Internal.Rules;

/// <summary>
/// The Elixir string operations the Phoenix catalog relies on, where .NET's defaults
/// differ. Product rules use these instead of the .NET equivalents so ported comparisons,
/// case changes, and blank checks behave as Phoenix's did. The case mapping and binary
/// order live in the published <see cref="TextCaseMapping"/>.
/// </summary>
internal static class CatalogText
{
    /// <inheritdoc cref="TextCaseMapping.Downcase(string)"/>
    public static string Downcase(string value) => TextCaseMapping.Downcase(value);

    /// <inheritdoc cref="TextCaseMapping.Upcase(string)"/>
    public static string Upcase(string value) => TextCaseMapping.Upcase(value);

    /// <inheritdoc cref="TextCaseMapping.Capitalize(string)"/>
    public static string Capitalize(string value) => TextCaseMapping.Capitalize(value);

    /// <inheritdoc cref="TextCaseMapping.CompareBinary(string?, string?)"/>
    public static int CompareBinary(string? left, string? right) => TextCaseMapping.CompareBinary(left, right);

    /// <inheritdoc cref="TextCaseMapping.BinaryComparer"/>
    public static IComparer<string> BinaryComparer => TextCaseMapping.BinaryComparer;

    /// <summary><c>String.trim(value) == ""</c>.</summary>
    public static bool IsBlank(string value)
    {
        ArgumentNullException.ThrowIfNull(value);
        return UnicodeWhitespace.Trim(value).Length == 0;
    }
}
