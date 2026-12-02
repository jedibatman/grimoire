using System.Text.Json;
using Microsoft.AspNetCore.Http.Features;
using Microsoft.AspNetCore.WebUtilities;
using Microsoft.Net.Http.Headers;

namespace Grimoire.Server.Features.Collection.Internal.Http;

/// <summary>
/// Reads the import request bodies by hand, so the transport decides every syntax failure
/// itself and nothing binds through the strict global serializer. A body is read whole, up to
/// its route's limit, before any member is examined. Nothing here logs.
/// </summary>
internal static class CollectionImportBodies
{
    /// <summary>The preview body limit: the 2 MiB import limit plus 64 KiB of multipart framing.</summary>
    public const int PreviewMaxBodyBytes = 2_162_688;

    /// <summary>The apply body limit: 2 MiB of source text survives JSON escaping.</summary>
    public const int ApplyMaxBodyBytes = 4_718_592;

    public const string FileField = "file";
    public const string SourceTextField = "sourceText";
    public const string PreviewFingerprintField = "previewFingerprint";
    public const string BodyField = "body";

    private const string MultipartFormData = "multipart/form-data";
    private const string FormDataDisposition = "form-data";
    private const int MaxBoundaryLength = 70;
    private const int InitialBufferBytes = 16 * 1024;

    /// <summary>The whole body, or null when its declared or read length exceeds <paramref name="limit"/>.</summary>
    public static async Task<ReadOnlyMemory<byte>?> ReadAsync(HttpRequest request, int limit, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (request.ContentLength > limit)
        {
            return null;
        }

        var buffer = new byte[request.ContentLength is { } declared ? (int)declared + 1 : InitialBufferBytes];
        var length = 0;
        try
        {
            while (true)
            {
                if (length == buffer.Length)
                {
                    if (length > limit)
                    {
                        break;
                    }

                    Array.Resize(ref buffer, Math.Min(buffer.Length * 2, limit + 1));
                }

                var read = await request.Body.ReadAsync(buffer.AsMemory(length), cancellationToken);
                if (read == 0)
                {
                    break;
                }

                length += read;
            }
        }
        catch (BadHttpRequestException exception) when (exception.StatusCode == StatusCodes.Status413PayloadTooLarge)
        {
            return null;
        }

        return length > limit ? null : buffer.AsMemory(0, length);
    }

    /// <summary>
    /// The contents of every <c>file</c> part of a <c>multipart/form-data</c> body, in body
    /// order; a part with an empty file name, as a browser sends for no chosen file, is a field
    /// and is not counted. Any other media type, or a body that is not well-formed multipart,
    /// has no files. When request protection has already read the form, that form is used and
    /// null answers a declared or file length over <see cref="PreviewMaxBodyBytes"/>.
    /// </summary>
    public static async Task<IReadOnlyList<byte[]>?> ReadFilesAsync(
        HttpRequest request,
        ReadOnlyMemory<byte> body,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (request.HttpContext.Features.Get<IFormFeature>()?.Form is { } form)
        {
            if (request.ContentLength > PreviewMaxBodyBytes || form.Files.Sum(static file => file.Length) > PreviewMaxBodyBytes)
            {
                return null;
            }

            var formFiles = new List<byte[]>();
            foreach (var file in form.Files.Where(static file => string.Equals(file.Name, FileField, StringComparison.Ordinal)))
            {
                using var content = new MemoryStream();
                await using (var stream = file.OpenReadStream())
                {
                    await stream.CopyToAsync(content, cancellationToken);
                }

                formFiles.Add(content.ToArray());
            }

            return formFiles;
        }

        if (!MediaTypeHeaderValue.TryParse(request.ContentType, out var mediaType) ||
            !mediaType.MediaType.Equals(MultipartFormData, StringComparison.OrdinalIgnoreCase) ||
            HeaderUtilities.RemoveQuotes(mediaType.Boundary).Value is not { Length: > 0 and <= MaxBoundaryLength } boundary)
        {
            return [];
        }

        var files = new List<byte[]>();
        try
        {
            using var stream = new MemoryStream(body.ToArray(), writable: false);
            var reader = new MultipartReader(boundary, stream) { BodyLengthLimit = PreviewMaxBodyBytes };
            while (await reader.ReadNextSectionAsync(cancellationToken) is { } section)
            {
                if (!ContentDispositionHeaderValue.TryParse(section.ContentDisposition, out var disposition) ||
                    !disposition.DispositionType.Equals(FormDataDisposition, StringComparison.Ordinal) ||
                    !disposition.IsFileDisposition() ||
                    !string.Equals(HeaderUtilities.RemoveQuotes(disposition.Name).Value, FileField, StringComparison.Ordinal))
                {
                    continue;
                }

                using var content = new MemoryStream();
                await section.Body.CopyToAsync(content, cancellationToken);
                files.Add(content.ToArray());
            }
        }
        catch (Exception exception) when (exception is InvalidDataException or IOException)
        {
            return [];
        }

        return files;
    }

    /// <summary>
    /// The apply members of a JSON body already read, with field errors keyed by camelCase
    /// member. A present <c>Content-Type</c> that is not JSON, an empty body, malformed JSON,
    /// or a top-level value other than an object fails as a whole under <c>body</c>. A member
    /// that is missing, null, or only whitespace is blank; one that is not a string is
    /// invalid. The source text is kept exactly as sent.
    /// </summary>
    public static (string? SourceText, string? PreviewFingerprint, Dictionary<string, IReadOnlyList<string>> Errors) ReadApply(
        HttpRequest request,
        ReadOnlyMemory<byte> body)
    {
        ArgumentNullException.ThrowIfNull(request);
        var errors = new Dictionary<string, IReadOnlyList<string>>(StringComparer.Ordinal);
        if ((!string.IsNullOrEmpty(request.ContentType) && !request.HasJsonContentType()) || body.IsEmpty)
        {
            errors[BodyField] = [CollectionFailureText.BodyNotObject];
            return (null, null, errors);
        }

        try
        {
            using var document = JsonDocument.Parse(body);
            if (document.RootElement.ValueKind != JsonValueKind.Object)
            {
                errors[BodyField] = [CollectionFailureText.BodyNotObject];
                return (null, null, errors);
            }

            var sourceText = RequiredString(document.RootElement, SourceTextField, errors);
            var previewFingerprint = RequiredString(document.RootElement, PreviewFingerprintField, errors);
            return (sourceText, previewFingerprint, errors);
        }
        catch (JsonException)
        {
            errors[BodyField] = [CollectionFailureText.BodyNotObject];
            return (null, null, errors);
        }
    }

    private static string? RequiredString(JsonElement root, string member, Dictionary<string, IReadOnlyList<string>> errors)
    {
        if (!root.TryGetProperty(member, out var value) || value.ValueKind == JsonValueKind.Null)
        {
            errors[member] = [CollectionFailureText.Blank];
            return null;
        }

        if (value.ValueKind != JsonValueKind.String)
        {
            errors[member] = [CollectionFailureText.InvalidCardMessage];
            return null;
        }

        string text;
        try
        {
            text = value.GetString()!;
        }
        catch (InvalidOperationException)
        {
            // An escaped lone surrogate does not decode to a string.
            errors[member] = [CollectionFailureText.InvalidCardMessage];
            return null;
        }

        if (string.IsNullOrWhiteSpace(text))
        {
            errors[member] = [CollectionFailureText.Blank];
            return null;
        }

        return text;
    }
}
