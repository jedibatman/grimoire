namespace Grimoire.Server.Features.Catalog.Internal.Symbology;

/// <summary>
/// The embedded symbology copy, <c>symbology.v1.json</c>, read once per process. It stays
/// byte-equal to the Phoenix seed <c>src/priv/catalog/mtg/symbology_seed.json</c> until
/// cutover; a unit test enforces that.
/// </summary>
internal static class SymbologyDocument
{
    /// <summary>The manifest resource name the default embedding gives the copy.</summary>
    public const string ResourceName = "Grimoire.Server.Features.Catalog.Internal.Symbology.symbology.v1.json";

    private static readonly Lazy<byte[]> Bytes = new(Load);

    /// <summary>The UTF-8 JSON bytes exactly as embedded.</summary>
    public static ReadOnlyMemory<byte> Utf8Json => Bytes.Value;

    private static byte[] Load()
    {
        using var stream = typeof(SymbologyDocument).Assembly.GetManifestResourceStream(ResourceName)
            ?? throw new InvalidOperationException($"The embedded symbology document {ResourceName} is missing.");
        using var buffer = new MemoryStream();
        stream.CopyTo(buffer);

        return buffer.ToArray();
    }
}
