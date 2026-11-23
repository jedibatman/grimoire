using System.Text.Json;

namespace Grimoire.Server.Features.Collection.Internal.Http;

/// <summary>What the envelope check found in a write body.</summary>
internal enum CollectionCardBodyStatus
{
    /// <summary>The body is a JSON object with a <c>card</c> member, of any JSON type.</summary>
    Present,

    /// <summary>A <c>Content-Type</c> is present and is not JSON.</summary>
    UnsupportedMediaType,

    /// <summary>The body is not valid JSON, not a top-level object, or has no <c>card</c> member.</summary>
    Malformed
}

/// <summary>The envelope check's result and, when present, the raw <c>card</c> member.</summary>
internal readonly record struct CollectionCardBody(CollectionCardBodyStatus Status, JsonElement Card)
{
    /// <summary>The body member that holds the card fields.</summary>
    public const string CardMember = "card";

    /// <summary>The largest accepted write body: 16 KiB, as the account and import routes.</summary>
    public const int MaxBodyBytes = 16 * 1024;

    /// <summary>
    /// The body envelope (design Decision 7): a present non-JSON <c>Content-Type</c> is
    /// refused, a missing one is read as JSON, and the body must be one JSON object with a
    /// <c>card</c> member. The member is returned raw; the binder casts it loosely later, as
    /// Ecto does, rather than through the strict global serializer.
    /// </summary>
    public static async Task<CollectionCardBody> ReadAsync(HttpRequest request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);

        if (!string.IsNullOrEmpty(request.ContentType) && !request.HasJsonContentType())
        {
            return new CollectionCardBody(CollectionCardBodyStatus.UnsupportedMediaType, default);
        }

        if (request.ContentLength > MaxBodyBytes)
        {
            return Malformed;
        }

        var buffer = new byte[MaxBodyBytes + 1];
        var length = 0;
        int read;
        while (length < buffer.Length &&
               (read = await request.Body.ReadAsync(buffer.AsMemory(length), cancellationToken)) > 0)
        {
            length += read;
        }

        if (length is 0 or > MaxBodyBytes)
        {
            return Malformed;
        }

        try
        {
            using var document = JsonDocument.Parse(buffer.AsMemory(0, length));
            var root = document.RootElement;
            return root.ValueKind == JsonValueKind.Object && root.TryGetProperty(CardMember, out var card)
                ? new CollectionCardBody(CollectionCardBodyStatus.Present, card.Clone())
                : Malformed;
        }
        catch (JsonException)
        {
            return Malformed;
        }
    }

    private static CollectionCardBody Malformed => new(CollectionCardBodyStatus.Malformed, default);
}
