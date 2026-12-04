using Xunit.Sdk;

namespace Grimoire.Server.IntegrationTests.Harness;

public sealed class LongestFirstCollectionOrdererTests
{
    [Theory]
    [InlineData("accounts-postgresql", "accounts-postgresql")]
    [InlineData(
        "Test collection for Grimoire.Server.IntegrationTests.Decks.Http.DeckTransportContractTests (id: 0123456789abcdef)",
        "Grimoire.Server.IntegrationTests.Decks.Http.DeckTransportContractTests")]
    [InlineData(
        "Test collection for Grimoire.Server.IntegrationTests.Http.SpaHostingTests",
        "Grimoire.Server.IntegrationTests.Http.SpaHostingTests")]
    public void KeyNamesAFixtureCollectionByItsNameAndAClassCollectionByItsClass(
        string displayName,
        string expected)
    {
        Assert.Equal(expected, LongestFirstCollectionOrderer.Key(displayName));
    }

    [Fact]
    public void WeightedCollectionsComeFirstLargestFirstThenTheRestInOrdinalOrder()
    {
        var orderer = new LongestFirstCollectionOrderer(new Dictionary<string, int>(StringComparer.Ordinal)
        {
            ["accounts-postgresql"] = 460,
            ["operations-postgresql"] = 420,
            ["Grimoire.Server.IntegrationTests.Decks.Http.DeckTransportContractTests"] = 270,
        });
        var collections = Collections(
            "b-unweighted",
            "operations-postgresql",
            "Test collection for Grimoire.Server.IntegrationTests.Decks.Http.DeckTransportContractTests (id: 00ff)",
            "B-unweighted",
            "accounts-postgresql",
            "a-unweighted");

        var ordered = orderer.OrderTestCollections(collections).Select(collection => collection.TestCollectionDisplayName);

        Assert.Equal(
            [
                "accounts-postgresql",
                "operations-postgresql",
                "Test collection for Grimoire.Server.IntegrationTests.Decks.Http.DeckTransportContractTests (id: 00ff)",
                "B-unweighted",
                "a-unweighted",
                "b-unweighted",
            ],
            ordered);
    }

    [Fact]
    public void TheSameCollectionsGiveTheSameOrderWhateverOrderTheyArriveIn()
    {
        var orderer = new LongestFirstCollectionOrderer(new Dictionary<string, int>(StringComparer.Ordinal)
        {
            ["accounts-postgresql"] = 100,
            ["decks-persistence-postgresql"] = 100,
        });
        string[] names = ["z-unweighted", "decks-persistence-postgresql", "a-unweighted", "accounts-postgresql"];

        var forward = orderer.OrderTestCollections(Collections(names)).Select(collection => collection.TestCollectionDisplayName);
        var reverse = orderer.OrderTestCollections(Collections([.. names.Reverse()])).Select(collection => collection.TestCollectionDisplayName);

        Assert.Equal(["accounts-postgresql", "decks-persistence-postgresql", "a-unweighted", "z-unweighted"], forward);
        Assert.Equal(forward, reverse);
    }

    [Fact]
    public void TheSeededTableHoldsOnlyPositiveWeightsInMultiplesOfFive()
    {
        Assert.NotEmpty(CollectionWeights.Seconds);
        Assert.All(CollectionWeights.Seconds, weight =>
        {
            Assert.True(weight.Value > 0 && weight.Value % 5 == 0, $"{weight.Key} has weight {weight.Value}");
            Assert.Equal(weight.Key, LongestFirstCollectionOrderer.Key(weight.Key));
        });
    }

    private static List<FakeTestCollection> Collections(params string[] displayNames) =>
        [.. displayNames.Select(name => new FakeTestCollection(name))];

    private sealed class FakeTestCollection(string displayName) : ITestCollection
    {
        public ITestAssembly TestAssembly => throw new NotSupportedException();

        public string? TestCollectionClassName => null;

        public string TestCollectionDisplayName { get; } = displayName;

        public IReadOnlyDictionary<string, IReadOnlyCollection<string>> Traits { get; } =
            new Dictionary<string, IReadOnlyCollection<string>>();

        public string UniqueID => TestCollectionDisplayName;
    }
}
