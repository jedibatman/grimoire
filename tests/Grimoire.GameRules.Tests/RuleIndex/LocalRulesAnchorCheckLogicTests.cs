using System.Security.Cryptography;
using System.Text;
using static Grimoire.GameRules.Tests.RuleIndex.LocalRulesAnchorCheck;

namespace Grimoire.GameRules.Tests.RuleIndex;

/// <summary>
/// The local anchor check's logic on synthetic rules text under a temporary root, so no real rules
/// text is read and the real <c>.tmp/catalog-imports/</c> is never written.
/// </summary>
public sealed class LocalRulesAnchorCheckLogicTests : IDisposable
{
    /// <summary>
    /// A contents list repeats the top-level numbers, as a real edition's does, and the parser
    /// skips it. The edition ends on a subrule, so the cut after the last subrule keeps 706.
    /// </summary>
    private const string Previous =
        "100. Zyzzyva Contents\n" +
        "704. Quokka Contents\n" +
        "100. Zyzzyva Heading\n" +
        "100.1. Zyzzyva body one.\n" +
        "100.1a Zyzzyva body one a.\n" +
        "100.2. Zyzzyva body two.\n" +
        "704. Quokka Heading\n" +
        "704.5. Quokka body five.\n" +
        "704.5a Quokka body five a.\n" +
        "704.5b Quokka body five b.\n" +
        "704.6. Quokka body six.\n" +
        "705. Axolotl Heading\n" +
        "705.1. Axolotl body one.\n" +
        "706. Okapi Heading\n" +
        "707.1. Wombat body one.\n";

    private const string Current =
        "100. Zyzzyva Contents\n" +
        "704. Quokka Contents\n" +
        "100. Zyzzyva Heading\n" +
        "100.1. Zyzzyva body one.\n" +
        "100.1a Zyzzyva body one a, revised.\n" +
        "100.2. Zyzzyva body two, revised.\n" +
        "704. Quokka Heading\n" +
        "704.5. Quokka body five, revised.\n" +
        "704.5a Quokka body five a, revised.\n" +
        "704.6. Quokka body six.\n" +
        "704.7. Quokka body seven.\n" +
        "705. Axolotl Heading\n" +
        "705.1. Axolotl body one.\n" +
        "706. Okapi Heading\n" +
        "706.1. Okapi body one.\n";

    private static readonly string[] BodyWords = ["Zyzzyva", "Quokka", "Axolotl", "Okapi", "Wombat", "Contents", "Heading", "body", "revised"];

    private readonly DirectoryInfo root = Directory.CreateTempSubdirectory("grimoire-rule-index-");

    public void Dispose() => root.Delete(recursive: true);

    [Fact]
    public void ReadsAnEditionWithItsDigestDateAndOneEntryPerNumber()
    {
        var path = Write("current.txt", Current);

        var result = Read(root.FullName, path, "2026-11-14", EditionVariable);

        Assert.Null(result.Failure);
        var edition = result.Edition!;
        Assert.Equal(Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(Current))), edition.Sha256);
        Assert.Equal("2026-11-14", edition.EditionDate);
        Assert.Equal(13, edition.Entries.Length);
        Assert.Equal(13, edition.Numbers.Count);
        Assert.Equal(
            [
                "current sha256 " + edition.Sha256,
                "current edition 2026-11-14",
                "current parser structural-v2",
                "current entries 13",
                "current distinct numbers 13",
            ],
            Summary("current", edition));
    }

    [Fact]
    public void AByteOrderMarkIsHonoredAndDigestedWithTheFile()
    {
        var bytes = Encoding.UTF8.GetPreamble().Concat(Encoding.UTF8.GetBytes(Current)).ToArray();
        var path = Path.Join(ImportDirectory(root.FullName), "bom.txt");
        Directory.CreateDirectory(ImportDirectory(root.FullName));
        File.WriteAllBytes(path, bytes);

        var edition = Read(root.FullName, path, "2026-11-14", EditionVariable).Edition!;

        Assert.Equal(Convert.ToHexStringLower(SHA256.HashData(bytes)), edition.Sha256);
        Assert.Contains("100", edition.Numbers);
    }

    [Fact]
    public void NamesEachMissingNumberWithItsSourceInOrdinalOrder()
    {
        var edition = Read(root.FullName, Write("current.txt", Current), "2026-11-14", EditionVariable).Edition!;

        var missing = Missing(edition,
        [
            ("704.5b", "test Probe.B"),
            ("100.1a", "taxonomy cap.present"),
            ("704.5b", "taxonomy cap.absent"),
            ("903.9a", "taxonomy cap.commander"),
            ("704.5b", "test Probe.B"),
        ]);

        Assert.Equal(
            [
                "missing 704.5b taxonomy cap.absent",
                "missing 704.5b test Probe.B",
                "missing 903.9a taxonomy cap.commander",
            ],
            missing);
    }

    [Fact]
    public void DiffGivesEveryStatus()
    {
        var previous = Read(root.FullName, Write("previous.txt", Previous), "2026-08-01", PreviousEditionVariable).Edition!;
        var current = Read(root.FullName, Write("current.txt", Current), "2026-11-14", EditionVariable).Edition!;

        var statuses = Diff(previous, current, ["705", "100", "100.1", "100.2", "704.5", "704", "704.5b", "704.7", "705.1", "706", "999", "100"]);

        Assert.Equal(
            [
                ("100", "subtree-changed 2"),
                ("100.1", "subtree-changed 1"),
                ("100.2", "line-changed"),
                ("704", "subtree-changed 4"),
                ("704.5", "line-and-subtree-changed 2"),
                ("704.5b", "removed"),
                ("704.7", "added"),
                ("705", "same"),
                ("705.1", "same"),
                ("706", "subtree-changed 1"),
            ],
            statuses);
    }

    /// <summary>The parser skips the contents list, so a changed contents line changes no status.</summary>
    [Fact]
    public void AChangedContentsListLineChangesNothing()
    {
        var previous = Read(root.FullName, Write("previous.txt", Previous), "2026-08-01", PreviousEditionVariable).Edition!;
        var current = Read(root.FullName, Write("current.txt", Previous.Replace("704. Quokka Contents", "704. Quokka Index", StringComparison.Ordinal)), "2026-11-14", EditionVariable).Edition!;

        Assert.Equal([("704", "same")], Diff(previous, current, ["704"]));
    }

    /// <summary>
    /// A changed heading line in the rules body changes the top-level line, which the edition now
    /// stores from the body rather than from the contents list.
    /// </summary>
    [Fact]
    public void AChangedHeadingLineChangesTheTopLevelLine()
    {
        var previous = Read(root.FullName, Write("previous.txt", Previous), "2026-08-01", PreviousEditionVariable).Edition!;
        var current = Read(root.FullName, Write("current.txt", Previous.Replace("704. Quokka Heading", "704. Quokka Title", StringComparison.Ordinal)), "2026-11-14", EditionVariable).Edition!;

        Assert.Equal([("704", "line-changed")], Diff(previous, current, ["704"]));
    }

    [Fact]
    public void NoOutputHoldsTextFromTheRulesFile()
    {
        var previous = Read(root.FullName, Write("previous.txt", Previous), "2026-08-01", PreviousEditionVariable).Edition!;
        var current = Read(root.FullName, Write("current.txt", Current), "2026-11-14", EditionVariable).Edition!;
        var wanted = new[] { "100", "100.1", "100.2", "704", "704.5", "704.5b", "704.7", "705", "706", "903.9a" };

        var lines = Summary("previous", previous)
            .Concat(Summary("current", current))
            .Concat(Missing(current, wanted.Select(static number => (number, "taxonomy cap.x"))))
            .Concat(Diff(previous, current, wanted).Select(static pair => $"{pair.Number} {pair.Status}"))
            .ToList();

        Assert.NotEmpty(lines);
        Assert.All(lines, static line => Assert.DoesNotContain(BodyWords, word => line.Contains(word, StringComparison.OrdinalIgnoreCase)));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("2026-11")]
    [InlineData("14/11/2026")]
    [InlineData("2026-13-01")]
    [InlineData("2026-11-14T00:00")]
    public void AMissingOrMalformedEditionDateFails(string? date)
    {
        var result = Read(root.FullName, Write("current.txt", Current), date, EditionVariable);

        Assert.Null(result.Edition);
        Assert.Equal("GRIMOIRE_RULES_EDITION must be the edition date as yyyy-MM-dd", result.Failure);
    }

    [Fact]
    public void TextWithNoRuleEntriesFails() =>
        Assert.Equal("the rules file holds no numbered rule entries", Read(root.FullName, Write("empty.txt", "no numbered lines here\n"), "2026-11-14", EditionVariable).Failure);

    [Fact]
    public void APathOutsideTheImportDirectoryIsRefusedWithoutEchoingIt()
    {
        var outside = Path.Join(root.FullName, "outside.txt");
        File.WriteAllText(outside, Current);
        Write("inside.txt", Current);

        foreach (var path in new[] { outside, "outside.txt", ".tmp/catalog-imports/../../outside.txt", ".tmp/catalog-imports", ".tmp/catalog-imports-other/x.txt", Path.Join(Path.GetTempPath(), "x.txt") })
        {
            var (full, refusal) = Confine(root.FullName, path);
            Assert.Null(full);
            Assert.Equal("the rules file must be inside .tmp/catalog-imports/", refusal);
        }

        Assert.Equal("the rules file path is malformed", Confine(root.FullName, ".tmp/catalog-imports/in\0side.txt").Refusal);
        Assert.NotNull(Confine(root.FullName, ".tmp/catalog-imports/inside.txt").Path);
        Assert.NotNull(Confine(root.FullName, Path.Join(ImportDirectory(root.FullName), "inside.txt")).Path);
    }

    [Fact]
    public void ALinkedFileIsRefused()
    {
        var target = Write("target.txt", Current);
        File.CreateSymbolicLink(Path.Join(ImportDirectory(root.FullName), "linked.txt"), target);

        Assert.Equal(
            "the rules file and the directories above it up to .tmp/catalog-imports/ must not be links",
            Confine(root.FullName, ".tmp/catalog-imports/linked.txt").Refusal);
    }

    [Fact]
    public void ALinkedDirectoryBetweenTheImportDirectoryAndTheFileIsRefused()
    {
        var real = Directory.CreateDirectory(Path.Join(ImportDirectory(root.FullName), "real"));
        File.WriteAllText(Path.Join(real.FullName, "rules.txt"), Current);
        Directory.CreateSymbolicLink(Path.Join(ImportDirectory(root.FullName), "linked"), real.FullName);

        Assert.NotNull(Confine(root.FullName, ".tmp/catalog-imports/real/rules.txt").Path);
        Assert.Equal(
            "the rules file and the directories above it up to .tmp/catalog-imports/ must not be links",
            Confine(root.FullName, ".tmp/catalog-imports/linked/rules.txt").Refusal);
    }

    [Fact]
    public void ALinkedImportDirectoryIsRefused()
    {
        var elsewhere = Directory.CreateDirectory(Path.Join(root.FullName, "elsewhere"));
        File.WriteAllText(Path.Join(elsewhere.FullName, "rules.txt"), Current);
        Directory.CreateDirectory(Path.Join(root.FullName, ".tmp"));
        Directory.CreateSymbolicLink(ImportDirectory(root.FullName), elsewhere.FullName);

        Assert.Equal(
            "the rules file and the directories above it up to .tmp/catalog-imports/ must not be links",
            Confine(root.FullName, ".tmp/catalog-imports/rules.txt").Refusal);
    }

    [Fact]
    public void ADirectoryAMissingFileAndAnOversizeFileAreRefused()
    {
        Directory.CreateDirectory(Path.Join(ImportDirectory(root.FullName), "folder"));
        using (var stream = File.Create(Path.Join(ImportDirectory(root.FullName), "huge.txt")))
        {
            stream.SetLength(MaxBytes + 1);
        }

        using (var stream = File.Create(Path.Join(ImportDirectory(root.FullName), "limit.txt")))
        {
            stream.SetLength(MaxBytes);
        }

        Assert.Equal("the rules file must be a regular file", Confine(root.FullName, ".tmp/catalog-imports/folder").Refusal);
        Assert.Equal("the rules file does not exist", Confine(root.FullName, ".tmp/catalog-imports/absent.txt").Refusal);
        Assert.Equal("the rules file is larger than 10 MiB", Confine(root.FullName, ".tmp/catalog-imports/huge.txt").Refusal);
        Assert.Null(Confine(root.FullName, ".tmp/catalog-imports/limit.txt").Refusal);
        Assert.Equal("the rules file is larger than 10 MiB", Read(root.FullName, ".tmp/catalog-imports/huge.txt", "2026-11-14", EditionVariable).Failure);
    }

    [Fact]
    public void TheParentRuleMatchesTheParsersParentNumbers()
    {
        var edition = Read(root.FullName, Write("current.txt", Current + "100.10. Zyzzyva body ten.\n100.10b Zyzzyva body ten b.\n"), "2026-11-14", EditionVariable).Edition!;

        Assert.All(edition.Entries, static entry => Assert.Equal(entry.ParentNumber, ParserParent(entry.Number)));
    }

    [Fact]
    public void ANamedPipeIsRefusedWithoutBeingRead()
    {
        if (OperatingSystem.IsWindows())
        {
            Assert.Skip("named pipes in the file system are Unix only");
        }

        var pipe = Path.Join(Directory.CreateDirectory(ImportDirectory(root.FullName)).FullName, "pipe.txt");
        using (var mkfifo = System.Diagnostics.Process.Start("mkfifo", [pipe]))
        {
            mkfifo.WaitForExit();
            Assert.Equal(0, mkfifo.ExitCode);
        }

        Assert.Equal("the rules file must be a non-empty regular file", Confine(root.FullName, ".tmp/catalog-imports/pipe.txt").Refusal);
        Assert.Equal("the rules file must be a non-empty regular file", Confine(root.FullName, Write("empty.txt", string.Empty)).Refusal);
    }

    [Fact]
    public void AnUnreadableFileIsRefusedWithoutEchoingItsPath()
    {
        if (!(OperatingSystem.IsLinux() || OperatingSystem.IsMacOS()) || Environment.UserName == "root")
        {
            Assert.Skip("file modes bind only on Unix and not for root");
            return;
        }

        var path = Write("locked.txt", Current);
        File.SetUnixFileMode(path, UnixFileMode.None);

        try
        {
            Assert.Equal("the rules file could not be read", Read(root.FullName, path, "2026-11-14", EditionVariable).Failure);
        }
        finally
        {
            File.SetUnixFileMode(path, UnixFileMode.UserRead | UnixFileMode.UserWrite);
        }
    }

    private string Write(string name, string text)
    {
        var directory = Directory.CreateDirectory(ImportDirectory(root.FullName));
        var path = Path.Join(directory.FullName, name);
        File.WriteAllText(path, text, new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
        return path;
    }
}
