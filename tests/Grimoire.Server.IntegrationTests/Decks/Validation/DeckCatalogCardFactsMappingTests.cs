using System.Collections;
using System.Collections.Immutable;
using System.Reflection;
using Grimoire.GameRules.Snapshots;
using Grimoire.Server.Features.Catalog.Contracts;
using Grimoire.Server.Features.Decks.Internal.Validation;
using static Grimoire.Server.IntegrationTests.Decks.Validation.TestCards;

namespace Grimoire.Server.IntegrationTests.Decks.Validation;

/// <summary>
/// The Catalog card facts for decks map onto the rules library's card facts member for member.
/// These tests fail when the library record gains a member the Catalog record does not supply,
/// or one the mapping leaves unset.
/// </summary>
public sealed class DeckCatalogCardFactsMappingTests
{
    private const BindingFlags Members = BindingFlags.Public | BindingFlags.Instance;

    /// <summary>Library member types and the Catalog type that supplies each.</summary>
    private static readonly Dictionary<Type, Type> SuppliedTypes = new()
    {
        [typeof(ImmutableArray<CatalogCardFace>?)] = typeof(ImmutableArray<DeckCatalogCardFace>?),
    };

    [Theory]
    [InlineData(typeof(CatalogCardFacts), typeof(DeckCatalogCardFacts))]
    [InlineData(typeof(CatalogCardFace), typeof(DeckCatalogCardFace))]
    public void CatalogSuppliesEveryLibraryMember(Type library, Type catalog)
    {
        Assert.Empty(MissingMembers(library, catalog));
        Assert.Equal(
            library.GetProperties(Members).Select(static property => property.Name).Order(StringComparer.Ordinal),
            catalog.GetProperties(Members).Select(static property => property.Name).Order(StringComparer.Ordinal));
    }

    [Fact]
    public void MemberCheckReportsALibraryMemberCatalogLacks() =>
        Assert.Equal(["Rarity", "Toughness"], MissingMembers(typeof(ProbeLibraryFacts), typeof(ProbeCatalogFacts)));

    /// <summary>Library members the Catalog record lacks or supplies with another type.</summary>
    private static List<string> MissingMembers(Type library, Type catalog)
    {
        var supplied = catalog.GetProperties(Members).ToDictionary(static property => property.Name, static property => property.PropertyType);
        return
        [
            .. library.GetProperties(Members)
                .Where(property => !supplied.TryGetValue(property.Name, out var type) ||
                    type != SuppliedTypes.GetValueOrDefault(property.PropertyType, property.PropertyType))
                .Select(static property => property.Name)
                .Order(StringComparer.Ordinal),
        ];
    }

    private sealed record ProbeLibraryFacts(string Name, string? Toughness, string? Rarity);

    private sealed record ProbeCatalogFacts(string Name, decimal? Toughness);

    [Fact]
    public void MappingCopiesEveryMember()
    {
        var source = Populated<DeckCatalogCardFacts>();

        var mapped = DeckCatalogCardFactsMapping.ToCatalogCardFacts(source);

        foreach (var property in typeof(CatalogCardFacts).GetProperties(Members))
        {
            var expected = Comparable(typeof(DeckCatalogCardFacts).GetProperty(property.Name)!.GetValue(source));
            var actual = Comparable(property.GetValue(mapped));
            Assert.NotNull(actual);
            Assert.True(Equals(expected, actual), $"{property.Name}: expected {expected}, mapped {actual}");
        }
    }

    [Fact]
    public void AbsentMembersStayAbsent()
    {
        var mapped = DeckCatalogCardFactsMapping.ToCatalogCardFacts(new DeckCatalogCardFacts { OracleCardId = "a", Name = "b" });

        Assert.Equal(new CatalogCardFacts { OracleCardId = "a", Name = "b" }, mapped);
    }

    [Fact]
    public void MappedFactsValidateLikeTheLibraryFacts()
    {
        var thrasios = new DeckCatalogCardFacts
        {
            OracleCardId = IdOf("Thrasios, Triton Hero").ToString("D"),
            Name = "Thrasios, Triton Hero",
            Layout = "normal",
            OracleText = "{4}: Scry 1.\nPartner (You can have two commanders if both have partner.)",
            ColorIdentity = ["G", "U"],
            Legalities = CommanderLegal,
            Cmc = 2m,
            PayloadName = "Thrasios, Triton Hero",
            PayloadManaCost = "{G}{U}",
            PayloadTypeLine = "Legendary Creature — Merfolk Wizard",
        };
        var mapped = DeckCatalogCardFactsMapping.ToCatalogCardFacts(thrasios);
        var draft = new CommanderDeckDraft().Commander(mapped).Entry(Island, 99);

        var report = draft.Validate(TestBanlists.Snapshot());

        Assert.Empty(report.Errors);
        Assert.Equal(["U", "G"], report.Facts.CombinedColorIdentity);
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

    /// <summary>A value comparable across the two records: faces become their members' values, lists become text.</summary>
    private static object? Comparable(object? value) => value switch
    {
        null => null,
        string text => text,
        DeckCatalogCardFace or CatalogCardFace => string.Join(
            "|",
            value.GetType().GetProperties(Members).OrderBy(static property => property.Name, StringComparer.Ordinal)
                .Select(property => $"{property.Name}={property.GetValue(value)}")),
        IEnumerable items => "[" + string.Join(",", items.Cast<object?>().Select(Comparable)) + "]",
        _ => value,
    };
}
