namespace Grimoire.Server.Features.Decks.Internal.Import.Parsing;

/// <summary>
/// The upload file-name check, ported from Phoenix <c>DeckLive.Show</c>'s
/// <c>supported_import_upload_name?/1</c> and <c>Decks.Import.supported_upload_extensions/0</c>
/// (migrate-decks-and-import design Decision 6): the extension as <c>Path.extname/1</c>
/// gives it, lowercased by <c>String.downcase/1</c>, must be one of four.
/// </summary>
internal static class DeckImportUploadName
{
    /// <summary><c>supported_upload_extensions/0</c>, in Phoenix's order.</summary>
    public static IReadOnlyList<string> SupportedExtensions { get; } = [".txt", ".dec", ".deck", ".list"];

    /// <summary>
    /// Whether a client file name has a supported extension. A name with no extension, a
    /// dot file such as <c>.txt</c>, and a missing name are all unsupported.
    /// </summary>
    public static bool IsSupported(string? clientName) =>
        clientName is not null &&
        SupportedExtensions.Contains(DeckImportElixirText.Downcase(Extension(clientName)), StringComparer.Ordinal);

    /// <summary>
    /// <c>Path.extname/1</c> (Erlang <c>filename:extension/1</c> on a Unix binary): from the
    /// last dot, unless that dot starts the name or a <c>/</c> follows the character before
    /// it; otherwise empty.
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
