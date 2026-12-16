using System.Text;
using Grimoire.Server.Features.Collection.Internal.Portability;
using Microsoft.AspNetCore.Http.Features;
using Microsoft.AspNetCore.WebUtilities;
using Microsoft.Net.Http.Headers;

namespace Grimoire.Server.Features.Collection.Internal.Http;

/// <summary>
/// The parts of an import request body: every <c>file</c> part's bytes, and every <c>mode</c>
/// and <c>previewFingerprint</c> field, each in body order.
/// </summary>
internal sealed record CollectionImportUpload(
    IReadOnlyList<byte[]> Files,
    IReadOnlyList<string> Modes,
    IReadOnlyList<string> PreviewFingerprints)
{
    public static CollectionImportUpload Empty { get; } = new([], [], []);
}

/// <summary>A valid import request: the one file, the format's mode, and on apply the preview fingerprint.</summary>
internal sealed record CollectionImportRequest(ReadOnlyMemory<byte> File, string Mode, string? PreviewFingerprint);

/// <summary>
/// Reads the request bodies of the import routes and the undo route by hand, so the transport
/// decides every syntax failure itself and nothing binds through the strict global serializer.
/// A body is read whole, up to its limit, before any member is examined. Nothing here logs.
/// </summary>
internal static class CollectionImportBodies
{
    public const string FileField = "file";
    public const string ModeField = "mode";
    public const string PreviewFingerprintField = "previewFingerprint";

    private const string MultipartFormData = "multipart/form-data";
    private const string FormDataDisposition = "form-data";
    private const int MaxBoundaryLength = 70;
    private const int InitialBufferBytes = 16 * 1024;
    private const int FingerprintLength = 64;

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
    /// The <c>file</c> parts and the <c>mode</c> and <c>previewFingerprint</c> fields of a
    /// <c>multipart/form-data</c> body. A file part is one whose disposition names a file name;
    /// a part with an empty file name, as a browser sends for no chosen file, is a field and is
    /// not counted. Part names and the <c>form-data</c> disposition match ordinally. Any other
    /// media type, a boundary longer than RFC 2046 allows, or a body that is not well-formed
    /// multipart, has no parts. When request protection has already read the form, that form is
    /// used, and null answers a declared or file length over <paramref name="limit"/>.
    /// </summary>
    public static async Task<CollectionImportUpload?> ReadUploadAsync(
        HttpRequest request,
        ReadOnlyMemory<byte> body,
        int limit,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (request.HttpContext.Features.Get<IFormFeature>()?.Form is { } form)
        {
            return request.ContentLength > limit || form.Files.Sum(static file => file.Length) > limit
                ? null
                : await FromFormAsync(form, cancellationToken);
        }

        if (!MediaTypeHeaderValue.TryParse(request.ContentType, out var mediaType) ||
            !mediaType.MediaType.Equals(MultipartFormData, StringComparison.OrdinalIgnoreCase) ||
            HeaderUtilities.RemoveQuotes(mediaType.Boundary).Value is not { Length: > 0 and <= MaxBoundaryLength } boundary)
        {
            return CollectionImportUpload.Empty;
        }

        var files = new List<byte[]>();
        var modes = new List<string>();
        var fingerprints = new List<string>();
        try
        {
            using var stream = new MemoryStream(body.ToArray(), writable: false);
            var reader = new MultipartReader(boundary, stream) { BodyLengthLimit = limit };
            while (await reader.ReadNextSectionAsync(cancellationToken) is { } section)
            {
                if (!ContentDispositionHeaderValue.TryParse(section.ContentDisposition, out var disposition) ||
                    !disposition.DispositionType.Equals(FormDataDisposition, StringComparison.Ordinal))
                {
                    continue;
                }

                var name = HeaderUtilities.RemoveQuotes(disposition.Name).Value;
                using var content = new MemoryStream();
                await section.Body.CopyToAsync(content, cancellationToken);
                if (disposition.IsFileDisposition())
                {
                    if (string.Equals(name, FileField, StringComparison.Ordinal))
                    {
                        files.Add(content.ToArray());
                    }
                }
                else if (string.Equals(name, ModeField, StringComparison.Ordinal))
                {
                    modes.Add(Encoding.UTF8.GetString(content.ToArray()));
                }
                else if (string.Equals(name, PreviewFingerprintField, StringComparison.Ordinal))
                {
                    fingerprints.Add(Encoding.UTF8.GetString(content.ToArray()));
                }
            }
        }
        catch (Exception exception) when (exception is InvalidDataException or IOException)
        {
            return CollectionImportUpload.Empty;
        }

        return new CollectionImportUpload(files, modes, fingerprints);
    }

    /// <summary>
    /// Checks an upload's members for <paramref name="provider"/>'s format, collecting every
    /// member's error keyed by camelCase name: exactly one file, exactly one of the format's
    /// modes, and on apply one preview fingerprint of 64 lowercase hex characters.
    /// </summary>
    public static (CollectionImportRequest? Request, Dictionary<string, IReadOnlyList<string>> Errors) Validate(
        CollectionImportUpload upload,
        ICollectionImportProvider provider,
        bool apply)
    {
        ArgumentNullException.ThrowIfNull(upload);
        ArgumentNullException.ThrowIfNull(provider);

        var errors = new Dictionary<string, IReadOnlyList<string>>(StringComparer.Ordinal);
        if (upload.Files.Count != 1)
        {
            errors[FileField] = [upload.Files.Count == 0 ? provider.MissingFileMessage : CollectionFailureText.TooManyFiles];
        }

        var mode = Single(upload.Modes, value => provider.Modes.Contains(value, StringComparer.Ordinal), ModeField, errors);
        var fingerprint = apply ? Single(upload.PreviewFingerprints, IsFingerprint, PreviewFingerprintField, errors) : null;
        return errors.Count > 0 || mode is null
            ? (null, errors)
            : (new CollectionImportRequest(upload.Files[0], mode, fingerprint), errors);
    }

    /// <summary>The one valid value of a field: none or a blank one is blank; two, or one <paramref name="isValid"/> refuses, is invalid.</summary>
    private static string? Single(
        IReadOnlyList<string> values,
        Func<string, bool> isValid,
        string field,
        Dictionary<string, IReadOnlyList<string>> errors)
    {
        if (values.Count == 0 || (values.Count == 1 && string.IsNullOrWhiteSpace(values[0])))
        {
            errors[field] = [CollectionFailureText.Blank];
            return null;
        }

        if (values.Count > 1 || !isValid(values[0]))
        {
            errors[field] = [CollectionFailureText.InvalidMember];
            return null;
        }

        return values[0];
    }

    private static bool IsFingerprint(string value) =>
        value.Length == FingerprintLength && value.All(static character => character is (>= '0' and <= '9') or (>= 'a' and <= 'f'));

    /// <summary>
    /// The upload from a form the framework already read. File part names match ordinally, as
    /// in the hand-read path. The framework merges field names that differ only in case under the
    /// first one's spelling, so a field matches when that spelling is exactly its name.
    /// </summary>
    private static async Task<CollectionImportUpload> FromFormAsync(IFormCollection form, CancellationToken cancellationToken)
    {
        var files = new List<byte[]>();
        foreach (var file in form.Files.Where(static file => string.Equals(file.Name, FileField, StringComparison.Ordinal)))
        {
            using var content = new MemoryStream();
            await using (var stream = file.OpenReadStream())
            {
                await stream.CopyToAsync(content, cancellationToken);
            }

            files.Add(content.ToArray());
        }

        return new CollectionImportUpload(files, Field(form, ModeField), Field(form, PreviewFingerprintField));
    }

    private static string[] Field(IFormCollection form, string name) =>
        form.Keys.Any(key => string.Equals(key, name, StringComparison.Ordinal))
            ? [.. form[name].Select(static value => value ?? string.Empty)]
            : [];
}
