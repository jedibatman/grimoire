using System.Text.Json;
using Grimoire.Server.Features.Catalog.Contracts;
using Grimoire.Server.Features.Collection.Internal.Rules;

namespace Grimoire.Server.IntegrationTests.Collection;

/// <summary>
/// The collection product rules, one named test per edge case. Each changeset case gives the
/// submitted attributes, the stored entry, and the print lookup result, and pins the
/// resulting errors and fields.
/// </summary>
public sealed class CollectionRuleTests
{
    private const string PrintId = "22222222-2222-2222-2222-222222222222";

    /// <summary>A print available in nonfoil only: Bolt, LEA 161.</summary>
    private static readonly CatalogPrintReference NonfoilOnly = new(
        Guid.Parse(PrintId), "Bolt", "LEA", "161", true, false, false, Guid.Parse("44444444-4444-4444-4444-444444444444"));

    /// <summary>The same print advertising no finish.</summary>
    private static readonly CatalogPrintReference NoneAdvertised = NonfoilOnly with { IsNonfoilAvailable = false };

    private static readonly CollectionCardFields Pokemon = new(null, "pokemon", "Pika", null, null, 3, "foil", "damaged", "n");

    private static readonly CollectionCardFields Magic = new(Guid.Parse(PrintId), "mtg", "Bolt", "LEA", "161", 2, "nonfoil", "near_mint", null);

    private static readonly CollectionCardFields MagicUnknownFinish = Magic with { Finish = "unknown" };

    private static readonly CollectionCardFields MagicUnlinked = Magic with { CatalogPrintId = null };

    /// <summary>An <c>other</c>-game row stored before normalization: lowercase, padded text.</summary>
    private static readonly CollectionCardFields UnnormalizedOther = new(null, "other", " Pika ", "neo", " 5 ", 1, "foil", "near_mint", " n ");

    /// <summary>label, card JSON, current entry, print result, errors JSON, resulting fields.</summary>
    public static TheoryData<string, string, string, string, string, string> ChangesetCases => new()
    {
        // Defaults and the finish requirement.
        { "finish empty", """{"game":"pokemon","name":"X","quantity":1,"finish":""}""", "new", "missing", """{"finish":["must be selected for new collection entries"]}""", "pokemon|X|nil|nil|1|unknown|near_mint|nil|nil" },
        { "finish null", """{"game":"pokemon","name":"X","quantity":1,"finish":null}""", "new", "missing", """{"finish":["must be selected for new collection entries","can't be blank"]}""", "pokemon|X|nil|nil|1|unknown|near_mint|nil|nil" },
        { "finish omitted", """{"game":"pokemon","name":"X","quantity":1}""", "new", "missing", """{"finish":["must be selected for new collection entries"]}""", "pokemon|X|nil|nil|1|unknown|near_mint|nil|nil" },
        { "finish whitespace", """{"game":"pokemon","name":"X","quantity":1,"finish":"  "}""", "new", "missing", """{"finish":["must be selected for new collection entries"]}""", "pokemon|X|nil|nil|1|unknown|near_mint|nil|nil" },
        { "finish uppercase", """{"game":"pokemon","name":"X","quantity":1,"finish":"FOIL"}""", "new", "missing", """{"finish":["must be selected for new collection entries","is invalid"]}""", "pokemon|X|nil|nil|1|unknown|near_mint|nil|nil" },
        { "finish null with print", $$"""{"catalog_print_id":"{{PrintId}}","quantity":1,"finish":null}""", "new", "ok", """{"finish":["must be selected for new collection entries","can't be blank"]}""", $"mtg|Bolt|LEA|161|1|unknown|near_mint|nil|{PrintId}" },
        { "finish empty with print", $$"""{"catalog_print_id":"{{PrintId}}","quantity":1,"finish":""}""", "new", "ok", """{"finish":["must be selected for new collection entries"]}""", $"mtg|Bolt|LEA|161|1|unknown|near_mint|nil|{PrintId}" },
        { "finish not advertised", $$"""{"catalog_print_id":"{{PrintId}}","quantity":1,"finish":"foil"}""", "new", "ok", """{"finish":["is not available for the selected print"]}""", $"mtg|Bolt|LEA|161|1|foil|near_mint|nil|{PrintId}" },
        { "finish with none advertised", $$"""{"catalog_print_id":"{{PrintId}}","quantity":1,"finish":"etched"}""", "new", "none", "{}", $"mtg|Bolt|LEA|161|1|etched|near_mint|nil|{PrintId}" },

        // Quantity casting.
        { "quantity string", """{"game":"pokemon","name":"X","quantity":"3","finish":"foil"}""", "new", "missing", "{}", "pokemon|X|nil|nil|3|foil|near_mint|nil|nil" },
        { "quantity plus sign", """{"game":"pokemon","name":"X","quantity":"+3","finish":"foil"}""", "new", "missing", "{}", "pokemon|X|nil|nil|3|foil|near_mint|nil|nil" },
        { "quantity negative string", """{"game":"pokemon","name":"X","quantity":"-3","finish":"foil"}""", "new", "missing", """{"quantity":["must be greater than 0"]}""", "pokemon|X|nil|nil|-3|foil|near_mint|nil|nil" },
        { "quantity leading space", """{"game":"pokemon","name":"X","quantity":" 3","finish":"foil"}""", "new", "missing", """{"quantity":["is invalid"]}""", "pokemon|X|nil|nil|nil|foil|near_mint|nil|nil" },
        { "quantity trailing space", """{"game":"pokemon","name":"X","quantity":"3 ","finish":"foil"}""", "new", "missing", """{"quantity":["is invalid"]}""", "pokemon|X|nil|nil|nil|foil|near_mint|nil|nil" },
        { "quantity fraction", """{"game":"pokemon","name":"X","quantity":3.5,"finish":"foil"}""", "new", "missing", """{"quantity":["is invalid"]}""", "pokemon|X|nil|nil|nil|foil|near_mint|nil|nil" },
        { "quantity float literal", """{"game":"pokemon","name":"X","quantity":3.0,"finish":"foil"}""", "new", "missing", """{"quantity":["is invalid"]}""", "pokemon|X|nil|nil|nil|foil|near_mint|nil|nil" },
        { "quantity boolean", """{"game":"pokemon","name":"X","quantity":true,"finish":"foil"}""", "new", "missing", """{"quantity":["is invalid"]}""", "pokemon|X|nil|nil|nil|foil|near_mint|nil|nil" },
        { "quantity word", """{"game":"pokemon","name":"X","quantity":"abc","finish":"foil"}""", "new", "missing", """{"quantity":["is invalid"]}""", "pokemon|X|nil|nil|nil|foil|near_mint|nil|nil" },
        { "quantity null", """{"game":"pokemon","name":"X","quantity":null,"finish":"foil"}""", "new", "missing", """{"quantity":["can't be blank"]}""", "pokemon|X|nil|nil|nil|foil|near_mint|nil|nil" },
        { "quantity empty", """{"game":"pokemon","name":"X","quantity":"","finish":"foil"}""", "new", "missing", """{"quantity":["can't be blank"]}""", "pokemon|X|nil|nil|nil|foil|near_mint|nil|nil" },
        { "quantity whitespace", """{"game":"pokemon","name":"X","quantity":"  ","finish":"foil"}""", "new", "missing", """{"quantity":["can't be blank"]}""", "pokemon|X|nil|nil|nil|foil|near_mint|nil|nil" },
        { "quantity zero", """{"game":"pokemon","name":"X","quantity":0,"finish":"foil"}""", "new", "missing", """{"quantity":["must be greater than 0"]}""", "pokemon|X|nil|nil|0|foil|near_mint|nil|nil" },
        { "quantity minus one", """{"game":"pokemon","name":"X","quantity":-1,"finish":"foil"}""", "new", "missing", """{"quantity":["must be greater than 0"]}""", "pokemon|X|nil|nil|-1|foil|near_mint|nil|nil" },
        { "quantity zero string", """{"game":"pokemon","name":"X","quantity":"0","finish":"foil"}""", "new", "missing", """{"quantity":["must be greater than 0"]}""", "pokemon|X|nil|nil|0|foil|near_mint|nil|nil" },
        { "quantity negative zero string", """{"game":"pokemon","name":"X","quantity":"-0","finish":"foil"}""", "new", "missing", """{"quantity":["must be greater than 0"]}""", "pokemon|X|nil|nil|0|foil|near_mint|nil|nil" },
        { "quantity leading zeros", """{"game":"pokemon","name":"X","quantity":"007","finish":"foil"}""", "new", "missing", "{}", "pokemon|X|nil|nil|7|foil|near_mint|nil|nil" },
        { "quantity 31 bytes", """{"game":"pokemon","name":"X","quantity":"0000000000000000000000000000001","finish":"foil"}""", "new", "missing", "{}", "pokemon|X|nil|nil|1|foil|near_mint|nil|nil" },
        { "quantity 32 bytes", """{"game":"pokemon","name":"X","quantity":"00000000000000000000000000000001","finish":"foil"}""", "new", "missing", """{"quantity":["is invalid"]}""", "pokemon|X|nil|nil|nil|foil|near_mint|nil|nil" },
        { "quantity underscore", """{"game":"pokemon","name":"X","quantity":"1_000","finish":"foil"}""", "new", "missing", """{"quantity":["is invalid"]}""", "pokemon|X|nil|nil|nil|foil|near_mint|nil|nil" },
        { "quantity omitted", """{"game":"pokemon","name":"X","finish":"foil"}""", "new", "missing", """{"quantity":["can't be blank"]}""", "pokemon|X|nil|nil|nil|foil|near_mint|nil|nil" },
        { "quantity list", """{"game":"pokemon","name":"X","quantity":[1],"finish":"foil"}""", "new", "missing", """{"quantity":["is invalid"]}""", "pokemon|X|nil|nil|nil|foil|near_mint|nil|nil" },
        { "quantity map", """{"game":"pokemon","name":"X","quantity":{},"finish":"foil"}""", "new", "missing", """{"quantity":["is invalid"]}""", "pokemon|X|nil|nil|nil|foil|near_mint|nil|nil" },

        // Game, condition, and text casting.
        { "game empty defaults to mtg", """{"game":"","name":"X","quantity":1,"finish":"foil"}""", "new", "missing", """{"set_code":["can't be blank"],"collector_number":["can't be blank"],"catalog_print_id":["must reference a catalog print for Magic entries"]}""", "mtg|X|nil|nil|1|foil|near_mint|nil|nil" },
        { "game null", """{"game":null,"name":"X","quantity":1,"finish":"foil"}""", "new", "missing", """{"set_code":["can't be blank"],"collector_number":["can't be blank"],"game":["can't be blank"],"catalog_print_id":["must reference a catalog print for Magic entries"]}""", "mtg|X|nil|nil|1|foil|near_mint|nil|nil" },
        { "game uppercase", """{"game":"MTG","name":"X","quantity":1,"finish":"foil"}""", "new", "missing", """{"set_code":["can't be blank"],"collector_number":["can't be blank"],"game":["is invalid"],"catalog_print_id":["must reference a catalog print for Magic entries"]}""", "mtg|X|nil|nil|1|foil|near_mint|nil|nil" },
        { "game padded", """{"game":" pokemon","name":"X","quantity":1,"finish":"foil"}""", "new", "missing", """{"set_code":["can't be blank"],"collector_number":["can't be blank"],"game":["is invalid"],"catalog_print_id":["must reference a catalog print for Magic entries"]}""", "mtg|X|nil|nil|1|foil|near_mint|nil|nil" },
        { "game number", """{"game":5,"name":"X","quantity":1,"finish":"foil"}""", "new", "missing", """{"set_code":["can't be blank"],"collector_number":["can't be blank"],"game":["is invalid"],"catalog_print_id":["must reference a catalog print for Magic entries"]}""", "mtg|X|nil|nil|1|foil|near_mint|nil|nil" },
        { "condition empty defaults", """{"game":"pokemon","name":"X","quantity":1,"finish":"foil","condition":""}""", "new", "missing", "{}", "pokemon|X|nil|nil|1|foil|near_mint|nil|nil" },
        { "condition null", """{"game":"pokemon","name":"X","quantity":1,"finish":"foil","condition":null}""", "new", "missing", """{"condition":["can't be blank"]}""", "pokemon|X|nil|nil|1|foil|near_mint|nil|nil" },
        { "condition unknown token", """{"game":"pokemon","name":"X","quantity":1,"finish":"foil","condition":"good"}""", "new", "missing", """{"condition":["is invalid"]}""", "pokemon|X|nil|nil|1|foil|near_mint|nil|nil" },
        { "name whitespace", """{"game":"pokemon","name":"   ","quantity":1,"finish":"foil"}""", "new", "missing", """{"name":["can't be blank"]}""", "pokemon|nil|nil|nil|1|foil|near_mint|nil|nil" },
        { "name null", """{"game":"pokemon","name":null,"quantity":1,"finish":"foil"}""", "new", "missing", """{"name":["can't be blank"]}""", "pokemon|nil|nil|nil|1|foil|near_mint|nil|nil" },
        { "name number", """{"game":"pokemon","name":5,"quantity":1,"finish":"foil"}""", "new", "missing", """{"name":["is invalid"]}""", "pokemon|nil|nil|nil|1|foil|near_mint|nil|nil" },
        { "name list", """{"game":"pokemon","name":["a"],"quantity":1,"finish":"foil"}""", "new", "missing", """{"name":["is invalid"]}""", "pokemon|nil|nil|nil|1|foil|near_mint|nil|nil" },
        { "text trimmed and set code upcased", """{"game":"pokemon","name":"  Pika  ","set_code":" base ","collector_number":" 5 ","notes":"  hi  ","quantity":1,"finish":"foil"}""", "new", "missing", "{}", "pokemon|Pika|BASE|5|1|foil|near_mint|hi|nil" },
        { "unicode whitespace trimmed", "{\"game\":\"pokemon\",\"name\":\"\\u00a0Pika\\u00a0\",\"set_code\":\" \",\"notes\":\"\\u3000\",\"quantity\":1,\"finish\":\"foil\"}", "new", "missing", "{}", "pokemon|Pika|nil|nil|1|foil|near_mint|nil|nil" },
        { "blank optional text", """{"game":"pokemon","name":"X","set_code":"  ","collector_number":"  ","notes":"  ","quantity":1,"finish":"foil"}""", "new", "missing", "{}", "pokemon|X|nil|nil|1|foil|near_mint|nil|nil" },
        { "set code special casing", """{"game":"pokemon","name":"X","set_code":"stra\u00dfe","quantity":1,"finish":"foil"}""", "new", "missing", "{}", "pokemon|X|STRASSE|nil|1|foil|near_mint|nil|nil" },

        // Catalog identity.
        { "magic without a print", """{"game":"mtg","name":"Bolt","quantity":1,"finish":"nonfoil"}""", "new", "missing", """{"set_code":["can't be blank"],"collector_number":["can't be blank"],"catalog_print_id":["must reference a catalog print for Magic entries"]}""", "mtg|Bolt|nil|nil|1|nonfoil|near_mint|nil|nil" },
        { "magic with nothing", """{"quantity":1,"finish":"nonfoil"}""", "new", "missing", """{"name":["can't be blank"],"set_code":["can't be blank"],"collector_number":["can't be blank"],"catalog_print_id":["must reference a catalog print for Magic entries"]}""", "mtg|nil|nil|nil|1|nonfoil|near_mint|nil|nil" },
        { "print not found", $$"""{"catalog_print_id":"{{PrintId}}","quantity":1,"finish":"nonfoil"}""", "new", "notfound", """{"name":["can't be blank"],"set_code":["can't be blank"],"collector_number":["can't be blank"],"catalog_print_id":["does not reference a known catalog print"]}""", $"mtg|nil|nil|nil|1|nonfoil|near_mint|nil|{PrintId}" },
        { "print overrides supplied identity", $$"""{"catalog_print_id":"{{PrintId}}","quantity":1,"finish":"nonfoil","game":"pokemon","name":"Other","set_code":"zzz"}""", "new", "ok", "{}", $"mtg|Bolt|LEA|161|1|nonfoil|near_mint|nil|{PrintId}" },
        { "print id padded", $$"""{"catalog_print_id":" {{PrintId}} ","quantity":1,"finish":"nonfoil"}""", "new", "ok", "{}", $"mtg|Bolt|LEA|161|1|nonfoil|near_mint|nil|{PrintId}" },
        { "print id empty", """{"catalog_print_id":"","quantity":1,"finish":"nonfoil"}""", "new", "missing", """{"name":["can't be blank"],"set_code":["can't be blank"],"collector_number":["can't be blank"],"catalog_print_id":["must reference a catalog print for Magic entries"]}""", "mtg|nil|nil|nil|1|nonfoil|near_mint|nil|nil" },
        { "empty card", "{}", "new", "missing", """{"name":["can't be blank"],"finish":["must be selected for new collection entries"],"set_code":["can't be blank"],"collector_number":["can't be blank"],"quantity":["can't be blank"],"catalog_print_id":["must reference a catalog print for Magic entries"]}""", "mtg|nil|nil|nil|nil|unknown|near_mint|nil|nil" },
        { "unknown members ignored", """{"game":"pokemon","name":"X","quantity":1,"finish":"foil","id":"x","user_id":"y","copy_count":9,"inserted_at":"z"}""", "new", "missing", "{}", "pokemon|X|nil|nil|1|foil|near_mint|nil|nil" },

        // Updates of an existing group.
        { "update with no field", "{}", "pokemon", "missing", "{}", "pokemon|Pika|nil|nil|3|foil|damaged|n|nil" },
        { "update game empty becomes mtg", """{"game":""}""", "pokemon", "missing", """{"set_code":["can't be blank"],"collector_number":["can't be blank"],"catalog_print_id":["must reference a catalog print for Magic entries"]}""", "mtg|Pika|nil|nil|3|foil|damaged|n|nil" },
        { "update condition empty becomes near mint", """{"condition":""}""", "pokemon", "missing", "{}", "pokemon|Pika|nil|nil|3|foil|near_mint|n|nil" },
        { "update finish empty", """{"finish":""}""", "pokemon", "missing", """{"finish":["must be selected for collection entries"]}""", "pokemon|Pika|nil|nil|3|unknown|damaged|n|nil" },
        { "update finish unknown", """{"finish":"unknown"}""", "pokemon", "missing", """{"finish":["must be selected for collection entries"]}""", "pokemon|Pika|nil|nil|3|unknown|damaged|n|nil" },
        { "update quantity empty", """{"quantity":""}""", "pokemon", "missing", """{"quantity":["can't be blank"]}""", "pokemon|Pika|nil|nil|3|foil|damaged|n|nil" },
        { "update quantity null", """{"quantity":null}""", "pokemon", "missing", """{"quantity":["can't be blank"]}""", "pokemon|Pika|nil|nil|3|foil|damaged|n|nil" },
        { "update name empty", """{"name":""}""", "pokemon", "missing", """{"name":["can't be blank"]}""", "pokemon|Pika|nil|nil|3|foil|damaged|n|nil" },
        { "update notes null", """{"notes":null}""", "pokemon", "missing", "{}", "pokemon|Pika|nil|nil|3|foil|damaged|nil|nil" },
        { "update game to mtg", """{"game":"mtg"}""", "pokemon", "missing", """{"set_code":["can't be blank"],"collector_number":["can't be blank"],"catalog_print_id":["must reference a catalog print for Magic entries"]}""", "mtg|Pika|nil|nil|3|foil|damaged|n|nil" },
        { "update magic with no field", "{}", "magic", "ok", "{}", $"mtg|Bolt|LEA|161|2|nonfoil|near_mint|nil|{PrintId}" },
        { "update magic print null", """{"catalog_print_id":null}""", "magic", "missing", """{"catalog_print_id":["must reference a catalog print for Magic entries"]}""", "mtg|Bolt|LEA|161|2|nonfoil|near_mint|nil|nil" },
        { "update magic game keeps mtg", """{"game":"pokemon"}""", "magic", "ok", "{}", $"mtg|Bolt|LEA|161|2|nonfoil|near_mint|nil|{PrintId}" },
        { "update magic finish not advertised", """{"finish":"foil"}""", "magic", "ok", """{"finish":["is not available for the selected print"]}""", $"mtg|Bolt|LEA|161|2|foil|near_mint|nil|{PrintId}" },
        { "update magic finish to unknown", """{"finish":"unknown"}""", "magic", "ok", """{"finish":["must be selected for collection entries"]}""", $"mtg|Bolt|LEA|161|2|unknown|near_mint|nil|{PrintId}" },
        { "update unknown finish stays unknown", """{"finish":"unknown"}""", "unknown", "ok", "{}", $"mtg|Bolt|LEA|161|2|unknown|near_mint|nil|{PrintId}" },
        { "update unknown finish with no field", "{}", "unknown", "ok", "{}", $"mtg|Bolt|LEA|161|2|unknown|near_mint|nil|{PrintId}" },
        { "update unlinked magic", "{}", "unlinked", "missing", """{"catalog_print_id":["must reference a catalog print for Magic entries"]}""", "mtg|Bolt|LEA|161|2|nonfoil|near_mint|nil|nil" },

        // A field counts as changed by its raw value; only a change is normalized, and a
        // normalized value equal to the stored one is dropped.
        { "unnormalized set code restated stays as stored", """{"set_code":"neo"}""", "unnormalized", "missing", "{}", "other| Pika |neo| 5 |1|foil|near_mint| n |nil" },
        { "unnormalized set code padded is a normalized change", """{"set_code":" neo"}""", "unnormalized", "missing", "{}", "other| Pika |NEO| 5 |1|foil|near_mint| n |nil" },
        { "unnormalized set code upcased is a change", """{"set_code":"NEO"}""", "unnormalized", "missing", "{}", "other| Pika |NEO| 5 |1|foil|near_mint| n |nil" },
        { "unnormalized padded text restated stays as stored", """{"name":" Pika ","collector_number":" 5 ","notes":" n "}""", "unnormalized", "missing", "{}", "other| Pika |neo| 5 |1|foil|near_mint| n |nil" },
        { "unnormalized text differing by whitespace is trimmed", """{"name":"Pika ","collector_number":"5","notes":"  n "}""", "unnormalized", "missing", "{}", "other|Pika|neo|5|1|foil|near_mint|n|nil" },
        { "padded restatement normalizes back to the stored value", """{"name":" Pika ","notes":" n"}""", "pokemon", "missing", "{}", "pokemon|Pika|nil|nil|3|foil|damaged|n|nil" }
    };

    [Theory]
    [MemberData(nameof(ChangesetCases))]
    public void ChangesetProducesTheExpectedErrorsAndFields(string label, string card, string current, string printResult, string errors, string fields)
    {
        var result = Apply(card, current, printResult);

        Assert.True(ErrorsEqual(errors, result.Errors), $"{label}: {JsonSerializer.Serialize(result.Errors)}");
        Assert.Equal(fields, Describe(result.Fields));
    }

    [Fact]
    public void PrintIdAcceptsEitherCase()
    {
        var result = Apply($$"""{"catalog_print_id":"{{PrintId.ToUpperInvariant()}}","quantity":1,"finish":"nonfoil"}""", "new", "ok");

        Assert.True(result.IsValid);
        Assert.Equal(Guid.Parse(PrintId), result.Fields.CatalogPrintId);
    }

    /// <summary>
    /// A malformed print reference is <c>is invalid</c>; the value counts as present, so the
    /// Magic print requirement is not added.
    /// </summary>
    [Theory]
    [InlineData("\"nope\"")]
    [InlineData("\"22222222222222222222222222222222\"")]
    [InlineData("\"{22222222-2222-2222-2222-222222222222}\"")]
    [InlineData("5")]
    [InlineData("true")]
    [InlineData("[]")]
    public void MalformedPrintIdIsInvalid(string value)
    {
        var parameters = Cast($$"""{"catalog_print_id":{{value}},"quantity":1,"finish":"nonfoil"}""");

        Assert.Equal(CollectionPrintRequestKind.Malformed, CollectionChangesetProductRule.RequestedPrint(parameters, CollectionCardFields.New).Kind);
        var result = CollectionChangesetProductRule.Apply(CollectionCardFields.New, true, parameters, CollectionPrintResolution.Malformed);
        Assert.True(ErrorsEqual(
            """{"name":["can't be blank"],"set_code":["can't be blank"],"collector_number":["can't be blank"],"catalog_print_id":["is invalid"]}""",
            result.Errors));
    }

    [Fact]
    public void MalformedPrintIdOnUpdateIsInvalid()
    {
        var parameters = Cast("""{"catalog_print_id":"nope"}""");

        var result = CollectionChangesetProductRule.Apply(Magic, false, parameters, CollectionPrintResolution.Malformed);

        Assert.True(ErrorsEqual("""{"catalog_print_id":["is invalid"]}""", result.Errors));
    }

    [Fact]
    public void RequestedPrintFallsBackToTheExistingGroupOnlyWhenTheMemberIsAbsent()
    {
        Assert.Equal(
            new CollectionPrintRequest(CollectionPrintRequestKind.Lookup, Guid.Parse(PrintId)),
            CollectionChangesetProductRule.RequestedPrint(Cast("{}"), Magic));
        Assert.Equal(CollectionPrintRequest.None, CollectionChangesetProductRule.RequestedPrint(Cast("""{"catalog_print_id":null}"""), Magic));
        Assert.Equal(CollectionPrintRequest.None, CollectionChangesetProductRule.RequestedPrint(Cast("""{"catalog_print_id":"  "}"""), Magic));
        Assert.Equal(CollectionPrintRequest.None, CollectionChangesetProductRule.RequestedPrint(Cast("{}"), Pokemon));
    }

    [Fact]
    public void DuplicateMembersTakeTheLastValue()
    {
        var result = Apply("""{"game":"pokemon","name":"First","name":"Last","quantity":1,"finish":"foil"}""", "new", "missing");

        Assert.Equal("Last", result.Fields.Name);
    }

    // Input bounds.

    [Fact]
    public void QuantityAboveTheBoundIsRefused()
    {
        Assert.True(ErrorsEqual("{}", Apply("""{"game":"pokemon","name":"X","quantity":5000,"finish":"foil"}""", "new", "missing").Errors));
        Assert.True(ErrorsEqual(
            """{"quantity":["must be less than or equal to 5000"]}""",
            Apply("""{"game":"pokemon","name":"X","quantity":5001,"finish":"foil"}""", "new", "missing").Errors));
        Assert.True(ErrorsEqual(
            """{"quantity":["must be less than or equal to 5000"]}""",
            Apply("""{"game":"pokemon","name":"X","quantity":99999999999999999999999,"finish":"foil"}""", "new", "missing").Errors));
    }

    /// <summary>An existing group above the bound can still be edited without restating its quantity.</summary>
    [Fact]
    public void AnUnchangedQuantityAboveTheBoundIsNotRechecked()
    {
        var large = Pokemon with { Quantity = 6000 };

        var result = CollectionChangesetProductRule.Apply(large, false, Cast("""{"notes":"x","quantity":6000}"""), CollectionPrintResolution.None);

        Assert.True(result.IsValid);
    }

    [Fact]
    public void TextLengthCountsCodePoints()
    {
        var fits = new string('a', 254) + "\U0001F600";
        var over = new string('a', 255) + "\U0001F600";

        Assert.True(Apply(Card("name", fits), "new", "missing").IsValid);
        Assert.True(ErrorsEqual("""{"name":["should be at most 255 character(s)"]}""", Apply(Card("name", over), "new", "missing").Errors));
        Assert.True(ErrorsEqual("""{"notes":["should be at most 255 character(s)"]}""", Apply(Card("notes", new string('n', 256)), "new", "missing").Errors));
    }

    [Theory]
    [InlineData("name")]
    [InlineData("notes")]
    public void UnstorableTextIsInvalid(string field)
    {
        Assert.True(ErrorsEqual($$"""{"{{field}}":["is invalid"]}""", Apply(Card(field, "a\u0000b"), "new", "missing").Errors));
        var loneSurrogate = $$"""{"game":"pokemon","name":"X","quantity":1,"finish":"foil","{{field}}":"a\ud800b"}""";
        Assert.True(ErrorsEqual($$"""{"{{field}}":["is invalid"]}""", Apply(loneSurrogate, "new", "missing").Errors));
    }

    // Finish availability.

    [Theory]
    [InlineData("nonfoil", true, false, false, true)]
    [InlineData("foil", true, false, false, false)]
    [InlineData("etched", false, false, true, true)]
    [InlineData("foil", false, false, false, true)]
    [InlineData("etched", false, false, false, true)]
    [InlineData("unknown", true, false, false, true)]
    public void FinishAvailability(string finish, bool nonfoil, bool foil, bool etched, bool available)
    {
        Assert.Equal(available, CollectionFinishProductRule.IsAvailable(finish, nonfoil, foil, etched));
    }

    [Fact]
    public void SelectableFinishesAndDefault()
    {
        Assert.Equal(["nonfoil", "foil", "etched"], CollectionFinishProductRule.SelectableFinishes(false, false, false));
        Assert.Equal(["foil", "etched"], CollectionFinishProductRule.SelectableFinishes(false, true, true));
        Assert.Equal("foil", CollectionFinishProductRule.DefaultFinish(false, true, true));
        Assert.Equal("nonfoil", CollectionFinishProductRule.DefaultFinish(false, false, false));
    }

    // Valuation.

    [Fact]
    public void EstimateKeepsTheDecimalScale()
    {
        var print = Prices(1.50m, null, null);

        var valuation = CollectionValuationProductRule.Value(3, "nonfoil", "mint", print);

        Assert.Equal(CollectionValuationStatuses.Priced, valuation.Status);
        Assert.Equal(1.50m, valuation.UnitPriceUsd);
        Assert.Equal("4.9500", valuation.EstimatedValueUsd!.Value.ToString(System.Globalization.CultureInfo.InvariantCulture));
    }

    [Theory]
    [InlineData("nonfoil", "1.00")]
    [InlineData("foil", "2.00")]
    [InlineData("etched", "3.00")]
    public void BasePriceUsesTheFinishPrice(string finish, string expected)
    {
        Assert.Equal(decimal.Parse(expected, System.Globalization.CultureInfo.InvariantCulture), CollectionValuationProductRule.BasePriceUsd(Prices(1.00m, 2.00m, 3.00m), finish));
    }

    [Fact]
    public void BasePriceFallsBack()
    {
        Assert.Equal(1.00m, CollectionValuationProductRule.BasePriceUsd(Prices(1.00m, null, null), "foil"));
        Assert.Equal(2.00m, CollectionValuationProductRule.BasePriceUsd(Prices(1.00m, 2.00m, null), "etched"));
        Assert.Equal(1.00m, CollectionValuationProductRule.BasePriceUsd(Prices(1.00m, null, null), "etched"));
        Assert.Null(CollectionValuationProductRule.BasePriceUsd(Prices(null, 2.00m, null), "nonfoil"));
        Assert.Null(CollectionValuationProductRule.BasePriceUsd(Prices(1.00m, 2.00m, 3.00m), "unknown"));
    }

    [Theory]
    [InlineData("mint", "1.10")]
    [InlineData("near_mint", "1.00")]
    [InlineData("light_played", "0.85")]
    [InlineData("moderately_played", "0.70")]
    [InlineData("heavily_played", "0.50")]
    [InlineData("damaged", "0.30")]
    public void ConditionMultipliers(string condition, string multiplier)
    {
        Assert.Equal(multiplier, CollectionValuationProductRule.ConditionMultiplier(condition)!.Value.ToString(System.Globalization.CultureInfo.InvariantCulture));
    }

    [Fact]
    public void ValuationStatuses()
    {
        Assert.Equal(CollectionValuation.MissingPrice, CollectionValuationProductRule.Value(1, "nonfoil", "mint", null));
        Assert.Equal(CollectionValuation.MissingPrice, CollectionValuationProductRule.Value(1, "unknown", "mint", null));
        Assert.Equal(CollectionValuation.MissingFinish, CollectionValuationProductRule.Value(1, "unknown", "mint", Prices(1m, null, null)));
        Assert.Equal(CollectionValuation.MissingPrice, CollectionValuationProductRule.Value(1, "nonfoil", "mint", Prices(null, null, null)));
        // A condition with no multiplier, which only a stored row the writes never produce can carry.
        Assert.Equal(CollectionValuation.MissingPrice, CollectionValuationProductRule.Value(1, "nonfoil", "unlisted", Prices(1m, null, null)));
    }

    /// <summary>
    /// Every condition the changeset accepts has a configured multiplier, so a written group
    /// never reaches the no-multiplier branch. A condition added without one fails here first.
    /// </summary>
    [Fact]
    public void EveryAcceptedConditionHasAMultiplier()
    {
        Assert.All(CollectionTokens.Conditions, static condition => Assert.NotNull(CollectionValuationProductRule.ConditionMultiplier(condition)));
    }

    [Fact]
    public void AggregatesSumPricedEstimatesFromZero()
    {
        var aggregates = CollectionAggregatesProductRule.Aggregate(
        [
            (2, new CollectionValuation(CollectionValuationStatuses.Priced, 1.00m, 2.00m)),
            (3, CollectionValuation.MissingFinish),
            (1, CollectionValuation.MissingPrice),
            (4, new CollectionValuation(CollectionValuationStatuses.Priced, 0.25m, 1.1000m))
        ]);

        Assert.Equal(3.1000m, aggregates.TotalValueUsd);
        Assert.Equal(10, aggregates.TotalCopies);
        Assert.Equal(4, aggregates.UniqueCards);
        Assert.Equal(2, aggregates.PricedGroups);
        Assert.Equal(1, aggregates.MissingFinishGroups);
        Assert.Equal(1, aggregates.MissingPriceGroups);
        Assert.Equal(0m, CollectionAggregatesProductRule.Aggregate([]).TotalValueUsd);
    }

    // Different cards.

    private static readonly Guid BoltOracle = Guid.Parse("44444444-4444-4444-4444-444444444444");

    private static readonly Guid CounterspellOracle = Guid.Parse("55555555-5555-5555-5555-555555555555");

    /// <summary>
    /// Every group of a known print counts under its Oracle card, so two prints of one card, and
    /// two groups of one print, are one card. The print's name plays no part.
    /// </summary>
    [Fact]
    public void DifferentCardsCountAnOracleCardOnce()
    {
        Assert.Equal(1, CollectionDifferentCardsProductRule.Count([(BoltOracle, "mtg", "Lightning Bolt"), (BoltOracle, "mtg", "Blitzschlag")]));
        Assert.Equal(1, CollectionDifferentCardsProductRule.Count([(BoltOracle, "mtg", "Lightning Bolt"), (BoltOracle, "mtg", "Lightning Bolt")]));
        Assert.Equal(2, CollectionDifferentCardsProductRule.Count([(BoltOracle, "mtg", "Lightning Bolt"), (CounterspellOracle, "mtg", "Lightning Bolt")]));
    }

    /// <summary>A group with no known print counts per game and name, the name lower-cased by the invariant culture.</summary>
    [Fact]
    public void DifferentCardsCountAPrintlessCardPerGameAndName()
    {
        Assert.Equal(1, CollectionDifferentCardsProductRule.Count([(null, "pokemon", "Abra"), (null, "pokemon", "abra"), (null, "pokemon", "ABRA")]));
        Assert.Equal(2, CollectionDifferentCardsProductRule.Count([(null, "pokemon", "Abra"), (null, "pokemon", "Kadabra")]));
        Assert.Equal(2, CollectionDifferentCardsProductRule.Count([(null, "pokemon", "Abra"), (null, "other", "Abra")]));
        Assert.Equal(2, CollectionDifferentCardsProductRule.Count([(null, "other", "KILIÇ"), (null, "other", "kılıç")]));
    }

    [Fact]
    public void DifferentCardsOfNoGroupsAreZero()
    {
        Assert.Equal(0, CollectionDifferentCardsProductRule.Count([]));
    }

    // Value order.

    [Fact]
    public void ValueOrderPutsUnpricedLastAndIsStable()
    {
        CollectionOrderKey[] groups =
        [
            Key(null, "a"),
            Key(1.00m, "b"),
            Key(5.00m, "c"),
            Key(1.00m, "a"),
            Key(null, "a", notes: "z")
        ];

        var ordered = CollectionOrderingProductRule.OrderByValueDescending(groups, static key => key);

        Assert.Equal(
            ["c", "a", "b", "a:z", "a"],
            ordered.Select(static key => key.Notes is null ? key.Name : key.Name + ":" + key.Notes));
    }

    /// <summary>Equal decimal values with different scales tie, and the identity key decides.</summary>
    [Fact]
    public void ValueOrderComparesDecimalValueNotScale()
    {
        var ordered = CollectionOrderingProductRule.OrderByValueDescending([Key(1.0m, "b"), Key(1.00m, "a")], static key => key);

        Assert.Equal(["a", "b"], ordered.Select(static key => key.Name));
    }

    [Fact]
    public void IdentityKeyDowncasesNameAndNotesAndPutsPresentNotesFirst()
    {
        Assert.True(CollectionOrderingProductRule.CompareIdentity(Key(null, "apple"), Key(null, "Banana")) < 0);
        Assert.True(CollectionOrderingProductRule.CompareIdentity(Key(null, "x", notes: "B"), Key(null, "x", notes: "a")) > 0);
        Assert.True(CollectionOrderingProductRule.CompareIdentity(Key(null, "x", notes: "zzz"), Key(null, "x")) < 0);
        Assert.True(CollectionOrderingProductRule.CompareIdentity(Key(null, "x", setCode: null), Key(null, "x", setCode: "A")) < 0);
    }

    /// <summary>UTF-8 byte order puts U+FF5E before U+1F600; UTF-16 ordinal order would not.</summary>
    [Fact]
    public void IdentityKeyComparesUtf8Bytes()
    {
        Assert.True(CollectionOrderingProductRule.CompareIdentity(Key(null, "\uFF5E"), Key(null, "\U0001F600")) < 0);
        Assert.True(string.CompareOrdinal("\uFF5E", "\U0001F600") > 0);
    }

    // Representative and resizing.

    [Fact]
    public void ResizeKeepsTheAddressedCopyAndTheOldestOthers()
    {
        var copies = Copies(5);

        var plan = CollectionResizingProductRule.Plan(copies, copies[3].Id, 3);

        Assert.Equal([copies[0].Id, copies[1].Id, copies[3].Id], plan.Keep);
        Assert.Equal([copies[2].Id, copies[4].Id], plan.Drop);
        Assert.Equal(0, plan.AdditionalCount);
    }

    [Fact]
    public void ResizeToOneKeepsOnlyTheAddressedCopy()
    {
        var copies = Copies(3);

        var plan = CollectionResizingProductRule.Plan(copies, copies[2].Id, 1);

        Assert.Equal([copies[2].Id], plan.Keep);
        Assert.Equal([copies[0].Id, copies[1].Id], plan.Drop);
    }

    [Fact]
    public void ResizeUpAddsCopies()
    {
        var copies = Copies(2);

        var plan = CollectionResizingProductRule.Plan(copies, copies[1].Id, 5);

        Assert.Equal([copies[0].Id, copies[1].Id], plan.Keep);
        Assert.Empty(plan.Drop);
        Assert.Equal(3, plan.AdditionalCount);
    }

    /// <summary>
    /// Insertion order is chronological, with the id as the tie-break, so 31 January comes
    /// before 1 February even though a field-by-field comparison (day first) would invert them.
    /// </summary>
    [Fact]
    public void ResizeOrderIsChronological()
    {
        var january = new CollectionCopy(Guid.Parse("ffffffff-0000-0000-0000-000000000000"), new DateTime(2026, 1, 31, 0, 0, 0));
        var february = new CollectionCopy(Guid.Parse("00000000-0000-0000-0000-000000000001"), new DateTime(2026, 2, 1, 0, 0, 0));
        var tie = new CollectionCopy(Guid.Parse("00000000-0000-0000-0000-000000000002"), new DateTime(2026, 2, 1, 0, 0, 0));

        Assert.Equal([january, february, tie], CollectionResizingProductRule.Order([tie, february, january]));
    }

    [Fact]
    public void LowestIdUsesLowercaseText()
    {
        Assert.Equal(
            Guid.Parse("0a000000-0000-0000-0000-000000000000"),
            CollectionResizingProductRule.Lowest([Guid.Parse("a0000000-0000-0000-0000-000000000000"), Guid.Parse("0a000000-0000-0000-0000-000000000000")]));
    }

    private static CollectionChangesetResult Apply(string card, string current, string printResult)
    {
        var parameters = Cast(card);
        var fields = current switch
        {
            "new" => CollectionCardFields.New,
            "pokemon" => Pokemon,
            "magic" => Magic,
            "unknown" => MagicUnknownFinish,
            "unlinked" => MagicUnlinked,
            "unnormalized" => UnnormalizedOther,
            _ => throw new ArgumentOutOfRangeException(nameof(current))
        };
        var request = CollectionChangesetProductRule.RequestedPrint(parameters, fields);
        var resolution = request.Kind switch
        {
            CollectionPrintRequestKind.None => CollectionPrintResolution.None,
            CollectionPrintRequestKind.Malformed => CollectionPrintResolution.Malformed,
            _ => printResult switch
            {
                "ok" => CollectionPrintResolution.Found(NonfoilOnly),
                "none" => CollectionPrintResolution.Found(NoneAdvertised),
                "notfound" => CollectionPrintResolution.NotFound,
                _ => throw new InvalidOperationException("A lookup case needs a print result.")
            }
        };

        return CollectionChangesetProductRule.Apply(fields, current == "new", parameters, resolution);
    }

    private static CollectionCardParams Cast(string card)
    {
        using var document = JsonDocument.Parse(card);
        return CollectionCastingProductRule.Cast(document.RootElement.Clone());
    }

    private static string Card(string field, string value) =>
        JsonSerializer.Serialize(new Dictionary<string, object>
        {
            ["game"] = "pokemon",
            ["name"] = "X",
            ["quantity"] = 1,
            ["finish"] = "foil",
            [field] = value
        });

    private static bool ErrorsEqual(string expected, IReadOnlyDictionary<string, IReadOnlyList<string>> actual)
    {
        var parsed = JsonSerializer.Deserialize<Dictionary<string, List<string>>>(expected)!;
        return parsed.Count == actual.Count &&
               parsed.All(pair => actual.TryGetValue(pair.Key, out var messages) && messages.SequenceEqual(pair.Value));
    }

    private static string Describe(CollectionCardFields fields) =>
        string.Join(
            '|',
            fields.Game ?? "nil",
            fields.Name ?? "nil",
            fields.SetCode ?? "nil",
            fields.CollectorNumber ?? "nil",
            fields.Quantity?.ToString(System.Globalization.CultureInfo.InvariantCulture) ?? "nil",
            fields.Finish ?? "nil",
            fields.Condition ?? "nil",
            fields.Notes ?? "nil",
            fields.CatalogPrintId?.ToString() ?? "nil");

    private static CatalogPrintValuationInputs Prices(decimal? usd, decimal? foil, decimal? etched) =>
        new(Guid.NewGuid(), usd, foil, etched, true, true, true, Guid.NewGuid(), "Set");

    private static CollectionOrderKey Key(decimal? value, string name, string? setCode = "S", string? notes = null) =>
        new(value, name, setCode, "1", "nonfoil", "near_mint", notes);

    private static CollectionCopy[] Copies(int count) =>
    [
        .. Enumerable.Range(0, count).Select(index => new CollectionCopy(
            Guid.Parse($"{index + 1:x8}-0000-0000-0000-000000000000"),
            new DateTime(2026, 1, 1, 0, 0, index)))
    ];
}
