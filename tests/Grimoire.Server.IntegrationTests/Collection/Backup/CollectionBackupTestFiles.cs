using System.Text;
using Grimoire.Server.Features.Collection.Internal.Backup;

namespace Grimoire.Server.IntegrationTests.Collection.Backup;

/// <summary>
/// Small backup files for focused tests, written as raw JSON text so a test can place any
/// escape (an unpaired surrogate, U+0000) exactly where it wants it.
/// </summary>
internal static class CollectionBackupTestFiles
{
    public const string Header =
        """{"format":"grimoire-collection-backup","version":1,"exported_at":"2026-12-01T09:30:00Z","source":"web","copies":[""";

    public const string Timestamp = "2026-06-01T10:00:00Z";

    private static readonly (string Member, string Raw)[] BaseCopy =
    [
        ("id", "\"0c0c0001-0000-4000-8000-000000000001\""),
        ("game", "\"other\""),
        ("name", "\"Test Card\""),
        ("set_code", "null"),
        ("collector_number", "null"),
        ("catalog_print_id", "null"),
        ("finish", "\"nonfoil\""),
        ("condition", "\"near_mint\""),
        ("notes", "null"),
        ("inserted_at", $"\"{Timestamp}\""),
        ("updated_at", $"\"{Timestamp}\"")
    ];

    /// <summary>A JSON string literal of <paramref name="text"/> as written, with no escaping added.</summary>
    public static string Quoted(string text) => $"\"{text}\"";

    /// <summary>An id whose last twelve digits are <paramref name="number"/>.</summary>
    public static string Id(int number) => $"0c0c0001-0000-4000-8000-{number:D12}";

    /// <summary>
    /// A Copy object: the base copy with each override's raw JSON value in its member's place
    /// (a null value removes the member; an unknown member is appended).
    /// </summary>
    public static string Copy(params (string Member, string? Raw)[] overrides)
    {
        var members = BaseCopy.Select(static member => (member.Member, (string?)member.Raw)).ToList();
        foreach (var (member, raw) in overrides)
        {
            var at = members.FindIndex(item => item.Member == member);
            if (at >= 0)
            {
                members[at] = (member, raw);
            }
            else
            {
                members.Add((member, raw));
            }
        }

        return "{" + string.Join(",", members.Where(static item => item.Item2 is not null).Select(static item => $"\"{item.Member}\":{item.Item2}")) + "}";
    }

    /// <summary>A version 1 file holding <paramref name="copies"/> (raw JSON values).</summary>
    public static byte[] File(params string[] copies) =>
        Encoding.UTF8.GetBytes(Header + "\n" + string.Join(",\n", copies) + "\n]}\n");

    /// <summary>
    /// A file whose header carries <c>"account":</c><paramref name="accountRaw"/> (a raw JSON
    /// value) after <c>source</c>, with <paramref name="version"/> and <paramref name="copies"/>.
    /// </summary>
    public static byte[] FileWithAccount(string accountRaw, string version = "1", params string[] copies) =>
        Encoding.UTF8.GetBytes(
            Header.Replace("\"version\":1", $"\"version\":{version}", StringComparison.Ordinal)
                .Replace("\"copies\":[", $"\"account\":{accountRaw},\"copies\":[", StringComparison.Ordinal) +
            "\n" + string.Join(",\n", copies) + "\n]}\n");

    /// <summary>The file read.</summary>
    public static CollectionBackupDocument Read(string text) => CollectionBackupReader.Read(Encoding.UTF8.GetBytes(text));

    /// <summary>The single row of a file holding <paramref name="copy"/>.</summary>
    public static CollectionBackupRow ReadOne(string copy)
    {
        var document = CollectionBackupReader.Read(File(copy));
        Assert.Null(document.FileIssue);
        return Assert.Single(document.Rows);
    }
}
