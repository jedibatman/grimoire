namespace Grimoire.GameRules.Compilation;

/// <summary>
/// One reason a manifest face row records, as the committed manifest writes it: a compilation reason
/// code (normally one of <see cref="CompilationReasons"/>; the parser does not check membership), the
/// capability it names or null, its detail or null, and its UTF-16 span in the face's stored Oracle
/// text, both ends or neither. Callers read it; the library never compares, digests, or decides
/// support from it.
/// </summary>
public sealed record SupportManifestFaceReason
{
    public required string Code { get; init; }

    /// <summary>The capability the reason names, such as <c>cap.trample</c>, or null.</summary>
    public string? Capability { get; init; }

    /// <summary>The reason's detail, such as <c>keyword:devoid</c> or <c>subtype:Vehicle</c>, or null.</summary>
    public string? Detail { get; init; }

    /// <summary>The span's start in the face's stored Oracle text, or null without a span.</summary>
    public int? Start { get; init; }

    /// <summary>The span's end, exclusive, or null without a span.</summary>
    public int? End { get; init; }
}
