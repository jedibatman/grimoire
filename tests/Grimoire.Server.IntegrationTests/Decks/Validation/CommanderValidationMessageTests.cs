using System.Reflection;
using Grimoire.Server.Features.Decks.Contracts;
using static Grimoire.Server.IntegrationTests.Decks.Validation.TestBanlists;
using static Grimoire.Server.IntegrationTests.Decks.Validation.TestCards;
using Codes = Grimoire.Server.Features.Decks.Contracts.DeckCommanderValidationCodes;

namespace Grimoire.Server.IntegrationTests.Decks.Validation;

/// <summary>Every error and warning code with the exact sentence the report shows for it.</summary>
public sealed class CommanderValidationMessageTests
{
    public static TheoryData<string, string> Messages { get; } = new()
    {
        { Codes.FormatNotCommander, "Commander validation only applies to Commander decks." },
        { Codes.CommanderMissing, "Select at least one commander." },
        { Codes.TooManyCommanders, "Commander validation currently supports up to two commanders." },
        { Codes.CommanderPairNotSupported, "Two commanders are supported only when both have the partner role and the generic Partner ability." },
        { Codes.InvalidDeckSize, "Commander decks must contain 100 playable cards including commanders." },
        { Codes.SideboardNotAllowed, "Commander validation excludes sideboard cards from the playable deck." },
        { Codes.CommanderInDeckEntries, "Commander cards must not also appear in deck entries." },
        { Codes.CommanderNotEligible, "Not A Commander is not currently recognized as commander-eligible." },
        { Codes.CommanderCatalogMissing, "Commander catalog data is missing." },
        { Codes.SingletonViolation, "Commander decks can only include one copy of nonbasic cards." },
        { Codes.CatalogSnapshotMissing, "Catalog snapshot data is missing." },
        { Codes.ColorIdentityViolation, "Lightning Bolt is outside the commanders' color identity." },
        { Codes.BasicLandColorViolation, "Mountain can produce mana outside the commanders' color identity." },
        { Codes.CommanderLegalityViolation, "Questionable Card is not_legal in Commander." },
        { Codes.BanlistViolation, "Sol Ring appears in the Commander banlist snapshot." },
        { Codes.CommanderLegalityUnavailable, "Commander legality is unavailable for New Card." },
        { Codes.BanlistSnapshotMissing, "No Commander banlist snapshot is available." },
        { Codes.BanlistUnresolvedEntries, "The Commander banlist has unresolved entries." },
        { Codes.UnsupportedCardCapabilities, "Kefnet the Mindful is not supported by the current capability bundle." },
        { Codes.CatalogReadinessUnverified, "Commander validation is running without a full local card catalog." },
    };

    [Theory]
    [MemberData(nameof(Messages))]
    public void EachCodeShowsItsMessage(string code, string message)
    {
        var report = ReportWith(code);

        var issue = Assert.Single(report.Errors.Concat(report.Warnings), issue => issue.Code == code);
        Assert.Equal(message, issue.Message);
    }

    [Fact]
    public void EveryCodeHasAMessageCase()
    {
        var codes = typeof(Codes).GetFields(BindingFlags.Public | BindingFlags.Static)
            .Select(static field => (string)field.GetRawConstantValue()!)
            .Order(StringComparer.Ordinal);

        Assert.Equal(codes, Messages.Select(static row => (string)row.Data.Item1).Order(StringComparer.Ordinal));
    }

    /// <summary>A report holding exactly one issue with <paramref name="code"/>.</summary>
    private static DeckCommanderValidationReport ReportWith(string code)
    {
        var shell = new CommanderDeckDraft().Commander(Kefnet).Entry(Island, 97).Entry(SolRing, 1).Entry(Counterspell, 1);
        return code switch
        {
            Codes.FormatNotCommander => new CommanderDeckDraft("modern").Commander(Kefnet).Entry(Island, 99).Validate(),
            Codes.CommanderMissing => new CommanderDeckDraft().Entry(Wastes, 100).Validate(),
            Codes.TooManyCommanders => new CommanderDeckDraft().Commander(Kefnet).Commander(NivMizzet).Commander(Kinnan).Entry(Island, 97).Validate(),
            Codes.CommanderPairNotSupported => new CommanderDeckDraft().Commander(NivMizzet).Commander(Kefnet).Entry(Island, 98).Validate(),
            Codes.InvalidDeckSize => new CommanderDeckDraft().Commander(Kefnet).Entry(Island, 98).Validate(),
            Codes.SideboardNotAllowed => shell.Entry(Flash, 1, "sideboard").Validate(),
            Codes.CommanderInDeckEntries => shell.Entry(Kefnet, 1, "maybeboard").Validate(),
            Codes.CommanderNotEligible =>
                new CommanderDeckDraft().Commander(Card("Not A Commander", "Creature — Human Wizard", ["U"])).Entry(Island, 99).Validate(),
            Codes.CommanderCatalogMissing or Codes.CatalogSnapshotMissing =>
                new CommanderDeckDraft().Commander(Karn).Entry(Wastes, 99).WithoutFacts(Karn).Validate(),
            Codes.SingletonViolation => new CommanderDeckDraft().Commander(Kefnet).Entry(Island, 97).Entry(CommandTower, 2).Validate(),
            Codes.ColorIdentityViolation => new CommanderDeckDraft()
                .Commander(Kefnet)
                .Entry(Island, 98)
                .Entry(Card("Lightning Bolt", "Instant", ["R"], "Lightning Bolt deals 3 damage to any target.", "{R}"), 1)
                .Validate(),
            Codes.BasicLandColorViolation => new CommanderDeckDraft().Commander(Kefnet).Entry(Island, 98).Entry(Mountain, 1).Validate(),
            Codes.CommanderLegalityViolation => new CommanderDeckDraft()
                .Commander(Kefnet)
                .Entry(Island, 98)
                .Entry(Card("Questionable Card", "Artifact", [], legalities: Legalities(("commander", "not_legal"))), 1)
                .Validate(),
            Codes.BanlistViolation => shell.Validate(Snapshot(Banned(SolRing))),
            Codes.CommanderLegalityUnavailable => new CommanderDeckDraft()
                .Commander(Kefnet)
                .Entry(Island, 98)
                .Entry(Card("New Card", "Artifact", [], legalities: Legalities()), 1)
                .Validate(),
            Codes.BanlistSnapshotMissing => shell.Validate(),
            Codes.BanlistUnresolvedEntries => shell.Validate(Snapshot(Entry(Flash, "banned", "unresolved"))),
            Codes.UnsupportedCardCapabilities => shell.Validate(),
            Codes.CatalogReadinessUnverified => shell.Validate(commanderReady: false),
            _ => throw new ArgumentOutOfRangeException(nameof(code), code, "No case arranges this code."),
        };
    }
}
