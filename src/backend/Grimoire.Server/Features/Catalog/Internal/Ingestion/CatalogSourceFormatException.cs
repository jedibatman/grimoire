namespace Grimoire.Server.Features.Catalog.Internal.Ingestion;

/// <summary>
/// A catalog source the import cannot decode: malformed JSON, a gzip error, an element
/// that is not an object, or a value Phoenix's insert would have rejected. During
/// streaming it marks the audit <c>failed</c> (design Decision 7). Messages name the
/// element index and field, never payload content or a full server-local path.
/// </summary>
internal sealed class CatalogSourceFormatException : Exception
{
    public CatalogSourceFormatException()
    {
    }

    public CatalogSourceFormatException(string message)
        : base(message)
    {
    }

    public CatalogSourceFormatException(string message, Exception innerException)
        : base(message, innerException)
    {
    }
}
