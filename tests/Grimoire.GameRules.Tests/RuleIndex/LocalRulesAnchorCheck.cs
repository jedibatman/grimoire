using System.Collections.Immutable;
using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using Grimoire.GameRules.Provenance;

namespace Grimoire.GameRules.Tests.RuleIndex;

/// <summary>A parsed local rules edition: its file digest, the owner-given date, and its entries.</summary>
internal sealed record LocalRulesEdition(string Sha256, string EditionDate, ImmutableArray<RulesetRuleEntry> Entries)
{
    public IReadOnlySet<string> Numbers { get; } = Entries.Select(static entry => entry.Number).ToHashSet(StringComparer.Ordinal);
}

/// <summary>An edition, or the fixed message saying why none was read.</summary>
internal sealed record LocalRulesEditionResult(LocalRulesEdition? Edition, string? Failure);

/// <summary>
/// The logic of the explicit local rules anchor check: the path rule, the edition read, the
/// existence check, and the edition diff. Every message is built from rule numbers, statuses,
/// counts, digests, dates, the parser version, capability ids, test names, and environment
/// variable names; no text from a rules file and no given path is ever echoed.
/// </summary>
internal static class LocalRulesAnchorCheck
{
    public const string FileVariable = "GRIMOIRE_RULES_FILE";
    public const string EditionVariable = "GRIMOIRE_RULES_EDITION";
    public const string PreviousFileVariable = "GRIMOIRE_RULES_PREVIOUS_FILE";
    public const string PreviousEditionVariable = "GRIMOIRE_RULES_PREVIOUS_EDITION";

    /// <summary>The largest rules file read, the same bound as <c>rules-ingest</c>: 10 MiB.</summary>
    public const long MaxBytes = 10 * 1024 * 1024;

    /// <summary>The refusal for a file or directory that cannot be read; the system message would echo the path.</summary>
    private const string Unreadable = "the rules file could not be read";

    /// <summary>The ignored import directory, relative to the repository root.</summary>
    public static string ImportDirectory(string root) =>
        Path.Join(Path.GetFullPath(root), ".tmp", "catalog-imports");

    /// <summary>
    /// The full path of <paramref name="path"/>, resolved against <paramref name="root"/>, when it
    /// names an existing regular file of at most <see cref="MaxBytes"/> strictly inside the import
    /// directory with no link from the import directory down; otherwise a fixed refusal.
    /// </summary>
    public static (string? Path, string? Refusal) Confine(string root, string path)
    {
        try
        {
            return ConfineUnchecked(root, path);
        }
        catch (ArgumentException)
        {
            return (null, "the rules file path is malformed");
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            return (null, Unreadable);
        }
    }

    private static (string? Path, string? Refusal) ConfineUnchecked(string root, string path)
    {
        var directory = ImportDirectory(root);
        var full = Path.GetFullPath(path, Path.GetFullPath(root));
        if (!full.StartsWith(directory + Path.DirectorySeparatorChar, StringComparison.Ordinal))
        {
            return (null, "the rules file must be inside .tmp/catalog-imports/");
        }

        var components = new List<string> { directory };
        foreach (var segment in Path.GetRelativePath(directory, full).Split(Path.DirectorySeparatorChar))
        {
            components.Add(Path.Join(components[^1], segment));
        }

        for (var index = 0; index < components.Count; index++)
        {
            FileSystemInfo info = index == components.Count - 1 ? new FileInfo(components[index]) : new DirectoryInfo(components[index]);
            if (info.LinkTarget is not null)
            {
                return (null, "the rules file and the directories above it up to .tmp/catalog-imports/ must not be links");
            }
        }

        var file = new FileInfo(full);
        if (!file.Exists)
        {
            return (null, Directory.Exists(full) ? "the rules file must be a regular file" : "the rules file does not exist");
        }

        // On Unix a named pipe or socket also "exists" as a file, with length 0; reading it could block.
        if (file.Length == 0)
        {
            return (null, "the rules file must be a non-empty regular file");
        }

        return file.Length > MaxBytes ? (null, "the rules file is larger than 10 MiB") : (full, null);
    }

    /// <summary>Reads and parses one edition from a path and an owner-given <c>yyyy-MM-dd</c> date.</summary>
    public static LocalRulesEditionResult Read(string root, string path, string? editionDate, string dateVariable)
    {
        if (!DateOnly.TryParseExact(editionDate, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out _))
        {
            return new(null, $"{dateVariable} must be the edition date as yyyy-MM-dd");
        }

        var (full, refusal) = Confine(root, path);
        if (refusal is not null)
        {
            return new(null, refusal);
        }

        byte[] bytes;
        try
        {
            bytes = File.ReadAllBytes(full!);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            return new(null, Unreadable);
        }

        if (bytes.LongLength > MaxBytes)
        {
            return new(null, "the rules file is larger than 10 MiB");
        }

        using var reader = new StreamReader(new MemoryStream(bytes), Encoding.UTF8, detectEncodingFromByteOrderMarks: true);
        if (!RulesetStructureParser.TryParse(reader.ReadToEnd(), out var entries))
        {
            return new(null, "the rules file holds no numbered rule entries");
        }

        return new(new LocalRulesEdition(Convert.ToHexStringLower(SHA256.HashData(bytes)), editionDate!, entries), null);
    }

    /// <summary>The summary lines of one edition.</summary>
    public static IReadOnlyList<string> Summary(string label, LocalRulesEdition edition) =>
    [
        $"{label} sha256 {edition.Sha256}",
        $"{label} edition {edition.EditionDate}",
        $"{label} parser {RulesetStructureParser.Version}",
        $"{label} entries {edition.Entries.Length}",
        $"{label} distinct numbers {edition.Numbers.Count}",
    ];

    /// <summary>
    /// Each wanted number the edition lacks, as <c>missing number source</c>, ordinal by number then
    /// source. A source is <c>taxonomy capability-id</c> or <c>test method-full-name</c>.
    /// </summary>
    public static IReadOnlyList<string> Missing(LocalRulesEdition edition, IEnumerable<(string Number, string Source)> wanted) =>
        [.. wanted.Where(pair => !edition.Numbers.Contains(pair.Number))
            .Distinct()
            .OrderBy(static pair => pair.Number, StringComparer.Ordinal)
            .ThenBy(static pair => pair.Source, StringComparer.Ordinal)
            .Select(static pair => $"missing {pair.Number} {pair.Source}")];

    /// <summary>
    /// The status of each wanted number between two editions, ordinal by number: <c>same</c>,
    /// <c>line-changed</c>, <c>subtree-changed n</c>, <c>line-and-subtree-changed n</c>,
    /// <c>added</c>, or <c>removed</c>. A number in neither edition gets no status. <c>n</c> counts
    /// the distinct numbers beneath it whose line was added, removed, or changed; only top-level
    /// numbers repeat in an edition, and they are never beneath another number.
    /// </summary>
    public static IReadOnlyList<(string Number, string Status)> Diff(
        LocalRulesEdition previous,
        LocalRulesEdition current,
        IEnumerable<string> wanted)
    {
        var (previousLines, previousSubtrees) = Index(previous.Entries);
        var (currentLines, currentSubtrees) = Index(current.Entries);
        var statuses = new List<(string, string)>();
        foreach (var number in wanted.Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal))
        {
            var before = previousLines.TryGetValue(number, out var previousLine);
            var after = currentLines.TryGetValue(number, out var currentLine);
            if (!before && !after)
            {
                continue;
            }

            if (!before || !after)
            {
                statuses.Add((number, after ? "added" : "removed"));
                continue;
            }

            var lineChanged = !string.Equals(previousLine, currentLine, StringComparison.Ordinal);
            var subtreeChanged = ChangedCount(previousSubtrees.GetValueOrDefault(number), currentSubtrees.GetValueOrDefault(number), previousLines, currentLines);
            statuses.Add((number, (lineChanged, subtreeChanged) switch
            {
                (false, 0) => "same",
                (true, 0) => "line-changed",
                (false, var count) => $"subtree-changed {count}",
                (true, var count) => $"line-and-subtree-changed {count}",
            }));
        }

        return statuses;
    }

    /// <summary>
    /// Per number, its line digest (its entries' digests in order index order, joined), and the
    /// numbers whose parent chain reaches it. The chain starts at each entry's own
    /// <see cref="RulesetRuleEntry.ParentNumber"/> and continues by the parser's parent rule.
    /// </summary>
    private static (Dictionary<string, string> Lines, Dictionary<string, HashSet<string>> Subtrees) Index(ImmutableArray<RulesetRuleEntry> entries)
    {
        var lines = entries.GroupBy(static entry => entry.Number, StringComparer.Ordinal)
            .ToDictionary(
                static group => group.Key,
                static group => string.Join(',', group.OrderBy(static entry => entry.OrderIndex).Select(static entry => entry.EntryDigest)),
                StringComparer.Ordinal);
        var subtrees = new Dictionary<string, HashSet<string>>(StringComparer.Ordinal);
        foreach (var entry in entries)
        {
            for (var ancestor = entry.ParentNumber; ancestor is not null; ancestor = ParserParent(ancestor))
            {
                if (!subtrees.TryGetValue(ancestor, out var members))
                {
                    subtrees[ancestor] = members = new HashSet<string>(StringComparer.Ordinal);
                }

                members.Add(entry.Number);
            }
        }

        return (lines, subtrees);
    }

    private static int ChangedCount(
        HashSet<string>? previous,
        HashSet<string>? current,
        Dictionary<string, string> previousLines,
        Dictionary<string, string> currentLines) =>
        (previous ?? []).Union(current ?? [], StringComparer.Ordinal).Count(number =>
            !(previous?.Contains(number) ?? false) ||
            !(current?.Contains(number) ?? false) ||
            !string.Equals(previousLines[number], currentLines[number], StringComparison.Ordinal));

    /// <summary>
    /// <c>RulesetStructureParser</c>'s parent rule, which accepts any parsed number: a top-level
    /// number has none, a lettered one drops its letter, and any other drops its last segment.
    /// </summary>
    internal static string? ParserParent(string number)
    {
        if (number.All(char.IsAsciiDigit))
        {
            return null;
        }

        if (char.IsAsciiLetterLower(number[^1]))
        {
            return number[..^1];
        }

        var dot = number.LastIndexOf('.');
        return dot <= 0 ? null : number[..dot];
    }
}
