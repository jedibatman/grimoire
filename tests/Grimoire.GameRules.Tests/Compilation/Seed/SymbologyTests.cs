using System.Text.Json;
using Grimoire.GameRules.Compilation;

namespace Grimoire.GameRules.Tests.Compilation.Seed;

/// <summary>
/// Tokenizing is lexical, so the library carries no symbol table. These checks tie it to the
/// committed symbology instead: every listed symbol is one symbol token, and every symbol token in
/// Commander-legal Oracle text is listed.
/// </summary>
public sealed class SymbologyTests
{
    private static readonly SortedSet<string> Listed = ReadSymbols();

    [Fact]
    public void EveryListedSymbolTokenizesAsOneSymbolToken()
    {
        Assert.NotEmpty(Listed);
        Assert.All(Listed, symbol =>
        {
            var face = OracleNormalizer.Normalize(symbol, []);
            var token = Assert.Single(Assert.Single(face.Lines).Tokens);
            Assert.Equal((OracleTokenClass.Symbol, symbol), (token.Class, token.Text));
        });
    }

    [Fact]
    public void EverySymbolTokenInCommanderLegalTextIsListed()
    {
        var unlisted = new SortedSet<string>(StringComparer.Ordinal);
        var malformed = new SortedSet<string>(StringComparer.Ordinal);
        foreach (var card in CatalogSeedReader.CommittedCommanderLegalCards)
        {
            foreach (var text in (card.CardFaces ?? []).Select(static face => face.OracleText).Prepend(card.OracleText))
            {
                var face = OracleNormalizer.Normalize(text, []);
                if (face.Failure is not null)
                {
                    malformed.Add(card.Name);
                }

                unlisted.UnionWith(face.Tokens.Where(static token => token.Class == OracleTokenClass.Symbol && !Listed.Contains(token.Text)).Select(static token => token.Text));
            }
        }

        Assert.True(unlisted.Count == 0, "Unlisted symbols: " + string.Join(", ", unlisted));
        Assert.True(malformed.Count == 0, "Malformed Commander-legal text: " + string.Join(", ", malformed));
    }

    private static SortedSet<string> ReadSymbols()
    {
        using var document = JsonDocument.Parse(File.ReadAllBytes(Path.Combine(CatalogSeedReader.SeedDirectory, "symbology_seed.json")));
        return new SortedSet<string>(
            document.RootElement.EnumerateArray().Select(static symbol => symbol.GetProperty("symbol").GetString()!),
            StringComparer.Ordinal);
    }
}
