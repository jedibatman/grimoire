using Grimoire.Server.Features.Catalog.Contracts;

namespace Grimoire.Server.Features.Catalog.Internal.Rules;

/// <summary>
/// The Elixir string operations the Phoenix catalog relies on, where .NET's defaults
/// differ. Product rules use these instead of the .NET equivalents so ported comparisons,
/// case changes, and blank checks behave as Phoenix's did. The case mapping and binary
/// order live in the published <see cref="ElixirCaseMapping"/>.
/// </summary>
internal static class ElixirText
{
    /// <inheritdoc cref="ElixirCaseMapping.Downcase(string)"/>
    public static string Downcase(string value) => ElixirCaseMapping.Downcase(value);

    /// <inheritdoc cref="ElixirCaseMapping.Upcase(string)"/>
    public static string Upcase(string value) => ElixirCaseMapping.Upcase(value);

    /// <inheritdoc cref="ElixirCaseMapping.Capitalize(string)"/>
    public static string Capitalize(string value) => ElixirCaseMapping.Capitalize(value);

    /// <inheritdoc cref="ElixirCaseMapping.CompareBinary(string?, string?)"/>
    public static int CompareBinary(string? left, string? right) => ElixirCaseMapping.CompareBinary(left, right);

    /// <inheritdoc cref="ElixirCaseMapping.BinaryComparer"/>
    public static IComparer<string> BinaryComparer => ElixirCaseMapping.BinaryComparer;

    /// <summary><c>String.trim(value) == ""</c>.</summary>
    public static bool IsBlank(string value)
    {
        ArgumentNullException.ThrowIfNull(value);
        return PhoenixWhitespace.Trim(value).Length == 0;
    }
}
