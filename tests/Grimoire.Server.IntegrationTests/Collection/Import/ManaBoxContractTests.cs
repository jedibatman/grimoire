using System.Reflection;
using System.Text.Json.Nodes;
using Grimoire.Server.Features.Catalog.Internal.DeckSupport;
using Grimoire.Server.Features.Collection.Internal.Import;

namespace Grimoire.Server.IntegrationTests.Collection.Import;

/// <summary>
/// The shared ManaBox fixtures against the web's code: its messages, its codes, and its
/// resolution keys. The previews are checked in <see cref="CollectionImportFixturePostgreSqlTests"/>.
/// No database.
/// </summary>
public sealed class ManaBoxContractTests
{
    /// <summary>Every issue code the import declares.</summary>
    private static readonly string[] Codes =
    [
        .. typeof(CollectionImportIssues)
            .GetFields(BindingFlags.Public | BindingFlags.Static)
            .Where(static field => field.IsLiteral)
            .Select(static field => (string)field.GetRawConstantValue()!)
            .Order(StringComparer.Ordinal)
    ];

    [Fact]
    public void TheMessagesAreTheWebs()
    {
        Assert.Equal(
            Codes.Select(static code => $"{code}: {CollectionImportIssues.FileError(code).Message}"),
            ManaBoxContractFixtures.Messages.OrderBy(static entry => entry.Key, StringComparer.Ordinal).Select(static entry => $"{entry.Key}: {entry.Value}"));
    }

    [Fact]
    public void EveryFileACaseNamesExists()
    {
        var cases = ManaBoxContractFixtures.Cases;

        Assert.NotEmpty(cases);
        Assert.Equal(cases.Count, cases.Select(static item => item.Name).Distinct().Count());
        Assert.All(cases, static item => Assert.NotEmpty(item.FileBytes()));
        Assert.All(
            cases.Select(static item => item.Catalog).Where(static catalog => catalog != ManaBoxContractFixtures.NoCatalog),
            static catalog => Assert.True(File.Exists(ManaBoxContractFixtures.PathOf(catalog)), catalog));
    }

    [Fact]
    public void EveryCodeInTheCasesIsKnown()
    {
        var cases = ManaBoxContractFixtures.Cases;
        var unrecorded = cases.Where(static item => item.Expect is null).Select(static item => item.Name).ToList();
        Assert.True(
            unrecorded.Count == 0,
            $"cases.json has no expect for {string.Join(", ", unrecorded)}: record it with {ManaBoxContractFixtures.WriteVariable}=1 and {nameof(CollectionImportFixturePostgreSqlTests)}, then run this class.");

        var used = cases
            .SelectMany(static item => item.Expect!["issues"]!.AsArray()
                .Select(static issue => issue!["code"])
                .Append(item.Expect["fileIssue"]))
            .OfType<JsonNode>()
            .Select(static code => code.GetValue<string>())
            .Distinct()
            .Order(StringComparer.Ordinal);

        // Every declared code has a case, so none is unknown and none is untested.
        Assert.Equal(Codes, used);
    }

    /// <summary>A recording run writes the keys from <see cref="DeckImportKeys"/> first.</summary>
    [Fact]
    public void EveryKeyVectorIsTheWebsKey()
    {
        if (ManaBoxContractFixtures.Writing)
        {
            ManaBoxContractFixtures.WriteKeys(KeyOf);
        }

        var vectors = ManaBoxContractFixtures.KeyVectors;

        Assert.NotEmpty(vectors);
        Assert.Equal(vectors.Select(static vector => vector with { Key = KeyOf(vector) }), vectors);
    }

    private static string KeyOf(ManaBoxKeyVector vector) => vector.Rule switch
    {
        "name" => DeckImportKeys.Name(vector.Input),
        "set_code" => DeckImportKeys.SetCode(vector.Input),
        "collector_number" => DeckImportKeys.CollectorNumber(vector.Input),
        _ => throw new InvalidOperationException($"Unknown key rule {vector.Rule}.")
    };
}
