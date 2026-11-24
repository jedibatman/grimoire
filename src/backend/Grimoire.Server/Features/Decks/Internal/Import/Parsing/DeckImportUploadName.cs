namespace Grimoire.Server.Features.Decks.Internal.Import.Parsing;

/// <summary>
/// The upload file-name check: the name's extension (see <see cref="Extension"/>), lowercased
/// by <see cref="DeckImportText.Downcase"/>, must be one of <see cref="SupportedExtensions"/>.
/// </summary>
internal static class DeckImportUploadName
{
    /// <summary>The supported upload extensions.</summary>
    public static IReadOnlyList<string> SupportedExtensions { get; } = [".txt", ".dec", ".deck", ".list"];

    /// <summary>
    /// Whether a client file name has a supported extension. A name with no extension, a
    /// dot file such as <c>.txt</c>, and a missing name are all unsupported.
    /// </summary>
    public static bool IsSupported(string? clientName) =>
        clientName is not null &&
        SupportedExtensions.Contains(DeckImportText.Downcase(Extension(clientName)), StringComparer.Ordinal);

    /// <summary>
    /// A file name's extension: from the last dot to the end, unless that dot starts the name
    /// or a <c>/</c> follows the character before it, in which case the extension is empty.
    /// </summary>
    public static string Extension(string name)
    {
        var dot = name.LastIndexOf('.');
        if (dot <= 0)
        {
            return string.Empty;
        }

        return name.IndexOf('/', dot - 1) >= 0 ? string.Empty : name[dot..];
    }
}
