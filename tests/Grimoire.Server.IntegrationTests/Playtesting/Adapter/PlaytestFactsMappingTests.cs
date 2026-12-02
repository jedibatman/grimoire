using System.Collections.Immutable;
using System.Reflection;
using Grimoire.GameRules.Snapshots;
using Grimoire.Server.Features.Catalog.Contracts;
using Grimoire.Server.Features.Catalog.Internal.RulesSupport;
using Grimoire.Server.Features.Decks.Internal.Validation;
using Grimoire.Server.Features.Playtesting.Internal.Adapter;
using static Grimoire.Server.IntegrationTests.Playtesting.Adapter.PlaytestTableFixture;

namespace Grimoire.Server.IntegrationTests.Playtesting.Adapter;

/// <summary>
/// <see cref="IPlaytestAdapter.MapFacts"/> sets every library member from the Catalog record and
/// agrees with the Decks mapping and Catalog's own rules support mapping, which cannot reference
/// either feature. The completeness test fails when the library record gains a
/// member the mapping leaves unset.
/// </summary>
public sealed class PlaytestFactsMappingTests
{
    private const BindingFlags Members = BindingFlags.Public | BindingFlags.Instance;

    private readonly PlaytestAdapter adapter = NewAdapter();

    [Theory]
    [InlineData(typeof(CatalogCardFacts), typeof(DeckCatalogCardFacts))]
    [InlineData(typeof(CatalogCardFace), typeof(DeckCatalogCardFace))]
    public void LibraryAndCatalogRecordsHaveTheSameMembers(Type library, Type catalog) =>
        Assert.Equal(
            library.GetProperties(Members).Select(static property => property.Name).Order(StringComparer.Ordinal),
            catalog.GetProperties(Members).Select(static property => property.Name).Order(StringComparer.Ordinal));

    [Fact]
    public void MappingSetsEveryLibraryMemberFromItsSource()
    {
        var source = Populated<DeckCatalogCardFacts>();

        var mapped = adapter.MapFacts(source);

        foreach (var property in typeof(CatalogCardFacts).GetProperties(Members))
        {
            var sourceProperty = typeof(DeckCatalogCardFacts).GetProperty(property.Name, Members);
            Assert.True(sourceProperty is not null, $"{property.Name} has no Catalog source member.");
            var actual = property.GetValue(mapped);
            Assert.True(actual is not null, $"{property.Name} was left unset.");
            Assert.Equal(Render(sourceProperty.GetValue(source)), Render(actual));
        }

        Assert.Equal(Render(mapped), Render(RulesSupportFacts.From(source)));

        var face = Assert.Single(mapped.CardFaces!.Value, static face => face.Name == "Name-value");
        foreach (var property in typeof(CatalogCardFace).GetProperties(Members))
        {
            Assert.True(property.GetValue(face) is not null, $"face {property.Name} was left unset.");
        }
    }

    [Fact]
    public void AbsentMembersStayAbsent()
    {
        var mapped = adapter.MapFacts(new DeckCatalogCardFacts { OracleCardId = "a", Name = "b" });

        Assert.Equal(new CatalogCardFacts { OracleCardId = "a", Name = "b" }, mapped);
        Assert.Equal(Render(mapped), Render(RulesSupportFacts.From(new DeckCatalogCardFacts { OracleCardId = "a", Name = "b" })));
    }

    [Fact]
    public void MappingEqualsTheDecksMappingForFixtureFacts()
    {
        var modal = Populated<DeckCatalogCardFacts>() with { Name = "Modal Card" };
        DeckCatalogCardFacts[] fixtures =
        [
            Commander, Island, SolRing, SideboardOnly, MaybeOnly, modal,
            new DeckCatalogCardFacts { OracleCardId = IdOf("Bare").ToString("D"), Name = "Bare" },
            Island with { CardFaces = ImmutableArray<DeckCatalogCardFace>.Empty, Legalities = ImmutableSortedDictionary<string, string>.Empty },
        ];

        foreach (var facts in fixtures)
        {
            var mine = adapter.MapFacts(facts);
            var decks = DeckCatalogCardFactsMapping.ToCatalogCardFacts(facts);

            Assert.Equal(Render(decks), Render(mine));
            Assert.Equal(Render(decks), Render(RulesSupportFacts.From(facts)));
            Assert.Equal(Render(CardSnapshotNormalizer.Normalize(decks)), Render(CardSnapshotNormalizer.Normalize(mine)));
        }
    }

    /// <summary>An instance with every public member set to a distinct, non-default value.</summary>
    private static T Populated<T>()
    {
        // Activator, not new(): the facts record has required members, which reflection sets below.
        var instance = Activator.CreateInstance<T>();
        foreach (var property in typeof(T).GetProperties(Members))
        {
            property.SetValue(instance, Sample(property.PropertyType, property.Name));
        }

        return instance;
    }

    private static object Sample(Type type, string name) => type switch
    {
        _ when type == typeof(string) => $"{name}-value",
        _ when type == typeof(decimal?) => 7.5m,
        _ when type == typeof(ImmutableArray<string>?) => ImmutableArray.Create($"{name}-first", $"{name}-second"),
        _ when type == typeof(ImmutableSortedDictionary<string, string>) =>
            ImmutableSortedDictionary.CreateRange(StringComparer.Ordinal, [KeyValuePair.Create($"{name}-format", "legal")]),
        _ when type == typeof(ImmutableArray<DeckCatalogCardFace>?) =>
            ImmutableArray.Create(Populated<DeckCatalogCardFace>(), new DeckCatalogCardFace { Name = "second face" }),
        _ => throw new InvalidOperationException($"No sample value for {name} of type {type}; add one so the mapping test covers it."),
    };
}
