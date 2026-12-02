using System.Text.Json;
using Grimoire.GameRules.Compilation;
using Grimoire.GameRules.Snapshots;

namespace Grimoire.GameRules.Tests.Compilation;

/// <summary>
/// Face reasons on the parsed manifest (report-engine-coverage design Decision 2): each face exposes
/// the reasons its row records, in file order, read only, and a reason that is not well formed makes
/// the manifest malformed.
/// </summary>
public sealed class SupportManifestFaceReasonTests
{
    private const string ReasonsKey = "\"reasons\":[";

    [Fact]
    public void EveryFaceExposesTheReasonsTheCommittedManifestRecords()
    {
        var lines = File.ReadAllLines(SupportManifestBuilder.SeedManifestPath);
        var parse = SupportManifest.Parse(lines);
        Assert.Equal(SupportManifestAvailability.Available, parse.Availability);

        var codes = new HashSet<string>(StringComparer.Ordinal);
        var shapes = new HashSet<(bool Capability, bool Detail, bool Span)>();
        var compared = 0;
        foreach (var line in lines.Skip(1))
        {
            using var document = JsonDocument.Parse(line);
            var root = document.RootElement;
            var face = parse.Manifest.Rows[root.GetProperty("oracleId").GetString()!].Faces[root.GetProperty("face").GetInt32()];
            var expected = root.GetProperty("reasons").EnumerateArray().Select(static reason => new SupportManifestFaceReason
            {
                Code = reason.GetProperty("code").GetString()!,
                Capability = reason.TryGetProperty("capability", out var capability) ? capability.GetString() : null,
                Detail = reason.TryGetProperty("detail", out var detail) ? detail.GetString() : null,
                Start = reason.TryGetProperty("start", out var start) ? start.GetInt32() : null,
                End = reason.TryGetProperty("end", out var end) ? end.GetInt32() : null,
            }).ToList();

            Assert.Equal(expected, face.Reasons);
            foreach (var reason in face.Reasons)
            {
                codes.Add(reason.Code);
                shapes.Add((reason.Capability is not null, reason.Detail is not null, reason.Start is not null));
            }

            compared += expected.Count;
        }

        Assert.Equal(69_329, compared);
        Assert.Subset(CompilationReasons.All.ToHashSet(StringComparer.Ordinal), codes);
        Assert.Contains(CompilationReasons.UnmappedSpan, codes);
        Assert.Contains(CompilationReasons.NotLowerable, codes);
        Assert.Contains(CompilationReasons.CharacteristicNotModeled, codes);
        Assert.Contains((true, false, true), shapes);
        Assert.Contains((false, true, true), shapes);
        Assert.Contains((true, true, false), shapes);
        Assert.Contains((false, false, false), shapes);
    }

    [Fact]
    public void ATwoFacedCardCarriesItsSpanlessReasonOnEachFace()
    {
        var manifest = SupportManifest.Parse(File.ReadLines(SupportManifestBuilder.SeedManifestPath)).Manifest;

        var split = manifest.Rows.Values.First(static row => row.Faces.Length == 2);

        Assert.All(split.Faces, static face => Assert.Equal(
            [new SupportManifestFaceReason { Code = CompilationReasons.UnsupportedLayout }],
            face.Reasons));
    }

    [Theory]
    [InlineData("{\"code\":\"\"}")]
    [InlineData("{\"detail\":\"keyword:devoid\"}")]
    [InlineData("{\"code\":\"unmapped_span\",\"start\":3}")]
    [InlineData("{\"code\":\"unmapped_span\",\"end\":3}")]
    [InlineData("{\"code\":\"unmapped_span\",\"end\":2,\"start\":5}")]
    [InlineData("{\"code\":\"unmapped_span\",\"end\":5,\"start\":-1}")]
    [InlineData("{\"capability\":7,\"code\":\"not_lowerable\"}")]
    [InlineData("{\"code\":\"unmapped_span\",\"end\":3,\"start\":null}")]
    [InlineData("{\"code\":\"unmapped_span\",\"end\":2147483648,\"start\":0}")]
    [InlineData("{\"code\":\"unmapped_span\",\"end\":4,\"start\":\"3\"}")]
    [InlineData("{\"code\":\"characteristic_not_modeled\",\"detail\":true}")]
    [InlineData("\"unmapped_span\"")]
    public void AReasonThatIsNotWellFormedMakesTheManifestMalformed(string reason)
    {
        var lines = File.ReadAllLines(SupportManifestBuilder.BrowserFixtureManifestPath);
        var index = Array.FindIndex(lines, 1, static line => line.Contains(ReasonsKey + "{", StringComparison.Ordinal));
        lines[index] = lines[index].Replace(ReasonsKey, ReasonsKey + reason + ",", StringComparison.Ordinal);

        var parse = SupportManifest.Parse(lines);

        Assert.Equal(SupportManifestAvailability.ManifestMalformed, parse.Availability);
        Assert.Same(SupportManifest.Unavailable, parse.Manifest);
    }

    [Fact]
    public void AWellFormedReasonParsesWithEveryField()
    {
        var lines = File.ReadAllLines(SupportManifestBuilder.BrowserFixtureManifestPath);
        var index = Array.FindIndex(lines, 1, static line => line.Contains(ReasonsKey + "{", StringComparison.Ordinal));
        lines[index] = lines[index].Replace(
            ReasonsKey,
            ReasonsKey + "{\"capability\":\"cap.trample\",\"code\":\"not_lowerable\",\"detail\":null,\"end\":4,\"start\":0},",
            StringComparison.Ordinal);

        var parse = SupportManifest.Parse(lines);

        Assert.Equal(SupportManifestAvailability.Available, parse.Availability);
        using var document = JsonDocument.Parse(lines[index]);
        var face = parse.Manifest.Rows[document.RootElement.GetProperty("oracleId").GetString()!].Faces[document.RootElement.GetProperty("face").GetInt32()];
        Assert.Equal(new SupportManifestFaceReason { Code = "not_lowerable", Capability = "cap.trample", Start = 0, End = 4 }, face.Reasons[0]);
    }

    [Fact]
    public void RowsBuiltForTestsCarryReasonsAttachedWithWith()
    {
        var row = SupportManifestRows.FromCompilation(Bear, SupportTiers.NotSupported);
        Assert.All(row.Faces, static face => Assert.Empty(face.Reasons));

        SupportManifestFaceReason[] reasons =
        [
            new() { Code = CompilationReasons.NotLowerable, Capability = "cap.trample", Start = 0, End = 7 },
            new() { Code = CompilationReasons.UnmappedSpan, Start = 9, End = 12 },
        ];
        var withReasons = row with { Faces = [row.Faces[0] with { Reasons = [.. reasons] }] };
        var manifest = SupportManifest.FromRows([withReasons]);

        Assert.Equal(reasons, manifest.Rows[Bear.OracleCardId].Faces[0].Reasons);
        Assert.Equal(withReasons.Faces[0], row.Faces[0] with { Reasons = [.. reasons] });
        Assert.NotEqual(withReasons.Faces[0], row.Faces[0]);
    }

    [Fact]
    public void FromRowsRejectsAReasonThatIsNotWellFormed()
    {
        var row = SupportManifestRows.FromCompilation(Bear, SupportTiers.NotSupported);
        var spanWithoutEnd = row with { Faces = [row.Faces[0] with { Reasons = [new SupportManifestFaceReason { Code = CompilationReasons.UnmappedSpan, Start = 2 }] }] };
        var defaultReasons = row with { Faces = [row.Faces[0] with { Reasons = default }] };

        Assert.Throws<ArgumentException>(() => SupportManifest.FromRows([spanWithoutEnd]));
        Assert.Throws<ArgumentException>(() => SupportManifest.FromRows([defaultReasons]));
    }

    private static CatalogCardFacts Bear => SupportManifestModelTests.Bear;
}
