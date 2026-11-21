namespace Grimoire.Server.Features.Catalog.Internal.Ingestion;

/// <summary>Why a server-local import path was refused (design Decision 11).</summary>
internal enum CatalogImportPathRefusal
{
    /// <summary><c>Catalog:ImportDirectory</c> is unset, so every server-local path is refused.</summary>
    NotConfigured,

    /// <summary>The configured import directory does not exist or is not a directory.</summary>
    DirectoryMissing,

    /// <summary>The path is not absolute.</summary>
    NotAbsolute,

    /// <summary>The canonical path, with symbolic links resolved, lies outside the import directory.</summary>
    OutsideDirectory,

    /// <summary>The canonical path is not an existing regular file.</summary>
    NotRegularFile
}

/// <summary>The outcome of confining one server-local path.</summary>
/// <param name="CanonicalPath">The canonical file path when confined.</param>
/// <param name="Refusal">Why the path was refused, when it was.</param>
internal sealed record CatalogImportPathResult(string? CanonicalPath, CatalogImportPathRefusal? Refusal)
{
    public bool IsConfined => CanonicalPath is not null;

    /// <summary>The field message for a refusal; the requested path is never echoed.</summary>
    public string? Message => Refusal switch
    {
        null => null,
        CatalogImportPathRefusal.NotConfigured => "server-local import files are not enabled",
        CatalogImportPathRefusal.DirectoryMissing => "the import directory is not available",
        CatalogImportPathRefusal.NotAbsolute => "must be an absolute path",
        CatalogImportPathRefusal.OutsideDirectory => "must be inside the import directory",
        _ => "must name a regular file inside the import directory"
    };
}

/// <summary>
/// Confines server-local import paths to <c>Catalog:ImportDirectory</c> (design Decisions
/// 10 and 11). A path is accepted only when it is absolute and its canonical form, with
/// every symbolic link resolved and <c>.</c> and <c>..</c> applied after resolution, is
/// an existing regular file strictly inside the canonical import directory. An unset or
/// missing import directory refuses every path.
/// </summary>
/// <remarks>
/// The check runs where the path is accepted, and again immediately before a card file is
/// opened to stream (an import or a pricing refresh); a sets file is read whole right after
/// it is confined. A gap of one system call remains between that last check and the open, so
/// the operator-controlled, read-only import mount is trusted not to change under it. A file
/// is "regular" when it exists and is neither a directory nor a link; .NET exposes no portable
/// test for FIFOs or device nodes, so the same mount is trusted not to hold them.
/// </remarks>
internal static class CatalogImportPathConfinement
{
    private const int MaxLinkHops = 40;

    public static CatalogImportPathResult Confine(string? importDirectory, string requestedPath)
    {
        ArgumentNullException.ThrowIfNull(requestedPath);

        if (string.IsNullOrWhiteSpace(importDirectory))
        {
            return Refuse(CatalogImportPathRefusal.NotConfigured);
        }

        if (!Path.IsPathFullyQualified(importDirectory) ||
            Canonicalize(importDirectory) is not { } directory ||
            !Directory.Exists(directory))
        {
            return Refuse(CatalogImportPathRefusal.DirectoryMissing);
        }

        if (!Path.IsPathFullyQualified(requestedPath))
        {
            return Refuse(CatalogImportPathRefusal.NotAbsolute);
        }

        if (Canonicalize(requestedPath) is not { } canonical)
        {
            return Refuse(CatalogImportPathRefusal.NotRegularFile);
        }

        var prefix = Path.EndsInDirectorySeparator(directory) ? directory : directory + Path.DirectorySeparatorChar;
        if (!canonical.StartsWith(prefix, StringComparison.Ordinal) || canonical.Length == prefix.Length)
        {
            return Refuse(CatalogImportPathRefusal.OutsideDirectory);
        }

        var file = new FileInfo(canonical);
        if (!file.Exists ||
            (file.Attributes & (FileAttributes.Directory | FileAttributes.ReparsePoint | FileAttributes.Device)) != 0)
        {
            return Refuse(CatalogImportPathRefusal.NotRegularFile);
        }

        return new CatalogImportPathResult(canonical, null);
    }

    /// <summary>
    /// <c>realpath</c> without requiring the final components to exist: each existing
    /// component that is a symbolic link is replaced by its target, and <c>..</c> applies
    /// to the resolved parent. <see langword="null"/> when links loop.
    /// </summary>
    public static string? Canonicalize(string absolutePath)
    {
        ArgumentException.ThrowIfNullOrEmpty(absolutePath);

        var root = Path.GetPathRoot(absolutePath);
        if (string.IsNullOrEmpty(root))
        {
            return null;
        }

        var pending = new Stack<string>(Segments(absolutePath[root.Length..]).Reverse());
        var resolved = new List<string>();
        var hops = 0;
        while (pending.Count > 0)
        {
            var segment = pending.Pop();
            if (segment is "" or ".")
            {
                continue;
            }

            if (segment == "..")
            {
                if (resolved.Count > 0)
                {
                    resolved.RemoveAt(resolved.Count - 1);
                }

                continue;
            }

            var candidate = Join(root, [.. resolved, segment]);
            string? target;
            try
            {
                target = new FileInfo(candidate).LinkTarget;
            }
            catch (IOException)
            {
                target = null;
            }
            catch (UnauthorizedAccessException)
            {
                target = null;
            }

            if (target is null)
            {
                resolved.Add(segment);
                continue;
            }

            if (++hops > MaxLinkHops)
            {
                return null;
            }

            if (Path.IsPathRooted(target))
            {
                root = Path.GetPathRoot(target) ?? root;
                resolved.Clear();
                target = target[root.Length..];
            }

            foreach (var part in Segments(target).Reverse())
            {
                pending.Push(part);
            }
        }

        return Join(root, resolved);
    }

    private static string[] Segments(string path)
    {
        return path.Split([Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar], StringSplitOptions.None);
    }

    private static string Join(string root, List<string> segments)
    {
        return segments.Count == 0 ? root : root + string.Join(Path.DirectorySeparatorChar, segments);
    }

    private static CatalogImportPathResult Refuse(CatalogImportPathRefusal refusal) => new(null, refusal);
}
