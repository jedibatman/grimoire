using System.Numerics;
using System.Text.Json;
using Grimoire.Server.Features.Decks.Internal.Construction;
using Grimoire.Server.Features.Decks.Internal.Import.Parsing;
using Grimoire.Server.Features.Decks.Internal.Import.Preview;
using Microsoft.AspNetCore.Http.Features;
using Microsoft.AspNetCore.WebUtilities;
using Microsoft.Net.Http.Headers;

namespace Grimoire.Server.Features.Decks.Internal.Http;

/// <summary>
/// Reads deck request bodies by hand, so the transport decides every syntax failure itself
/// and nothing binds through the strict global serializer. Every body is read whole, up to
/// <see cref="MaxBodyBytes"/>, before any member is examined. Nothing here logs.
/// </summary>
internal static class DeckRequestBodies
{
    /// <summary>
    /// The largest accepted body: 512 KiB on every JSON and multipart deck operation, so a
    /// 128,000-byte list survives JSON escaping and the parser answers the import size itself.
    /// </summary>
    public const int MaxBodyBytes = 512 * 1024;

    /// <summary>The multipart field holding the mode token.</summary>
    public const string ModeField = DeckRequestFields.Mode;

    /// <summary>The multipart field holding the deck-list file.</summary>
    public const string FileField = DeckRequestFields.File;

    private const string MultipartFormData = "multipart/form-data";
    private const string FormDataDisposition = "form-data";

    /// <summary>The longest multipart boundary RFC 2046 allows, as the framework's form reader enforces.</summary>
    private const int MaxBoundaryLength = 70;

    /// <summary>The first buffer for a body of undeclared length; it doubles up to the limit.</summary>
    private const int InitialBufferBytes = 16 * 1024;

    /// <summary>
    /// The whole body, or <see cref="BoundedBody.TooLarge"/> when its declared length or what
    /// is read exceeds <see cref="MaxBodyBytes"/>, or the server's own limit refuses it.
    /// </summary>
    public static async Task<BoundedBody> ReadAsync(HttpRequest request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);

        if (request.ContentLength > MaxBodyBytes)
        {
            return BoundedBody.Refused;
        }

        // A declared length sizes the buffer exactly, with one byte to spare so the end of the
        // body is seen; an undeclared one starts small and doubles to one byte past the limit.
        var buffer = new byte[request.ContentLength is { } declared ? (int)declared + 1 : InitialBufferBytes];
        var length = 0;
        try
        {
            while (true)
            {
                if (length == buffer.Length)
                {
                    if (length > MaxBodyBytes)
                    {
                        break;
                    }

                    Array.Resize(ref buffer, Math.Min(buffer.Length * 2, MaxBodyBytes + 1));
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
            return BoundedBody.Refused;
        }

        return length > MaxBodyBytes ? BoundedBody.Refused : new BoundedBody(buffer.AsMemory(0, length), false);
    }

    /// <summary>
    /// The JSON members of a body already read. A present <c>Content-Type</c> that is not JSON,
    /// an empty body, malformed JSON, or a top-level value other than an object fails as a
    /// whole under <see cref="DeckAnswers.BodyMember"/>; a missing <c>Content-Type</c> is read
    /// as JSON.
    /// </summary>
    public static DeckJsonMembers ParseJson(HttpRequest request, ReadOnlyMemory<byte> body)
    {
        ArgumentNullException.ThrowIfNull(request);

        if ((!string.IsNullOrEmpty(request.ContentType) && !request.HasJsonContentType()) || body.IsEmpty)
        {
            return DeckJsonMembers.NotAnObject();
        }

        try
        {
            using var document = JsonDocument.Parse(body);
            return document.RootElement.ValueKind == JsonValueKind.Object
                ? new DeckJsonMembers(document.RootElement.Clone())
                : DeckJsonMembers.NotAnObject();
        }
        catch (JsonException)
        {
            return DeckJsonMembers.NotAnObject();
        }
    }

    /// <summary>
    /// The <c>mode</c> fields and <c>file</c> parts of a <c>multipart/form-data</c> body. A
    /// file part is one whose disposition names a file name; a part with an empty file name,
    /// as a browser sends for no chosen file, is a field. Part names and the
    /// <c>form-data</c> disposition match ordinally and case-sensitively, as browsers send
    /// them. Any other media type, a boundary longer than RFC 2046 allows, or a body that is
    /// not well-formed multipart, has no fields and no files.
    /// <para>
    /// When request protection has already read the form (an antiforgery token sent as a form
    /// field instead of the header), that form is used, and its files are held to the same
    /// limit: <see cref="DeckUploadForm.TooLarge"/> when the declared length or the files'
    /// total length exceeds <see cref="MaxBodyBytes"/>. Under Kestrel the endpoint's request
    /// size limit already stops that form read, and request protection answers its own
    /// antiforgery <c>400</c> instead of <c>413</c>; the SPA sends the header, so this is an
    /// accepted edge.
    /// </para>
    /// </summary>
    public static async Task<DeckUploadForm> ParseUploadAsync(
        HttpRequest request,
        ReadOnlyMemory<byte> body,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);

        if (request.HttpContext.Features.Get<IFormFeature>()?.Form is { } form)
        {
            return request.ContentLength > MaxBodyBytes ||
                   form.Files.Sum(static file => file.Length) > MaxBodyBytes
                ? DeckUploadForm.Refused
                : await FromFormAsync(form, cancellationToken);
        }

        if (!MediaTypeHeaderValue.TryParse(request.ContentType, out var mediaType) ||
            !mediaType.MediaType.Equals(MultipartFormData, StringComparison.OrdinalIgnoreCase) ||
            HeaderUtilities.RemoveQuotes(mediaType.Boundary).Value is not { Length: > 0 and <= MaxBoundaryLength } boundary)
        {
            return DeckUploadForm.Empty;
        }

        var modes = new List<string>();
        var files = new List<DeckUploadFile>();
        try
        {
            using var stream = new MemoryStream(body.ToArray(), writable: false);
            var reader = new MultipartReader(boundary, stream) { BodyLengthLimit = MaxBodyBytes };
            while (await reader.ReadNextSectionAsync(cancellationToken) is { } section)
            {
                // IsFormDisposition is true only for a part without a file name, so the
                // disposition type is checked directly, ordinally as IsFileDisposition checks
                // it: both fields and files are form-data.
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
                        files.Add(new DeckUploadFile(FileName(disposition), content.ToArray()));
                    }
                }
                else if (string.Equals(name, ModeField, StringComparison.Ordinal))
                {
                    modes.Add(System.Text.Encoding.UTF8.GetString(content.ToArray()));
                }
            }
        }
        catch (Exception exception) when (exception is InvalidDataException or IOException)
        {
            return DeckUploadForm.Empty;
        }

        return new DeckUploadForm(modes, files);
    }

    /// <summary>
    /// The upload from a form the framework already read. File part names match ordinally,
    /// as in the hand-read path. The framework merges field names that differ only in case
    /// under the first one's spelling, so a <c>mode</c> field matches when that spelling is
    /// exactly <c>mode</c>.
    /// </summary>
    private static async Task<DeckUploadForm> FromFormAsync(IFormCollection form, CancellationToken cancellationToken)
    {
        var files = new List<DeckUploadFile>();
        foreach (var file in form.Files.Where(static file => string.Equals(file.Name, FileField, StringComparison.Ordinal)))
        {
            using var content = new MemoryStream();
            await using (var stream = file.OpenReadStream())
            {
                await stream.CopyToAsync(content, cancellationToken);
            }

            files.Add(new DeckUploadFile(file.FileName, content.ToArray()));
        }

        string[] modes =
        [
            .. form
                .Where(static field => string.Equals(field.Key, ModeField, StringComparison.Ordinal))
                .SelectMany(static field => field.Value.OfType<string>())
        ];
        return new DeckUploadForm(modes, files);
    }

    private static string? FileName(ContentDispositionHeaderValue disposition) =>
        disposition.FileNameStar.HasValue
            ? disposition.FileNameStar.Value
            : HeaderUtilities.RemoveQuotes(disposition.FileName).Value;
}

/// <summary>A request body read whole, or refused as larger than the deck body limit.</summary>
internal readonly record struct BoundedBody(ReadOnlyMemory<byte> Bytes, bool TooLarge)
{
    public static BoundedBody Refused => new(ReadOnlyMemory<byte>.Empty, true);
}

/// <summary>One uploaded <c>file</c> part: its client file name, if any, and its raw bytes.</summary>
internal sealed record DeckUploadFile(string? FileName, byte[] Content);

/// <summary>The <c>mode</c> field values and <c>file</c> parts of an upload, in body order.</summary>
internal sealed record DeckUploadForm(IReadOnlyList<string> Modes, IReadOnlyList<DeckUploadFile> Files)
{
    public static DeckUploadForm Empty { get; } = new([], []);

    /// <summary>An already-read form whose declared or file length exceeds the deck body limit.</summary>
    public static DeckUploadForm Refused { get; } = new([], []) { TooLarge = true };

    /// <summary>Whether the upload is refused with <c>413</c> before any syntax check.</summary>
    public bool TooLarge { get; private init; }

    /// <summary>
    /// The request-syntax checks of an upload, collected together: exactly one mode field
    /// holding one of the three tokens, and exactly one file part whose name has an accepted
    /// extension (case-folded; a name that is only an extension has none).
    /// </summary>
    public (DeckImportMode Mode, DeckUploadFile File)? Validate(DeckValidationErrors errors)
    {
        ArgumentNullException.ThrowIfNull(errors);

        DeckImportMode mode = default;
        if (Modes.Count != 1 || !DeckImportModeTokens.TryParse(Modes[0], out mode))
        {
            errors.Add(DeckRequestFields.Mode, DeckFailureText.InvalidMode);
        }

        DeckUploadFile? file = null;
        switch (Files.Count)
        {
            case 0:
                errors.Add(DeckRequestFields.File, DeckFailureText.NoFile);
                break;
            case > 1:
                errors.Add(DeckRequestFields.File, DeckFailureText.TooManyFiles);
                break;
            default:
                if (DeckImportUploadName.IsSupported(Files[0].FileName))
                {
                    file = Files[0];
                }
                else
                {
                    errors.Add(DeckRequestFields.File, DeckFailureText.UnsupportedFile);
                }

                break;
        }

        return errors.IsEmpty && file is not null ? (mode, file) : null;
    }
}

/// <summary>Field errors keyed by camelCase request member, each with its messages in order.</summary>
internal sealed class DeckValidationErrors
{
    private readonly Dictionary<string, List<string>> _errors = new(StringComparer.Ordinal);

    public bool IsEmpty => _errors.Count == 0;

    public void Add(string member, string message)
    {
        if (!_errors.TryGetValue(member, out var messages))
        {
            _errors[member] = messages = [];
        }

        messages.Add(message);
    }

    public IReadOnlyDictionary<string, IReadOnlyList<string>> ToDictionary() =>
        _errors.ToDictionary(
            static entry => entry.Key,
            static entry => (IReadOnlyList<string>)entry.Value,
            StringComparer.Ordinal);
}

/// <summary>
/// The members of one JSON object body, read strictly: strings must be JSON strings, GUIDs
/// 36-character hyphenated strings, and integers JSON numbers without a fraction or exponent.
/// A JSON <c>null</c> is the same as an absent member. Each failure is recorded in
/// <see cref="Errors"/> under its member; unknown members are ignored.
/// </summary>
internal sealed class DeckJsonMembers
{
    private readonly JsonElement _root;

    public DeckJsonMembers(JsonElement root)
    {
        _root = root;
    }

    private DeckJsonMembers()
    {
        Errors.Add(DeckAnswers.BodyMember, DeckFailureText.BodyNotObject);
    }

    public DeckValidationErrors Errors { get; } = new();

    /// <summary>Whether the body was one JSON object; when it was not, every read is absent.</summary>
    public bool IsObject => _root.ValueKind == JsonValueKind.Object;

    public static DeckJsonMembers NotAnObject() => new();

    public string? OptionalString(string member)
    {
        if (!TryGet(member, out var value))
        {
            return null;
        }

        if (TryReadString(value, out var text))
        {
            return text;
        }

        Errors.Add(member, DeckFailureText.Invalid);
        return null;
    }

    /// <summary>
    /// Free text a deck stores, such as a name or notes: an optional string without U+0000,
    /// which PostgreSQL text cannot hold, so it is invalid here like a lone surrogate.
    /// </summary>
    public string? OptionalText(string member)
    {
        var text = OptionalString(member);
        if (text is not null && text.Contains('\0', StringComparison.Ordinal))
        {
            Errors.Add(member, DeckFailureText.Invalid);
            return null;
        }

        return text;
    }

    public string? RequiredString(string member)
    {
        if (!IsPresent(member))
        {
            Errors.Add(member, DeckFailureText.Required);
            return null;
        }

        return OptionalString(member);
    }

    public Guid? OptionalGuid(string member)
    {
        if (!TryGet(member, out var value))
        {
            return null;
        }

        if (TryReadString(value, out var text) && DeckEndpoints.BindIdentifier(text) is { } id)
        {
            return id;
        }

        Errors.Add(member, DeckFailureText.Invalid);
        return null;
    }

    public Guid? RequiredGuid(string member)
    {
        if (!IsPresent(member))
        {
            Errors.Add(member, DeckFailureText.Required);
            return null;
        }

        return OptionalGuid(member);
    }

    /// <summary>
    /// A required JSON integer. A value beyond the 64-bit range is passed on clamped to it, so
    /// the service's own range check answers it with the same message as any other value
    /// out of range.
    /// </summary>
    public long? RequiredInteger(string member)
    {
        if (!TryGet(member, out var value))
        {
            Errors.Add(member, DeckFailureText.Required);
            return null;
        }

        if (value.ValueKind == JsonValueKind.Number)
        {
            if (value.TryGetInt64(out var number))
            {
                return number;
            }

            var raw = value.GetRawText();
            if (raw.AsSpan().IndexOfAny(".eE") < 0 &&
                BigInteger.TryParse(raw, System.Globalization.NumberStyles.AllowLeadingSign, System.Globalization.CultureInfo.InvariantCulture, out var big))
            {
                return big.Sign < 0 ? long.MinValue : long.MaxValue;
            }
        }

        Errors.Add(member, DeckFailureText.Invalid);
        return null;
    }

    /// <summary>The mode token: required, and exactly one of the three tokens.</summary>
    public DeckImportMode? RequiredMode(string member)
    {
        if (TryGet(member, out var value) &&
            TryReadString(value, out var token) &&
            DeckImportModeTokens.TryParse(token, out var mode))
        {
            return mode;
        }

        Errors.Add(member, DeckFailureText.InvalidMode);
        return null;
    }

    private bool IsPresent(string member) => TryGet(member, out _);

    /// <summary>A JSON string's text; a non-string, or a string with an escaped lone surrogate, is not text.</summary>
    private static bool TryReadString(JsonElement value, out string? text)
    {
        text = null;
        if (value.ValueKind != JsonValueKind.String)
        {
            return false;
        }

        try
        {
            text = value.GetString();
            return true;
        }
        catch (InvalidOperationException)
        {
            return false;
        }
    }

    private bool TryGet(string member, out JsonElement value)
    {
        if (IsObject && _root.TryGetProperty(member, out value) && value.ValueKind != JsonValueKind.Null)
        {
            return true;
        }

        value = default;
        return false;
    }
}
