using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace Grimoire.Server.IntegrationTests.Collection.Backup;

/// <summary>
/// One row's expected outcome: its action, the restored copy id the planner resolves (null
/// for a skipped row), issue codes in issue order, and details by code.
/// </summary>
internal sealed record CollectionBackupExpectedRow(
    int Index,
    string Action,
    string? RestoredCopyId,
    IReadOnlyList<string> Issues,
    IReadOnlyDictionary<string, IReadOnlyDictionary<string, string>>? Details);

/// <summary>The seven preview totals a case expects.</summary>
internal sealed record CollectionBackupExpectedTotals(
    int CopiesRead,
    int CopiesToCreate,
    int CopiesToUpdate,
    int CopiesUnchanged,
    int CopiesKeptNewer,
    int CopiesSkipped,
    int CopiesToDelete);

/// <summary>
/// A case's expected outcome. <see cref="FileIssueDetails"/> is the file-level issue's details,
/// null when it has none or there is no file-level issue. <see cref="After"/> and
/// <see cref="OtherOwnerAfter"/> name state files, null when nothing is written or no other
/// owner takes part. <see cref="FreshIds"/> (absent means false) marks an apply that writes
/// some copies under fresh ids, so those copies are compared without their ids.
/// <see cref="BoundAfter"/> is the phone's account binding after the apply (phone only).
/// </summary>
internal sealed record CollectionBackupExpectation(
    bool Complete,
    string? FileIssue,
    IReadOnlyDictionary<string, string>? FileIssueDetails,
    IReadOnlyList<CollectionBackupExpectedRow> Rows,
    CollectionBackupExpectedTotals Totals,
    string? After,
    string? OtherOwnerAfter,
    bool FreshIds = false,
    string? BoundAfter = null);

/// <summary>
/// One case of <c>cases.json</c>. <see cref="File"/> is a fixture path or a
/// <c>{"generate": rule}</c> object; <see cref="Expect"/> is the raw <c>expect</c> member,
/// <c>ios</c> included. <see cref="IosBoundBefore"/> is the phone's account binding before the
/// case (phone only; absent means <c>owner</c>). <see cref="NoAccountIds"/> is the request's
/// <c>noAccountIds</c>, <c>use</c> or <c>new</c> (web only; absent means <c>use</c>).
/// </summary>
internal sealed record CollectionBackupCase(
    string Name,
    string Description,
    IReadOnlyList<string> Platforms,
    string Catalog,
    JsonElement File,
    string Mode,
    string Before,
    string? OtherOwnerBefore,
    JsonElement Expect,
    string? IosBoundBefore = null,
    string? NoAccountIds = null)
{
    /// <summary>The outcome on <paramref name="platform"/>: <c>expect</c>, with <c>expect.ios</c>'s members over it on the phone.</summary>
    public CollectionBackupExpectation ExpectationFor(string platform)
    {
        var expect = JsonNode.Parse(Expect.GetRawText())!.AsObject();
        var ios = expect["ios"]?.AsObject();
        expect.Remove("ios");
        if (platform == CollectionBackupContractFixtures.Ios && ios is not null)
        {
            foreach (var (name, value) in ios)
            {
                expect[name] = value?.DeepClone();
            }
        }

        return expect.Deserialize<CollectionBackupExpectation>(CollectionBackupContractFixtures.JsonOptions)!;
    }

    /// <summary>The file's bytes: the committed fixture, or the generated one.</summary>
    public byte[] FileBytes() => File.ValueKind == JsonValueKind.String
        ? CollectionBackupContractFixtures.Bytes(File.GetString()!)
        : CollectionBackupContractFixtures.Generate(File.GetProperty("generate").GetString()!);
}

/// <summary>A <c>catalog.json</c> print fact.</summary>
internal sealed record CollectionBackupCatalogPrint(
    Guid Id,
    Guid OracleCardId,
    string Name,
    string SetCode,
    string CollectorNumber,
    IReadOnlyList<string> Finishes);

/// <summary>
/// The shared backup format fixtures in <c>src/contracts/collection-backup/v1/</c>, found by
/// walking up from the test assembly as <c>PostgreSqlFixture.FixturePath</c> finds
/// <c>tests/Fixtures</c>. Expected outcomes live in <c>cases.json</c>; this class only loads
/// them and builds the two files too large to commit.
/// </summary>
internal static class CollectionBackupContractFixtures
{
    public const string Web = "web";
    public const string Ios = "ios";
    public const string CasesFile = "cases.json";
    public const string CatalogFile = "catalog.json";
    public const string SchemaFile = "schema.json";
    public const string NoCatalog = "none";
    public const string TooManyCopiesRule = "too-many-copies";
    public const string FileTooLargeRule = "file-too-large";
    public const string MinimalFile = "valid/minimal.grimoirebackup";
    public const string BomThenInvalidUtf8File = "invalid/bom-then-invalid-utf8.grimoirebackup";
    public const string SurrogateMemberNameFile = "invalid/surrogate-member-name.grimoirebackup";
    public const string DuplicateCopyIdTwoPairsFile = "invalid/duplicate-copy-id-two-pairs.grimoirebackup";

    /// <summary>The copies of the <see cref="TooManyCopiesRule"/> file.</summary>
    public const int TooManyCopiesCount = 100_001;

    /// <summary>The length of the <see cref="FileTooLargeRule"/> file.</summary>
    public const int FileTooLargeLength = 67_108_865;

    public static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);

    private static readonly JsonSerializerOptions SnakeCaseOptions = new() { PropertyNamingPolicy = JsonNamingPolicy.SnakeCaseLower };

    private static readonly string[] Folder = ["src", "contracts", "collection-backup", "v1"];

    private static readonly Lazy<string> RootPath = new(FindRoot);

    private static readonly Lazy<JsonElement> CasesDocument = new(() => Json(CasesFile));

    /// <summary>The fixture folder.</summary>
    public static string Root => RootPath.Value;

    /// <summary>The parsed <c>cases.json</c>.</summary>
    public static JsonElement CasesJson => CasesDocument.Value;

    /// <summary>Every case.</summary>
    public static IReadOnlyList<CollectionBackupCase> Cases =>
        [.. CasesJson.GetProperty("cases").EnumerateArray().Select(static item => item.Deserialize<CollectionBackupCase>(JsonOptions)!)];

    /// <summary>The account markers of the cases' <c>owner</c> and <c>otherOwner</c>, from the header's <c>accountMarkers</c>.</summary>
    public static (string Owner, string OtherOwner) AccountMarkers =>
    (
        CasesJson.GetProperty("accountMarkers").GetProperty("owner").GetString()!,
        CasesJson.GetProperty("accountMarkers").GetProperty("otherOwner").GetString()!
    );

    /// <summary>
    /// The <c>account</c> member of a fixture file read as the format reads it (lowercase, a
    /// leading byte order mark ignored), or null when the member is absent or not a string.
    /// </summary>
    public static string? AccountOf(string relative)
    {
        var bytes = Bytes(relative);
        using var document = JsonDocument.Parse(bytes.AsMemory(bytes.AsSpan().StartsWith("\uFEFF"u8) ? 3 : 0));
        return document.RootElement.TryGetProperty("account", out var account) && account.ValueKind == JsonValueKind.String
            ? account.GetString()!.ToLowerInvariant()
            : null;
    }

    /// <summary>The cases <paramref name="platform"/> runs.</summary>
    public static IEnumerable<CollectionBackupCase> CasesFor(string platform) =>
        Cases.Where(item => item.Platforms.Contains(platform));

    /// <summary>The prints of <c>catalog.json</c>.</summary>
    public static IReadOnlyList<CollectionBackupCatalogPrint> CatalogPrints =>
        Json(CatalogFile).GetProperty("prints").Deserialize<List<CollectionBackupCatalogPrint>>(SnakeCaseOptions)!;

    /// <summary>A fixture's absolute path from its path relative to the folder, with <c>/</c> separators.</summary>
    public static string PathOf(string relative) => Path.Combine([Root, .. relative.Split('/')]);

    public static bool Exists(string relative) => System.IO.File.Exists(PathOf(relative));

    public static byte[] Bytes(string relative) => System.IO.File.ReadAllBytes(PathOf(relative));

    /// <summary>A fixture parsed as JSON (a leading byte-order mark is skipped).</summary>
    public static JsonElement Json(string relative)
    {
        using var document = JsonDocument.Parse(Bytes(relative));
        return document.RootElement.Clone();
    }

    /// <summary>
    /// The two files too large to commit: <c>too-many-copies</c>, the minimal file with
    /// 100,001 copies of its copy whose ids are <c>00000000-0000-4000-8000-</c> and the
    /// 12-digit zero-padded index plus one, and <c>file-too-large</c>, the minimal file
    /// followed by spaces to 67,108,865 bytes.
    /// </summary>
    public static byte[] Generate(string rule) => rule switch
    {
        TooManyCopiesRule => TooManyCopies(),
        FileTooLargeRule => FileTooLarge(),
        _ => throw new ArgumentOutOfRangeException(nameof(rule), rule, "Unknown generate rule.")
    };

    private static byte[] TooManyCopies()
    {
        // The minimal file is in the web layout: the header line, one copy line, and "]}".
        var lines = Encoding.UTF8.GetString(Bytes(MinimalFile)).Split('\n');
        var copyLine = lines[1];
        var minimalId = Json(MinimalFile).GetProperty("copies")[0].GetProperty("id").GetString()!;
        var text = new StringBuilder(lines[0]).Append('\n');
        for (var index = 0; index < TooManyCopiesCount; index++)
        {
            if (index > 0)
            {
                text.Append(",\n");
            }

            text.Append(copyLine.Replace(minimalId, $"00000000-0000-4000-8000-{index + 1:D12}", StringComparison.Ordinal));
        }

        return Encoding.UTF8.GetBytes(text.Append("\n]}\n").ToString());
    }

    private static byte[] FileTooLarge()
    {
        var minimal = Bytes(MinimalFile);
        var bytes = new byte[FileTooLargeLength];
        minimal.CopyTo(bytes, 0);
        bytes.AsSpan(minimal.Length).Fill((byte)' ');
        return bytes;
    }

    private static string FindRoot()
    {
        var folder = Path.Combine(Folder);
        for (var directory = new DirectoryInfo(AppContext.BaseDirectory);
             directory is not null;
             directory = directory.Parent)
        {
            var candidate = Path.Combine(directory.FullName, folder);
            if (System.IO.File.Exists(Path.Combine(candidate, CasesFile)))
            {
                return candidate;
            }
        }

        throw new DirectoryNotFoundException($"Could not find {folder} above the test output directory.");
    }
}
