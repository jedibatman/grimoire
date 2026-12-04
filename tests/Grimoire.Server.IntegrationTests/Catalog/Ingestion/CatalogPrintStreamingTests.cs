using System.Text;
using System.Text.Json.Nodes;
using Grimoire.Server.Features.Catalog.Internal.Ingestion;
using static Grimoire.Server.IntegrationTests.Catalog.Ingestion.IngestionTestSupport;

namespace Grimoire.Server.IntegrationTests.Catalog.Ingestion;

/// <summary>
/// The single streaming pass: the validity rule and skip summary, print normalization,
/// last-occurrence deduplication, and decode failures. The edge-fixture comparison in
/// <see cref="CatalogSeedImportTests"/> covers the same rules over whole files.
/// </summary>
public sealed class CatalogPrintStreamingTests
{
    private const string PrintA = "00000000-0000-4000-8000-00000000000a";
    private const string PrintB = "00000000-0000-4000-8000-00000000000b";
    private const string PrintC = "00000000-0000-4000-8000-00000000000c";
    private const string OracleX = "10000000-0000-4000-8000-000000000001";
    private const string OracleY = "10000000-0000-4000-8000-000000000002";

    [Fact]
    public async Task InvalidRowsAreCountedIntoTheSkipSummaryInCountThenReasonOrder()
    {
        var cards = JsonArray(
        [
            Card(PrintA, OracleX),
            Card(PrintB, OracleX, extra: new Dictionary<string, JsonNode?> { ["oracle_id"] = null }),
            Card(PrintC, OracleX, extra: new Dictionary<string, JsonNode?> { ["oracle_id"] = "" }),
            Card("", OracleX, extra: new Dictionary<string, JsonNode?> { ["set"] = 7 }),
            Card("", OracleX, extra: new Dictionary<string, JsonNode?> { ["set"] = 7 }),
            Card(PrintA, OracleX, extra: new Dictionary<string, JsonNode?> { ["name"] = null, ["collector_number"] = null })
        ]);

        var (result, rows) = await StreamAsync(cards, Sets());

        Assert.Single(rows);
        Assert.Equal(6, result.ElementCount);
        Assert.Equal(5, result.SkippedCount);
        // Descending count, then reason in binary order; fields in the required-field order.
        Assert.Equal(
            "2 missing id, set; 2 missing oracle_id; 1 missing name, collector_number",
            result.WarningSummary);
    }

    [Fact]
    public async Task AReversiblePrintTakesItsOracleIdFromItsFaces()
    {
        var (result, rows) = await StreamAsync(JsonArray(ReversibleCards()), Sets(Set("ecl"), Set("sld", "box"), Set("c18", "commander")));

        Assert.Equal((3, 0), (result.ValidCount, result.SkippedCount));
        var tomb = Assert.Single(rows, static row => row.Id == Guid.Parse(ReversibleIds.OvergrownTombEcl350));
        Assert.Equal(Guid.Parse(ReversibleIds.OvergrownTombOracle), tomb.OracleCardId);
        // Stored as Scryfall gives it: the provider's name, face names without repeats, the
        // front face's image.
        Assert.Equal("Overgrown Tomb // Overgrown Tomb", tomb.Name);
        Assert.Equal(["Overgrown Tomb"], tomb.FaceNames);
        Assert.Equal(("ECL", "350", "reversible_card"), (tomb.SetCode, tomb.CollectorNumber, tomb.Layout));
        Assert.Equal(
            "https://cards.scryfall.io/normal/front/3/0/307fdde3-43f6-4d80-884a-4a85314ab8e4.jpg?1783904369",
            tomb.ImageUri);
        Assert.Equal("overgrown tomb // overgrown tomb overgrown tomb", tomb.SearchText);
        Assert.Equal(
            [Guid.Parse(ReversibleIds.EstridOracle), Guid.Parse(ReversibleIds.EstridOracle)],
            rows.Where(row => row.Id != tomb.Id).Select(static row => row.OracleCardId));
    }

    [Fact]
    public async Task AReversiblePrintWithoutOneSharedFaceOracleIdIsMissingItsOracleId()
    {
        static JsonObject Tomb(Action<JsonObject> change)
        {
            var card = ReversibleCards()[0];
            change(card);
            return card;
        }

        static JsonArray Faces(JsonObject card) => card["card_faces"]!.AsArray();

        var cards = JsonArray(
        [
            Tomb(static card => Faces(card)[1]!["oracle_id"] = ReversibleIds.EstridOracle),
            Tomb(static card => Faces(card)[1]!.AsObject().Remove("oracle_id")),
            Tomb(static card => Faces(card)[1]!["oracle_id"] = ""),
            Tomb(static card => Faces(card)[1] = "face"),
            Tomb(static card => card["card_faces"] = new JsonArray()),
            Tomb(static card => card["layout"] = "transform")
        ]);

        var (result, rows) = await StreamAsync(cards, Sets());

        Assert.Empty(rows);
        Assert.Equal("6 missing oracle_id", result.WarningSummary);
    }

    [Fact]
    public async Task ATopLevelOracleIdWinsOverFaceValuesAndANonStringOneFallsBackToTheFaces()
    {
        var topLevel = ReversibleCards()[0];
        topLevel["oracle_id"] = OracleX;
        var numeric = ReversibleCards()[0];
        numeric["id"] = PrintA;
        numeric["oracle_id"] = 7;

        var (_, rows) = await StreamAsync(JsonArray([topLevel, numeric]), Sets());

        Assert.Equal([Guid.Parse(OracleX), Guid.Parse(ReversibleIds.OvergrownTombOracle)], rows.Select(static row => row.OracleCardId));
    }

    [Fact]
    public async Task AReversiblePrintsMalformedFaceOracleIdFailsTheStream()
    {
        var card = ReversibleCards()[0];
        foreach (var face in card["card_faces"]!.AsArray())
        {
            face!["oracle_id"] = "not-a-uuid";
        }

        var error = await Assert.ThrowsAsync<CatalogSourceFormatException>(() => StreamAsync(JsonArray([card]), Sets()));

        Assert.Equal("Card source element 0 field oracle_id is not a UUID.", error.Message);
    }

    [Fact]
    public async Task NothingSkippedLeavesNoWarningSummary()
    {
        var (result, _) = await StreamAsync(JsonArray([Card(PrintA, OracleX)]), Sets());

        Assert.Equal(0, result.SkippedCount);
        Assert.Null(result.WarningSummary);
    }

    [Fact]
    public async Task APrintIsNormalizedIntoItsStoredRow()
    {
        var sets = Sets(Set("ldg", "expansion"), Set("pldg", "promo", parent: "ldg", name: "LDG Promos"));
        var card = Card(PrintA, OracleX, name: "Fire // Ice", set: "pldg", collectorNumber: "12a", extra: new Dictionary<string, JsonNode?>
        {
            ["set_name"] = "Payload Set Name",
            ["set_type"] = "payload_type",
            ["released_at"] = "2025-02-03",
            ["layout"] = "split",
            ["rarity"] = "uncommon",
            ["prices"] = new JsonObject { ["usd"] = "1.50", ["usd_foil"] = "", ["eur"] = null, ["tix"] = "0.02" },
            ["finishes"] = new JsonArray("nonfoil", "etched"),
            ["foil"] = true,
            ["scryfall_uri"] = "https://scryfall.example.test/card/a",
            ["card_faces"] = new JsonArray(
                new JsonObject { ["name"] = "Fire", ["image_uris"] = new JsonObject { ["normal"] = "https://img.example.test/fire.jpg" } },
                new JsonObject { ["name"] = "Ice" },
                new JsonObject { ["name"] = "Fire" },
                new JsonObject { ["name"] = null })
        });

        var (_, rows) = await StreamAsync(JsonArray([card]), sets);
        var row = Assert.Single(rows);

        Assert.Equal(Guid.Parse(PrintA), row.Id);
        Assert.Equal(Guid.Parse(OracleX), row.OracleCardId);
        Assert.Equal(("mtg", "scryfall"), (row.Game, row.Provider));
        Assert.Equal(["Fire", "Ice"], row.FaceNames);
        Assert.Equal("PLDG", row.SetCode);
        // The resolved set's name and type win over the payload's.
        Assert.Equal("LDG Promos", row.SetName);
        Assert.Equal("promo", row.SetType);
        Assert.Equal("12a", row.CollectorNumber);
        Assert.Equal(new DateOnly(2025, 2, 3), row.ReleasedAt);
        Assert.Equal(("split", "uncommon"), (row.Layout, row.Rarity));
        Assert.Equal(1.50m, row.PriceUsd);
        Assert.Equal("1.50", row.PriceUsd!.Value.ToString(System.Globalization.CultureInfo.InvariantCulture));
        Assert.Null(row.PriceUsdFoil);
        Assert.Null(row.PriceUsdEtched);
        Assert.Null(row.PriceEur);
        Assert.Equal(0.02m, row.PriceTix);
        Assert.True(row.IsNonfoilAvailable);
        Assert.True(row.IsFoilAvailable);
        Assert.True(row.IsEtchedAvailable);
        Assert.Equal("https://img.example.test/fire.jpg", row.ImageUri);
        Assert.Equal("fire // ice fire ice", row.SearchText);
        Assert.Equal("LDG", row.ParentSetCode);
        Assert.Equal("https://svgs.example.test/sets/pldg.svg", row.IconSvgUri);
        Assert.Equal("LDG", row.StandardReleaseRootCode);
        Assert.True(row.IsStandardFamilyPrint);
        Assert.False(row.IsVariation);
        Assert.Null(row.VariationOfPrintId);
        Assert.Equal(row.Id, row.VariationRootPrintId);
        Assert.Equal(card.ToJsonString(), Encoding.UTF8.GetString(row.Payload.Span));
    }

    [Fact]
    public async Task APrintWithoutAKnownSetFallsBackToItsPayload()
    {
        var card = Card(PrintA, OracleX, set: "zzz", extra: new Dictionary<string, JsonNode?>
        {
            ["set_name"] = "Payload Name",
            ["set_type"] = "funny",
            ["released_at"] = "not-a-date",
            ["image_uris"] = new JsonObject { ["normal"] = null },
            ["card_faces"] = new JsonArray(new JsonObject { ["name"] = "Face", ["image_uris"] = new JsonObject { ["normal"] = "https://img.example.test/face.jpg" } })
        });

        var (_, rows) = await StreamAsync(JsonArray([card, Card(PrintB, OracleY, set: "yyy")]), Sets());

        Assert.Equal("Payload Name", rows[0].SetName);
        Assert.Equal("funny", rows[0].SetType);
        Assert.Null(rows[0].ReleasedAt);
        // A top-level image_uris with a normal key wins even when it is null.
        Assert.Null(rows[0].ImageUri);
        Assert.Null(rows[0].StandardReleaseRootCode);
        Assert.False(rows[0].IsStandardFamilyPrint);
        // No set row and no payload set name: the set code itself.
        Assert.Equal("YYY", rows[1].SetName);
        Assert.Null(rows[1].SetType);
        Assert.False(rows[1].IsNonfoilAvailable);
    }

    [Fact]
    public async Task OnlyJsonTrueMarksAVariation()
    {
        var cards = JsonArray(
        [
            Card(PrintA, OracleX, extra: new Dictionary<string, JsonNode?> { ["variation"] = true, ["variation_of"] = PrintB }),
            Card(PrintB, OracleX, extra: new Dictionary<string, JsonNode?> { ["variation"] = true, ["variation_of"] = "" }),
            Card(PrintC, OracleX, extra: new Dictionary<string, JsonNode?> { ["variation"] = "yes", ["variation_of"] = PrintA })
        ]);

        var (_, rows) = await StreamAsync(cards, Sets());

        Assert.Equal((true, Guid.Parse(PrintB), Guid.Parse(PrintB)), (rows[0].IsVariation, rows[0].VariationOfPrintId, rows[0].VariationRootPrintId));
        Assert.Equal((true, (Guid?)null, Guid.Parse(PrintB)), (rows[1].IsVariation, rows[1].VariationOfPrintId, rows[1].VariationRootPrintId));
        // Only JSON true is a variation; the streaming root of a non-variation is itself.
        Assert.Equal((false, Guid.Parse(PrintA), Guid.Parse(PrintC)), (rows[2].IsVariation, rows[2].VariationOfPrintId, rows[2].VariationRootPrintId));
    }

    [Fact]
    public async Task SearchTextUsesUnicodeLowercasingAndTrimming()
    {
        var card = Card(PrintA, OracleX, name: "İSTANBUL ΣΣ ", extra: new Dictionary<string, JsonNode?>
        {
            ["card_faces"] = new JsonArray(new JsonObject { ["name"] = "​Zero" })
        });

        var (_, rows) = await StreamAsync(JsonArray([card]), Sets());

        Assert.Equal("i̇stanbul σσ  ​zero", rows[0].SearchText);
    }

    [Fact]
    public async Task ARepeatedPrintIdKeepsItsLastOccurrenceAndCountsOnce()
    {
        var cards = JsonArray(
        [
            Card(PrintA, OracleX, name: "First"),
            Card(PrintB, OracleX),
            Card(PrintA, OracleY, name: "Last")
        ]);

        var sink = new RecordingSink();
        var result = await CatalogCardStreamProcessor.ProcessAsync(
            new MemoryStream(cards),
            CatalogCardFileFormat.JsonArray,
            Sets(),
            sink,
            Microsoft.Extensions.Logging.Abstractions.NullLogger.Instance,
            TestContext.Current.CancellationToken);

        // Every occurrence reaches staging with its ordinal; staging keeps the last.
        Assert.Equal([0, 1, 2], sink.Ordinals);
        Assert.Equal(3, result.ValidCount);
        Assert.Equal(2, result.Prints.Count);
        Assert.Equal(1, result.DuplicateCount);
        var kept = Assert.Single(result.Prints, static print => print.Id == Guid.Parse(PrintA));
        Assert.Equal(Guid.Parse(OracleY), kept.OracleCardId);

        var plan = CatalogFinalizePlanner.Plan(result.Prints, new DateOnly(2026, 11, 20));
        Assert.Equal(2, plan.PrintCount);
        Assert.Equal(2, plan.OracleCount);
        Assert.All(plan.Oracles, static oracle => Assert.Equal(1, oracle.PrintCount));
    }

    [Fact]
    public async Task AFatalDecodeErrorPartwayThroughStreamingThrowsAFormatError()
    {
        var valid = Encoding.UTF8.GetString(JsonArray([Card(PrintA, OracleX)]));
        var truncated = Encoding.UTF8.GetBytes(valid[..^1] + ",{\"id\": \"" + PrintB + "\", \"name\": ");

        var sink = new RecordingSink();
        var error = await Assert.ThrowsAsync<CatalogSourceFormatException>(() => CatalogCardStreamProcessor.ProcessAsync(
            new MemoryStream(truncated),
            CatalogCardFileFormat.JsonArray,
            Sets(),
            sink,
            Microsoft.Extensions.Logging.Abstractions.NullLogger.Instance,
            TestContext.Current.CancellationToken));

        // The first element was staged before the failure; the import discards staging.
        Assert.Single(sink.Rows);
        Assert.Contains("element 1", error.Message, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("{\"data\": []}", "root is not a JSON array")]
    [InlineData("[1]", "is not a JSON object")]
    [InlineData("[{\"id\": \"x\"}] trailing", "not valid JSON")]
    [InlineData("[{\"id\": \"x\",}]", "not valid JSON")]
    [InlineData("", "not valid JSON")]
    public async Task MalformedSourcesFail(string json, string expected)
    {
        var error = await Assert.ThrowsAsync<CatalogSourceFormatException>(() =>
            StreamAsync(Encoding.UTF8.GetBytes(json), Sets()));

        Assert.Contains(expected, error.Message, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("{\"prices\": null}", "prices is not an object")]
    [InlineData("{\"prices\": {\"usd\": \"abc\"}}", "prices.usd is not a decimal")]
    [InlineData("{\"id\": \"not-a-uuid\"}", "id is not a UUID")]
    [InlineData("{\"variation_of\": \"nope\"}", "variation_of is not a UUID")]
    [InlineData("{\"layout\": 5}", "layout is not a string")]
    [InlineData("{\"released_at\": 20250101}", "released_at is not a date string")]
    [InlineData("{\"card_faces\": [\"x\"]}", "card_faces has a face that is not an object")]
    public async Task UnstorableValuesFailTheImport(string overrides, string expected)
    {
        var card = Card(PrintA, OracleX);
        foreach (var (key, value) in JsonNode.Parse(overrides)!.AsObject())
        {
            card[key] = value?.DeepClone();
        }

        var error = await Assert.ThrowsAsync<CatalogSourceFormatException>(() => StreamAsync(JsonArray([card]), Sets()));

        Assert.Contains(expected, error.Message, StringComparison.Ordinal);
        Assert.DoesNotContain("abc", error.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task JsonNumberPricesKeepTheirShortestDecimalForm()
    {
        var card = Card(PrintA, OracleX, extra: new Dictionary<string, JsonNode?>
        {
            ["prices"] = JsonNode.Parse("{\"usd\": 2, \"eur\": 1.50, \"tix\": 1e2}")
        });

        var (_, rows) = await StreamAsync(JsonArray([card]), Sets());

        // Integers stay exact; floats take the shortest float text, which keeps at least one fraction digit.
        Assert.Equal("2", rows[0].PriceUsd!.Value.ToString(System.Globalization.CultureInfo.InvariantCulture));
        Assert.Equal("1.5", rows[0].PriceEur!.Value.ToString(System.Globalization.CultureInfo.InvariantCulture));
        Assert.Equal("100.0", rows[0].PriceTix!.Value.ToString(System.Globalization.CultureInfo.InvariantCulture));
    }

    [Fact]
    public async Task GzippedSourcesStreamAcrossTinyReads()
    {
        var cards = Enumerable.Range(0, 50)
            .Select(static index => (JsonNode)Card($"00000000-0000-4000-8000-{index:x12}", OracleX, name: $"Card é {index}"))
            .ToArray();
        var gzipped = Gzip(JsonArray(cards));
        await using var stream = new System.IO.Compression.GZipStream(new TricklingStream(gzipped, 3), System.IO.Compression.CompressionMode.Decompress);

        var sink = new RecordingSink();
        var result = await CatalogCardStreamProcessor.ProcessAsync(
            stream,
            CatalogCardFileFormat.JsonArray,
            Sets(),
            sink,
            Microsoft.Extensions.Logging.Abstractions.NullLogger.Instance,
            TestContext.Current.CancellationToken);

        Assert.Equal(50, result.Prints.Count);
        Assert.Equal(cards.Select(static card => card.ToJsonString()), sink.Rows.Select(static row => Encoding.UTF8.GetString(row.Payload.Span)));
    }

    [Fact]
    public async Task AnElementLargerThanTheInitialBufferIsReadWhole()
    {
        var big = Card(PrintA, OracleX, extra: new Dictionary<string, JsonNode?> { ["oracle_text"] = new string('x', 700_000) });
        var bytes = JsonArray([Card(PrintB, OracleX), big, Card(PrintC, OracleX)]);

        var (result, rows) = await StreamAsync(bytes, Sets());

        Assert.Equal(3, result.Prints.Count);
        Assert.Equal(big.ToJsonString(), Encoding.UTF8.GetString(rows[1].Payload.Span));
    }

    [Fact]
    public async Task OpenFileDecompressesByTheGzSuffixAndTheNameChoosesTheFormat()
    {
        using var scratch = new ScratchDirectory();
        var plain = JsonArray([Card(PrintA, OracleX)]);
        var lines = JsonLines([Card(PrintA, OracleX), Card(PrintB, OracleX)]);
        var files = new[]
        {
            (scratch.Write("cards.json.gz", Gzip(plain)), CatalogCardFileFormat.JsonArray, 1),
            (scratch.Write("cards.json", plain), CatalogCardFileFormat.JsonArray, 1),
            (scratch.Write("default-cards-20261121100620.jsonl.gz", Gzip(lines)), CatalogCardFileFormat.JsonLines, 2),
            (scratch.Write("cards.jsonl", lines), CatalogCardFileFormat.JsonLines, 2),
        };

        foreach (var (path, format, expected) in files)
        {
            Assert.Equal(format, CatalogCardFileReader.FormatOf(path));
            await using var stream = CatalogCardFileReader.OpenFile(path, out var opened);
            Assert.Equal(format, opened);
            var count = await CatalogCardFileReader.ReadAsync(stream, format, static (_, _, _) => ValueTask.CompletedTask, TestContext.Current.CancellationToken);
            Assert.Equal(expected, count);
        }
    }

    /// <summary>
    /// A gzipped file cut short decompresses cleanly to fewer bytes: cut mid-stream, or with
    /// its trailer stripped so every line is whole. The trailer length check refuses both.
    /// </summary>
    [Theory]
    [InlineData(2)]
    [InlineData(8)]
    [InlineData(4)]
    public async Task AGzipFileCutShortFailsInsteadOfReadingFewerCards(int cut)
    {
        using var scratch = new ScratchDirectory();
        var cards = Enumerable.Range(0, 400).Select(static i => Card(Guid.NewGuid().ToString(), OracleX)).ToArray();
        var whole = Gzip(JsonLines(cards));
        var path = scratch.Write("default-cards-1.jsonl.gz", cut == 2 ? whole[..(whole.Length / 2)] : whole[..^cut]);
        var intact = scratch.Write("intact.jsonl.gz", whole);

        await using (var stream = CatalogCardFileReader.OpenFile(intact, out var format))
        {
            Assert.Equal(400, await CatalogCardFileReader.ReadAsync(stream, format, static (_, _, _) => ValueTask.CompletedTask, TestContext.Current.CancellationToken));
        }

        await using (var stream = CatalogCardFileReader.OpenFile(path, out var format))
        {
            var error = await Assert.ThrowsAsync<CatalogSourceFormatException>(() =>
                CatalogCardFileReader.ReadAsync(stream, format, static (_, _, _) => ValueTask.CompletedTask, TestContext.Current.CancellationToken));
            Assert.Contains("not valid gzip data", error.Message, StringComparison.Ordinal);
        }
    }

    /// <summary>Scryfall bulk format: one card object per line streams like an array element.</summary>
    [Fact]
    public async Task JsonLinesCardsStreamOnePerLine()
    {
        var big = Card(PrintC, OracleY, extra: new Dictionary<string, JsonNode?> { ["oracle_text"] = new string('x', 700_000) });
        var cards = new[] { Card(PrintA, OracleX), Card(PrintB, OracleX), big };

        var (lineResult, lineRows) = await StreamAsync(JsonLines(cards), Sets(), CatalogCardFileFormat.JsonLines);
        var (arrayResult, arrayRows) = await StreamAsync(JsonArray(cards), Sets());

        Assert.Equal(3, lineResult.Prints.Count);
        Assert.Equal(arrayRows.Select(static row => row.Payload.ToArray()), lineRows.Select(static row => row.Payload.ToArray()));
        Assert.Equal(arrayResult.Prints.Select(static print => print.Id), lineResult.Prints.Select(static print => print.Id));
    }

    [Theory]
    [InlineData("", "has no cards")]
    [InlineData(" \n\n", "has no cards")]
    [InlineData("[{\"id\": \"x\"}]\n", "top-level value that is not a JSON object")]
    [InlineData("{\"id\": \"x\"}\n5\n", "top-level value that is not a JSON object")]
    [InlineData("{\"id\": \"x\"}\n{\"id\": ", "not valid JSON")]
    [InlineData("{\"id\": \"x\",}\n", "not valid JSON")]
    public async Task MalformedJsonLinesSourcesFail(string text, string expected)
    {
        var error = await Assert.ThrowsAsync<CatalogSourceFormatException>(() =>
            StreamAsync(Encoding.UTF8.GetBytes(text), Sets(), CatalogCardFileFormat.JsonLines));

        Assert.Contains(expected, error.Message, StringComparison.Ordinal);
    }
}
