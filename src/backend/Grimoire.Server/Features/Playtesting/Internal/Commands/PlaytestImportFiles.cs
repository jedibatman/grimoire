namespace Grimoire.Server.Features.Playtesting.Internal.Commands;

/// <summary>
/// The <c>Playtesting</c> options the ingest commands read: the server-local import directory
/// (<c>Playtesting:ImportDirectory</c>, <c>/imports</c> on <c>web</c>). Unset, every
/// <c>--file</c> is refused.
/// </summary>
internal sealed class PlaytestImportOptions
{
    public const string SectionName = "Playtesting";

    /// <summary>The absolute import directory both ingest commands read files from.</summary>
    public string? ImportDirectory { get; set; }
}

/// <summary>Why a server-local import file was refused.</summary>
internal enum PlaytestImportFileRefusal
{
    /// <summary><c>Playtesting:ImportDirectory</c> is unset.</summary>
    NotConfigured,

    /// <summary>The configured import directory is not absolute, does not exist, or is not a directory.</summary>
    DirectoryMissing,

    /// <summary>The name is empty, or rooted without being fully qualified.</summary>
    InvalidName,

    /// <summary>The canonical path, with symbolic links resolved, lies outside the import directory.</summary>
    OutsideDirectory,

    /// <summary>The canonical path is not an existing regular file.</summary>
    NotRegularFile,

    /// <summary>The file is larger than <see cref="PlaytestImportFiles.MaxBytes"/>.</summary>
    TooLarge,

    /// <summary>The confined file could not be opened or read: no permission, or it went away.</summary>
    Unreadable
}

/// <summary>A confined file's bytes, or why it was refused.</summary>
/// <param name="Bytes">The whole file when it was read.</param>
/// <param name="RelativePath">The canonical path relative to the import directory, with <c>/</c> separators.</param>
/// <param name="Refusal">Why the file was refused, when it was.</param>
internal sealed record PlaytestImportFile(byte[]? Bytes, string? RelativePath, PlaytestImportFileRefusal? Refusal)
{
    /// <summary>The message for a refusal; the requested name is never echoed.</summary>
    public string? Message => Refusal switch
    {
        null => null,
        PlaytestImportFileRefusal.NotConfigured => "server-local import files are not enabled",
        PlaytestImportFileRefusal.DirectoryMissing => "the import directory is not available",
        PlaytestImportFileRefusal.InvalidName => "--file must name a file in the import directory",
        PlaytestImportFileRefusal.OutsideDirectory => "--file must be inside the import directory",
        PlaytestImportFileRefusal.TooLarge => "--file is larger than 10 MiB",
        PlaytestImportFileRefusal.Unreadable => "--file could not be read",
        _ => "--file must name a regular file inside the import directory"
    };
}

/// <summary>
/// Reads one server-local file for an ingest command, confined to
/// <c>Playtesting:ImportDirectory</c> by the same rules as the catalog import path
/// confinement. <c>--file</c> names a file relative to the import directory (usually its base
/// name); an absolute path is accepted only when it lies inside the directory. The file's
/// canonical form, with every symbolic link resolved and <c>.</c> and <c>..</c> applied after
/// resolution, must be an existing regular file strictly inside the canonical import
/// directory, so traversal and a link that escapes are refused. A file whose length exceeds
/// <see cref="MaxBytes"/>, the same bound as a rules URL response, is refused before it is
/// opened, and the read stops past that bound too. A file that cannot be opened or read is
/// refused as unreadable, never thrown.
/// </summary>
/// <remarks>
/// A file is "regular" when it exists and is neither a directory nor a link: .NET exposes no
/// portable test for FIFOs or device nodes, so, as for catalog imports, the operator-controlled,
/// read-only import mount is trusted not to hold them, and not to change in the gap of one
/// system call between the check and the open.
/// </remarks>
internal static class PlaytestImportFiles
{
    /// <summary>The largest file or response either ingest command reads: 10 MiB.</summary>
    public const int MaxBytes = 10 * 1024 * 1024;

    private const int MaxLinkHops = 40;

    public static async Task<PlaytestImportFile> ReadAsync(
        string? importDirectory,
        string requestedName,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(requestedName);

        var confined = Confine(importDirectory, requestedName);
        if (confined.Refusal is not null)
        {
            return confined;
        }

        var canonical = confined.RelativePath!;
        var directory = Canonicalize(importDirectory!)!;
        var path = Path.Join(directory, canonical);
        byte[]? bytes;
        try
        {
            await using var stream = new FileStream(
                path,
                new FileStreamOptions { Mode = FileMode.Open, Access = FileAccess.Read, Share = FileShare.Read, Options = FileOptions.Asynchronous });
            bytes = await ReadBoundedAsync(stream, MaxBytes, cancellationToken);
        }
        catch (IOException)
        {
            return Refuse(PlaytestImportFileRefusal.Unreadable);
        }
        catch (UnauthorizedAccessException)
        {
            return Refuse(PlaytestImportFileRefusal.Unreadable);
        }

        return bytes is null
            ? new PlaytestImportFile(null, null, PlaytestImportFileRefusal.TooLarge)
            : new PlaytestImportFile(bytes, canonical.Replace(Path.DirectorySeparatorChar, '/'), null);
    }

    /// <summary>
    /// Confines <paramref name="requestedName"/>; on success the result carries only the
    /// canonical relative path, and no bytes.
    /// </summary>
    public static PlaytestImportFile Confine(string? importDirectory, string requestedName)
    {
        ArgumentNullException.ThrowIfNull(requestedName);

        if (string.IsNullOrWhiteSpace(importDirectory))
        {
            return Refuse(PlaytestImportFileRefusal.NotConfigured);
        }

        if (!Path.IsPathFullyQualified(importDirectory) ||
            Canonicalize(importDirectory) is not { } directory ||
            !Directory.Exists(directory))
        {
            return Refuse(PlaytestImportFileRefusal.DirectoryMissing);
        }

        if (requestedName.Length == 0 || requestedName.Contains('\0', StringComparison.Ordinal))
        {
            return Refuse(PlaytestImportFileRefusal.InvalidName);
        }

        string requested;
        if (Path.IsPathFullyQualified(requestedName))
        {
            requested = requestedName;
        }
        else if (Path.IsPathRooted(requestedName))
        {
            return Refuse(PlaytestImportFileRefusal.InvalidName);
        }
        else
        {
            requested = Path.Join(directory, requestedName);
        }

        if (Canonicalize(requested) is not { } canonical)
        {
            return Refuse(PlaytestImportFileRefusal.NotRegularFile);
        }

        var prefix = Path.EndsInDirectorySeparator(directory) ? directory : directory + Path.DirectorySeparatorChar;
        if (!canonical.StartsWith(prefix, StringComparison.Ordinal) || canonical.Length == prefix.Length)
        {
            return Refuse(PlaytestImportFileRefusal.OutsideDirectory);
        }

        var file = new FileInfo(canonical);
        if (!file.Exists ||
            (file.Attributes & (FileAttributes.Directory | FileAttributes.ReparsePoint | FileAttributes.Device)) != 0)
        {
            return Refuse(PlaytestImportFileRefusal.NotRegularFile);
        }

        if (file.Length > MaxBytes)
        {
            return Refuse(PlaytestImportFileRefusal.TooLarge);
        }

        return new PlaytestImportFile(null, canonical[prefix.Length..], null);
    }

    /// <summary>
    /// Reads <paramref name="stream"/> to its end, or answers <see langword="null"/> as soon as
    /// more than <paramref name="maxBytes"/> bytes arrive, without reading further.
    /// </summary>
    public static async Task<byte[]?> ReadBoundedAsync(Stream stream, int maxBytes, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(stream);

        using var buffer = new MemoryStream();
        var chunk = new byte[81920];
        while (true)
        {
            var read = await stream.ReadAsync(chunk, cancellationToken);
            if (read == 0)
            {
                return buffer.ToArray();
            }

            if (buffer.Length + read > maxBytes)
            {
                return null;
            }

            buffer.Write(chunk, 0, read);
        }
    }

    /// <summary>
    /// <c>realpath</c> without requiring the final components to exist: each existing
    /// component that is a symbolic link is replaced by its target, and <c>..</c> applies
    /// to the resolved parent. <see langword="null"/> when links loop. It mirrors
    /// <c>CatalogImportPathConfinement.Canonicalize</c>, which Playtesting may not reference.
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

    private static PlaytestImportFile Refuse(PlaytestImportFileRefusal refusal) => new(null, null, refusal);
}
