using System.Globalization;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace Grimoire.Server.IntegrationTests.Collection.Import;

/// <summary>
/// One case of <c>cases.json</c>. <see cref="File"/> is a fixture path or a
/// <c>{"generate": rule}</c> object; <see cref="Expect"/> is the raw <c>expect</c> member, null
/// until a web run has recorded it.
/// </summary>
internal sealed record ManaBoxCase(
    string Name,
    string Description,
    IReadOnlyList<string> Platforms,
    string Catalog,
    JsonElement File,
    JsonObject? Expect)
{
    /// <summary>The committed fixture path, or null for a generated file.</summary>
    public string? FilePath => File.ValueKind == JsonValueKind.String ? File.GetString() : null;

    /// <summary>The file's bytes: the committed fixture, or the generated one.</summary>
    public byte[] FileBytes() => FilePath is { } path
        ? ManaBoxContractFixtures.Bytes(path)
        : ManaBoxContractFixtures.Generate(File.GetProperty("generate").GetString()!);
}

/// <summary>
/// A <c>catalog.json</c> print fact. The face names are the Oracle card's;
/// <see cref="Synthetic"/> marks a print the seed fixtures invented.
/// </summary>
internal sealed record ManaBoxCatalogPrint(
    Guid Id,
    Guid OracleCardId,
    string Name,
    string OracleName,
    IReadOnlyList<string> FaceNames,
    string SetCode,
    string CollectorNumber,
    IReadOnlyList<string> Finishes,
    bool Synthetic);

/// <summary>A <c>name-keys.json</c> vector: a rule, its input, and the key the web gives.</summary>
internal sealed record ManaBoxKeyVector(string Rule, string Input, string? Key);

/// <summary>
/// The shared ManaBox CSV fixtures in <c>src/contracts/manabox-csv/v1/</c>, found by walking up
/// from the test assembly. Expected outcomes live in <c>cases.json</c> and
/// <c>name-keys.json</c>, recorded from the web's own output: with
/// <c>GRIMOIRE_MANABOX_CONTRACT_WRITE=1</c> the tests that check them first write them back
/// here. Review the diff before committing it.
/// </summary>
internal static class ManaBoxContractFixtures
{
    public const string Web = "web";
    public const string NoCatalog = "none";
    public const string CasesFile = "cases.json";
    public const string CatalogFile = "catalog.json";
    public const string MessagesFile = "messages.json";
    public const string NameKeysFile = "name-keys.json";
    public const string FileTooLargeRule = "file-too-large";
    public const string TooManyRowsRule = "too-many-rows";
    public const string WriteVariable = "GRIMOIRE_MANABOX_CONTRACT_WRITE";

    /// <summary>The length of the <see cref="FileTooLargeRule"/> file.</summary>
    public const int FileTooLargeLength = 2_097_153;

    /// <summary>The data records of the <see cref="TooManyRowsRule"/> file.</summary>
    public const int TooManyRowsCount = 10_001;

    private const string GeneratedHeader = "Name,Set code,Collector number,Foil,Quantity,Scryfall ID\n";
    private const string GeneratedName = "Lightning Bolt";
    private const string GeneratedRest = ",STA,105,normal,1,b14fae63-2e82-49c1-8e62-d84a65f27479\n";

    private static readonly JsonSerializerOptions CamelCaseOptions = new(JsonSerializerDefaults.Web);

    private static readonly JsonSerializerOptions SnakeCaseOptions = new() { PropertyNamingPolicy = JsonNamingPolicy.SnakeCaseLower };

    private static readonly JsonSerializerOptions ScalarOptions = new() { Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping };

    private static readonly string[] Folder = ["src", "contracts", "manabox-csv", "v1"];

    private static readonly Lazy<string> RootPath = new(FindRoot);

    private static readonly Lock WriteGate = new();

    /// <summary>True when this run records outcomes instead of only checking them.</summary>
    public static bool Writing => Environment.GetEnvironmentVariable(WriteVariable) == "1";

    /// <summary>Every case, read afresh so a recording run checks what it wrote.</summary>
    public static IReadOnlyList<ManaBoxCase> Cases =>
        Node(CasesFile)["cases"]!.Deserialize<List<ManaBoxCase>>(CamelCaseOptions)!;

    /// <summary>The prints of <c>catalog.json</c>.</summary>
    public static IReadOnlyList<ManaBoxCatalogPrint> CatalogPrints =>
        Node(CatalogFile)["prints"]!.Deserialize<List<ManaBoxCatalogPrint>>(SnakeCaseOptions)!;

    /// <summary>The messages of <c>messages.json</c> by code.</summary>
    public static IReadOnlyDictionary<string, string> Messages =>
        Node(MessagesFile).Deserialize<Dictionary<string, string>>()!;

    /// <summary>The vectors of <c>name-keys.json</c>.</summary>
    public static IReadOnlyList<ManaBoxKeyVector> KeyVectors =>
        Node(NameKeysFile)["keys"]!.Deserialize<List<ManaBoxKeyVector>>(CamelCaseOptions)!;

    /// <summary>The cases <paramref name="platform"/> runs.</summary>
    public static IEnumerable<ManaBoxCase> CasesFor(string platform) =>
        Cases.Where(item => item.Platforms.Contains(platform));

    /// <summary>A fixture's absolute path from its path relative to the folder, with <c>/</c> separators.</summary>
    public static string PathOf(string relative) => Path.Combine([RootPath.Value, .. relative.Split('/')]);

    public static byte[] Bytes(string relative) => File.ReadAllBytes(PathOf(relative));

    /// <summary>
    /// The two files too large to commit: <c>file-too-large</c>, a header and one valid row
    /// whose name is padded with trailing spaces to 2,097,153 bytes, and <c>too-many-rows</c>,
    /// a header and 10,001 copies of that row unpadded.
    /// </summary>
    public static byte[] Generate(string rule) => rule switch
    {
        FileTooLargeRule => Encoding.UTF8.GetBytes(
            GeneratedHeader
            + GeneratedName.PadRight(FileTooLargeLength - GeneratedHeader.Length - GeneratedRest.Length)
            + GeneratedRest),
        TooManyRowsRule => Encoding.UTF8.GetBytes(
            GeneratedHeader + string.Concat(Enumerable.Repeat(GeneratedName + GeneratedRest, TooManyRowsCount))),
        _ => throw new ArgumentOutOfRangeException(nameof(rule), rule, "Unknown generate rule.")
    };

    /// <summary>Writes a case's <c>expect</c> member, keeping any <c>expect.ios</c> it has.</summary>
    public static void WriteExpect(string caseName, JsonObject expect)
    {
        lock (WriteGate)
        {
            var document = Node(CasesFile);
            var item = document["cases"]!.AsArray().Single(entry => entry!["name"]!.GetValue<string>() == caseName)!.AsObject();
            var recorded = expect.DeepClone().AsObject();
            if (item["expect"]?["ios"] is { } ios)
            {
                recorded["ios"] = ios.DeepClone();
            }

            item["expect"] = recorded;
            Write(CasesFile, document);
        }
    }

    /// <summary>Writes every vector's <c>key</c> member from <paramref name="keyOf"/>.</summary>
    public static void WriteKeys(Func<ManaBoxKeyVector, string> keyOf)
    {
        lock (WriteGate)
        {
            var document = Node(NameKeysFile);
            foreach (var item in document["keys"]!.AsArray())
            {
                item!["key"] = keyOf(item.Deserialize<ManaBoxKeyVector>(CamelCaseOptions)!);
            }

            Write(NameKeysFile, document);
        }
    }

    /// <summary>
    /// The fixtures' JSON text: two-space indentation, an object of plain values (or of flat
    /// objects) and an array of plain values on one line, and every non-ASCII character
    /// escaped, so look-alike letters and whitespace can be told apart in review.
    /// </summary>
    public static string Render(JsonNode? node, int depth = 0)
    {
        var inner = new string(' ', (depth + 1) * 2);
        var outer = new string(' ', depth * 2);
        return node switch
        {
            null => "null",
            JsonArray { Count: 0 } => "[]",
            JsonObject { Count: 0 } => "{}",
            JsonArray array when array.All(IsPlain) => $"[{string.Join(", ", array.Select(static item => Render(item)))}]",
            JsonArray array => $"[\n{string.Join(",\n", array.Select(item => inner + Render(item, depth + 1)))}\n{outer}]",
            JsonObject item when item.All(static member => IsPlain(member.Value) || (member.Value is JsonObject nested && nested.All(static entry => IsPlain(entry.Value)))) =>
                $"{{ {string.Join(", ", item.Select(static member => $"{Scalar(member.Key)}: {Render(member.Value)}"))} }}",
            JsonObject item => $"{{\n{string.Join(",\n", item.Select(member => $"{inner}{Scalar(member.Key)}: {Render(member.Value, depth + 1)}"))}\n{outer}}}",
            _ => Escape(node.ToJsonString(ScalarOptions))
        };
    }

    private static bool IsPlain(JsonNode? node) => node is null or JsonValue;

    private static string Scalar(string value) => Escape(JsonSerializer.Serialize(value, ScalarOptions));

    private static string Escape(string json)
    {
        var text = new StringBuilder(json.Length);
        foreach (var character in json)
        {
            if (character > '~')
            {
                text.Append(CultureInfo.InvariantCulture, $"\\u{(int)character:X4}");
            }
            else
            {
                text.Append(character);
            }
        }

        return text.ToString();
    }

    private static JsonObject Node(string relative) => JsonNode.Parse(Bytes(relative))!.AsObject();

    private static void Write(string relative, JsonObject document) =>
        File.WriteAllText(PathOf(relative), Render(document) + "\n", new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));

    private static string FindRoot()
    {
        var folder = Path.Combine(Folder);
        for (var directory = new DirectoryInfo(AppContext.BaseDirectory);
             directory is not null;
             directory = directory.Parent)
        {
            var candidate = Path.Combine(directory.FullName, folder);
            if (Directory.Exists(candidate))
            {
                return candidate;
            }
        }

        throw new DirectoryNotFoundException($"Could not find {folder} above the test output directory.");
    }
}
