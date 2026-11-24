using Grimoire.GameRules.Snapshots;
using Grimoire.Server.Features.Decks.Contracts;
using static Grimoire.Server.IntegrationTests.Decks.Validation.TestCards;
using Codes = Grimoire.Server.Features.Decks.Contracts.DeckCommanderValidationCodes;

namespace Grimoire.Server.IntegrationTests.Decks.Validation;

/// <summary>
/// Commander construction checks on explicit inputs: the main spec's "Commander Construction,
/// Command-Zone Separation, And Banlist Readiness" scenarios and the deck validation cases of
/// the earlier deck test suite, by name.
/// </summary>
public sealed class CommanderConstructionValidationTests
{
    private static string[] CodesOf(IEnumerable<DeckCommanderValidationIssue> issues) => [.. issues.Select(static issue => issue.Code)];

    /// <summary>A valid one-commander shell around <paramref name="commander"/>: the commander and 99 Islands.</summary>
    private static CommanderDeckDraft Shell(CatalogCardFacts commander) =>
        new CommanderDeckDraft().Commander(commander).Entry(Island, 99);

    [Fact]
    public void BasicLandHeavyShellIsValid()
    {
        var report = new CommanderDeckDraft()
            .Commander(NivMizzet)
            .Entry(Island, 50)
            .Entry(Mountain, 49)
            .Validate();

        Assert.Equal(DeckCommanderValidationStatus.Valid, report.Status);
        Assert.Empty(report.Errors);
        Assert.Equal(100, report.Facts.TotalPlayableQuantity);
        Assert.Equal(1, report.Facts.CommanderCount);
        Assert.Equal(99, report.Facts.MainboardQuantity);
        Assert.Equal(["U", "R"], report.Facts.CombinedColorIdentity);
        Assert.Contains(Codes.BanlistSnapshotMissing, CodesOf(report.Warnings));
    }

    [Fact]
    public void ConstructionErrorsAndBanlistMatchesAreAllReported()
    {
        var report = new CommanderDeckDraft()
            .Commander(Karn)
            .Entry(Island, 98)
            .Entry(Flash, 2)
            .Entry(Flash, 1, "sideboard")
            .Validate(TestBanlists.Snapshot(TestBanlists.Banned(Flash)));

        Assert.Equal(DeckCommanderValidationStatus.Invalid, report.Status);
        // Island's Oracle identifier sorts before Flash's, so Island's issue comes first.
        Assert.Equal(
            [
                Codes.InvalidDeckSize,
                Codes.SideboardNotAllowed,
                Codes.SingletonViolation,
                Codes.BasicLandColorViolation,
                Codes.ColorIdentityViolation,
                Codes.BanlistViolation,
            ],
            CodesOf(report.Errors));
        Assert.Equal(101, report.Errors[0].TotalPlayableQuantity);
        Assert.Equal(1, report.Errors[1].SideboardQuantity);
        Assert.Equal(("Flash", 2L), (report.Errors[2].Name, report.Errors[2].Quantity));
        Assert.Equal(IdOf(Island), report.Errors[3].OracleCardId);
        Assert.Equal(["U"], report.Errors[3].Colors!);
        Assert.Equal(IdOf(Flash), report.Errors[4].OracleCardId);
        Assert.Equal(["U"], report.Errors[4].Colors!);
        Assert.Equal((IdOf(Flash), TestBanlists.SnapshotId), (report.Errors[5].OracleCardId!.Value, report.Errors[5].BanlistSnapshotId!.Value));
    }

    [Theory]
    [InlineData("standard")]
    [InlineData("modern")]
    public void NonCommanderFormatIsAnError(string format)
    {
        var report = new CommanderDeckDraft(format).Commander(NivMizzet).Entry(Island, 99).Validate();

        var issue = Assert.Single(report.Errors);
        Assert.Equal(Codes.FormatNotCommander, issue.Code);
        Assert.Equal(format, issue.Format);
        Assert.Equal(DeckCommanderValidationStatus.Invalid, report.Status);
    }

    [Fact]
    public void DeckWithoutCommanderIsAnError()
    {
        var report = new CommanderDeckDraft().Entry(Wastes, 100).Validate();

        Assert.Equal([Codes.CommanderMissing], CodesOf(report.Errors));
        Assert.Equal(0, report.Facts.CommanderCount);
        Assert.Empty(report.Facts.CombinedColorIdentity);
    }

    [Fact]
    public void MoreThanTwoCommandersIsAnErrorWithoutAPairingCheck()
    {
        var report = new CommanderDeckDraft()
            .Commander(NivMizzet, "partner")
            .Commander(Kefnet, "partner")
            .Commander(Kinnan, "partner")
            .Entry(Island, 97)
            .Validate();

        var issue = Assert.Single(report.Errors);
        Assert.Equal(Codes.TooManyCommanders, issue.Code);
        Assert.Equal(3, issue.CommanderCount);
    }

    [Fact]
    public void TwoCommandersWithoutPartnerRolesAreAnUnsupportedPair()
    {
        var adrix = Card("Adrix and Nev, Twincasters", "Legendary Creature — Merfolk Wizard", ["G", "U"]);
        var esix = Card("Esix, Fractal Bloom", "Legendary Creature — Fractal", ["G", "U"]);

        var report = new CommanderDeckDraft()
            .Commander(adrix)
            .Commander(esix)
            .Entry(Island, 49)
            .Entry(Forest, 49)
            .Validate();

        Assert.Equal(DeckCommanderValidationStatus.Invalid, report.Status);
        var issue = Assert.Single(report.Errors);
        Assert.Equal(Codes.CommanderPairNotSupported, issue.Code);
        Assert.Equal(["commander", "commander"], issue.Roles!);
        Assert.Equal("Two commanders are supported only when both have the partner role and the generic Partner ability.", issue.Message);
    }

    [Fact]
    public void TwoGenericPartnersArePermitted()
    {
        const string partner = "Partner (You can have two commanders if both have partner.)";
        var tymna = Card("Tymna the Weaver", "Legendary Creature — Human Cleric", ["W", "B"], partner);
        var thrasios = Card("Thrasios, Triton Hero", "Legendary Creature — Merfolk Wizard", ["G", "U"], $"{{4}}: Scry 1.\n{partner}");

        var report = new CommanderDeckDraft()
            .Commander(tymna, "partner")
            .Commander(thrasios, "partner")
            .Entry(Plains, 49)
            .Entry(Island, 49)
            .Validate();

        Assert.Equal(DeckCommanderValidationStatus.Valid, report.Status);
        Assert.Equal(["W", "U", "B", "G"], report.Facts.CombinedColorIdentity);
    }

    [Theory]
    [InlineData("partner", "Ward 2")]
    [InlineData("partner", "Partner with Specific Student")]
    [InlineData("partner", "Partner—Friends forever")]
    [InlineData("partner", "Partners in crime")]
    [InlineData("background", "Partner")]
    [InlineData("special", "Partner")]
    [InlineData("commander", "Partner")]
    public void PairWithoutTwoGenericPartnersIsUnsupported(string role, string oracleText)
    {
        var first = Card("Proud Mentor", "Legendary Creature — Human", ["W"], oracleText);
        var second = Card("Wrong Student", "Legendary Creature — Human", ["W"], oracleText);

        var report = new CommanderDeckDraft()
            .Commander(first, role)
            .Commander(second, role)
            .Entry(Plains, 98)
            .Validate();

        var issue = Assert.Single(report.Errors);
        Assert.Equal(Codes.CommanderPairNotSupported, issue.Code);
        Assert.Equal([role, role], issue.Roles!);
    }

    [Theory]
    [InlineData("Partner")]
    [InlineData("  Partner  ")]
    [InlineData("Flying\nPartner (You can have two commanders if both have partner.)")]
    [InlineData("Partner(You can have two commanders if both have partner.)")]
    public void GenericPartnerLineIsRecognized(string oracleText)
    {
        var first = Card("Partner One", "Legendary Creature — Human", ["W"], oracleText);
        var second = Card("Partner Two", "Legendary Creature — Human", ["W"], "Partner");

        var report = new CommanderDeckDraft()
            .Commander(first, "partner")
            .Commander(second, "partner")
            .Entry(Plains, 98)
            .Validate();

        Assert.Empty(report.Errors);
    }

    [Fact]
    public void PlayableCountIsMainboardPlusCommandersWithoutMaybeboard()
    {
        var report = Shell(NivMizzet).Entry(SolRing, 3, "maybeboard").Validate();

        Assert.Empty(report.Errors);
        Assert.Equal(100, report.Facts.TotalPlayableQuantity);
        Assert.Equal(3, report.Facts.MaybeboardQuantity);
        Assert.Equal(0, report.Facts.SideboardQuantity);
    }

    [Theory]
    [InlineData(98, 99)]
    [InlineData(100, 101)]
    public void PlayableCountOtherThanOneHundredIsAnError(int islands, long playable)
    {
        var report = new CommanderDeckDraft().Commander(NivMizzet).Entry(Island, islands).Validate();

        var issue = Assert.Single(report.Errors);
        Assert.Equal(Codes.InvalidDeckSize, issue.Code);
        Assert.Equal(playable, issue.TotalPlayableQuantity);
    }

    [Fact]
    public void NonemptySideboardIsAnError()
    {
        var report = new CommanderDeckDraft()
            .Commander(NivMizzet)
            .Entry(Island, 99)
            .Entry(Counterspell, 2, "sideboard")
            .Validate();

        var issue = Assert.Single(report.Errors);
        Assert.Equal(Codes.SideboardNotAllowed, issue.Code);
        Assert.Equal(2, issue.SideboardQuantity);
    }

    [Theory]
    [InlineData("mainboard")]
    [InlineData("sideboard")]
    [InlineData("maybeboard")]
    public void CommanderAlsoInAnEntrySectionIsAnError(string section)
    {
        var report = new CommanderDeckDraft()
            .Commander(NivMizzet)
            .Entry(Island, 99)
            .Entry(NivMizzet, 1, section)
            .Validate();

        var issue = Assert.Single(report.Errors, static issue => issue.Code == Codes.CommanderInDeckEntries);
        Assert.Equal(IdOf(NivMizzet), issue.OracleCardId);
        Assert.Equal(section, issue.Section);
        Assert.Equal(1, issue.Quantity);
        Assert.Equal(DeckCommanderValidationStatus.Invalid, report.Status);
    }

    [Fact]
    public void CommandZoneErrorsFollowTheDeckSectionOrder()
    {
        var report = new CommanderDeckDraft()
            .Commander(NivMizzet)
            .Entry(Island, 99)
            .Entry(NivMizzet, 1, "maybeboard")
            .Entry(NivMizzet, 1, "sideboard")
            .Entry(NivMizzet, 1)
            .Validate();

        Assert.Equal(
            ["mainboard", "sideboard", "maybeboard"],
            report.Errors.Where(static issue => issue.Code == Codes.CommanderInDeckEntries).Select(static issue => issue.Section!));
    }

    [Theory]
    [InlineData("Creature — Human Wizard", null)]
    [InlineData("Legendary Enchantment", null)]
    [InlineData("Legendary Artifact", "Tap: Add one mana.")]
    public void CommanderThatIsNotEligibleIsAnError(string typeLine, string? oracleText)
    {
        var card = Card("Not A Commander", typeLine, ["U"], oracleText);

        var report = Shell(card).Validate();

        var issue = Assert.Single(report.Errors);
        Assert.Equal(Codes.CommanderNotEligible, issue.Code);
        Assert.Equal(IdOf(card), issue.OracleCardId);
        Assert.Equal("Not A Commander is not currently recognized as commander-eligible.", issue.Message);
    }

    [Fact]
    public void CardThatSaysItCanBeYourCommanderIsEligible()
    {
        var card = Card("Planeswalker Commander", "Legendary Planeswalker — Teferi", ["U"], "Planeswalker Commander can be your commander.");

        Assert.Empty(Shell(card).Validate().Errors);
    }

    [Fact]
    public void CommanderWithoutCatalogDataIsAnError()
    {
        var report = new CommanderDeckDraft().Commander(NivMizzet).Entry(Wastes, 99).WithoutFacts(NivMizzet).Validate();

        Assert.Equal([Codes.CommanderCatalogMissing, Codes.CatalogSnapshotMissing], CodesOf(report.Errors));
        Assert.All(report.Errors, issue => Assert.Equal(IdOf(NivMizzet), issue.OracleCardId));
        Assert.Empty(report.Facts.CombinedColorIdentity);
    }

    [Fact]
    public void PlayableCardWithoutCatalogDataIsAnError()
    {
        var report = new CommanderDeckDraft()
            .Commander(NivMizzet)
            .Entry(Island, 97)
            .Entry(Counterspell, 2)
            .WithoutFacts(Counterspell)
            .Validate();

        Assert.Equal([Codes.SingletonViolation, Codes.CatalogSnapshotMissing], CodesOf(report.Errors));
        Assert.Equal(IdOf(Counterspell).ToString("D"), report.Errors[0].Name);
        Assert.Equal(IdOf(Counterspell), report.Errors[1].OracleCardId);
    }

    [Fact]
    public void BasicLandsMayRepeat()
    {
        var report = new CommanderDeckDraft()
            .Commander(NivMizzet)
            .Entry(Island, 40)
            .Entry(SnowCoveredIsland, 30)
            .Entry(Wastes, 29)
            .Validate();

        Assert.Empty(report.Errors);
    }

    [Fact]
    public void NonbasicCardsGroupedByNameMayNotRepeat()
    {
        var report = new CommanderDeckDraft()
            .Commander(NivMizzet)
            .Entry(Island, 95)
            .Entry(CommandTower, 2)
            .Entry(SolRing, 1, printId: Guid.Parse("b0000000-0000-0000-0000-000000000001"))
            .Entry(SolRing, 1)
            .Validate();

        Assert.Equal([Codes.SingletonViolation, Codes.SingletonViolation], CodesOf(report.Errors));
        Assert.Equal(("Command Tower", 2L), (report.Errors[0].Name, report.Errors[0].Quantity));
        Assert.Equal(("Sol Ring", 2L), (report.Errors[1].Name, report.Errors[1].Quantity));
    }

    [Fact]
    public void SingletonGroupsCardsWhoseNamesNormalizeAlike()
    {
        var spaced = Card("  sol   RING ", "Artifact", [], "{T}: Add {C}{C}.", "{1}");

        var report = new CommanderDeckDraft()
            .Commander(NivMizzet)
            .Entry(Island, 97)
            .Entry(SolRing, 1)
            .Entry(spaced, 1)
            .Validate();

        var issue = Assert.Single(report.Errors);
        Assert.Equal(Codes.SingletonViolation, issue.Code);
        Assert.Equal(2, issue.Quantity);
    }

    [Fact]
    public void CommanderCopyInTheMainboardBreaksTheSingletonRule()
    {
        var report = new CommanderDeckDraft()
            .Commander(NivMizzet)
            .Entry(NivMizzet, 1)
            .Entry(Island, 98)
            .Validate();

        Assert.Equal([Codes.CommanderInDeckEntries, Codes.SingletonViolation], CodesOf(report.Errors));
        Assert.Equal(2, report.Errors[1].Quantity);
    }

    [Fact]
    public void CardOutsideTheCommandersColorIdentityIsAnError()
    {
        var bolt = Card("Lightning Bolt", "Instant", ["R"], "Lightning Bolt deals 3 damage to any target.", "{R}");
        var charm = Card("Abzan Charm", "Instant", ["W", "B", "G"], "Choose one —", "{W}{B}{G}");

        var report = new CommanderDeckDraft()
            .Commander(Kefnet)
            .Entry(Island, 97)
            .Entry(bolt, 1)
            .Entry(charm, 1)
            .Validate();

        Assert.Equal([Codes.ColorIdentityViolation, Codes.ColorIdentityViolation], CodesOf(report.Errors));
        var byCard = report.Errors.ToDictionary(static issue => issue.OracleCardId!.Value);
        Assert.Equal(["R"], byCard[IdOf(bolt)].Colors!);
        Assert.Equal(["W", "B", "G"], byCard[IdOf(charm)].Colors!);
        Assert.Equal("Lightning Bolt is outside the commanders' color identity.", byCard[IdOf(bolt)].Message);
    }

    [Fact]
    public void BasicLandProducingAnOutsideColorIsAnError()
    {
        var report = new CommanderDeckDraft()
            .Commander(Kefnet)
            .Entry(Island, 98)
            .Entry(Mountain, 1)
            .Validate();

        var issue = Assert.Single(report.Errors);
        Assert.Equal(Codes.BasicLandColorViolation, issue.Code);
        Assert.Equal(IdOf(Mountain), issue.OracleCardId);
        Assert.Equal(["R"], issue.Colors!);
    }

    [Fact]
    public void ColorlessCommanderAllowsWastesButNotColoredBasics()
    {
        var report = new CommanderDeckDraft()
            .Commander(Karn)
            .Entry(Wastes, 98)
            .Entry(Island, 1)
            .Validate();

        var issue = Assert.Single(report.Errors);
        Assert.Equal((Codes.BasicLandColorViolation, IdOf(Island)), (issue.Code, issue.OracleCardId!.Value));
    }

    [Fact]
    public void CardWithSeveralMainboardEntriesIsReportedOncePerCheck()
    {
        var bolt = Card("Lightning Bolt", "Instant", ["R"], legalities: Legalities(("commander", "banned")));

        var report = new CommanderDeckDraft()
            .Commander(Kefnet)
            .Entry(Island, 97)
            .Entry(bolt, 1)
            .Entry(bolt, 1, printId: Guid.Parse("b0000000-0000-0000-0000-000000000002"))
            .Validate(TestBanlists.Snapshot(TestBanlists.Banned(bolt)));

        Assert.Equal(
            [
                Codes.SingletonViolation,
                Codes.ColorIdentityViolation,
                Codes.CommanderLegalityViolation,
                Codes.BanlistViolation,
            ],
            CodesOf(report.Errors));
    }

    [Theory]
    [InlineData("not_legal")]
    [InlineData("banned")]
    [InlineData("restricted")]
    public void CommanderLegalityOtherThanLegalIsAnError(string status)
    {
        var card = Card("Questionable Card", "Artifact", [], legalities: Legalities(("commander", status), ("vintage", "legal")));

        var report = new CommanderDeckDraft().Commander(NivMizzet).Entry(Island, 98).Entry(card, 1).Validate();

        var issue = Assert.Single(report.Errors);
        Assert.Equal(Codes.CommanderLegalityViolation, issue.Code);
        Assert.Equal(status, issue.Legality);
        Assert.Equal($"Questionable Card is {status} in Commander.", issue.Message);
    }

    [Fact]
    public void NonemptyLegalityMapWithoutCommanderIsNotLegal()
    {
        var card = Card("Modern Only", "Artifact", [], legalities: Legalities(("modern", "legal")));

        var report = new CommanderDeckDraft().Commander(NivMizzet).Entry(Island, 98).Entry(card, 1).Validate();

        var issue = Assert.Single(report.Errors);
        Assert.Equal((Codes.CommanderLegalityViolation, "not_legal"), (issue.Code, issue.Legality));
    }

    [Fact]
    public void CommanderLegalityAppliesToCommandersToo()
    {
        var banned = Card("Banned Legend", "Legendary Creature — Human", ["U"], legalities: Legalities(("commander", "banned")));

        var report = Shell(banned).Validate();

        var issue = Assert.Single(report.Errors);
        Assert.Equal((Codes.CommanderLegalityViolation, IdOf(banned)), (issue.Code, issue.OracleCardId!.Value));
    }

    [Fact]
    public void EmptyLegalityMapIsAnUnavailabilityWarning()
    {
        var withheld = Card("New Card", "Artifact", [], legalities: Legalities());
        var absent = Card("Unknown Legality", "Artifact", []) with { Legalities = null };

        var report = new CommanderDeckDraft()
            .Commander(NivMizzet)
            .Entry(Island, 97)
            .Entry(withheld, 1)
            .Entry(absent, 1)
            .Validate();

        Assert.Equal(DeckCommanderValidationStatus.Valid, report.Status);
        var unavailable = report.Warnings.Where(static issue => issue.Code == Codes.CommanderLegalityUnavailable).ToList();
        Assert.Equal(
            new HashSet<Guid> { IdOf(withheld), IdOf(absent) },
            unavailable.Select(static issue => issue.OracleCardId!.Value).ToHashSet());
        Assert.Contains("Commander legality is unavailable for New Card.", unavailable.Select(static issue => issue.Message));
    }

    /// <summary>
    /// "Validate a Commander deck with a withheld legality": Catalog hands over an empty map in
    /// place of the stored <c>not_legal</c>, so the card warns and the deck stays valid.
    /// </summary>
    [Fact]
    public void WithheldLegalityWarnsWithoutAnError()
    {
        var unreleased = Card("Unreleased Card", "Artifact", [], legalities: Legalities());

        var report = new CommanderDeckDraft().Commander(NivMizzet).Entry(Island, 98).Entry(unreleased, 1).Validate();

        Assert.Equal(DeckCommanderValidationStatus.Valid, report.Status);
        var issue = Assert.Single(report.Warnings, static issue => issue.Code == Codes.CommanderLegalityUnavailable);
        Assert.Equal(IdOf(unreleased), issue.OracleCardId);
    }

    [Fact]
    public void EntryOrderDoesNotChangeTheReport()
    {
        var draft = new CommanderDeckDraft()
            .Commander(Kefnet)
            .Entry(Mountain, 50)
            .Entry(Forest, 46)
            .Entry(CommandTower, 2)
            .Entry(SolRing, 2)
            .Entry(Flash, 1, "sideboard");
        var validator = CommanderDeckDraft.Validator();

        var forward = validator.Validate(draft.Construction(), draft.Facts, null, true);
        var reversed = validator.Validate(draft.Construction(draft.Entries.Reverse()), [.. draft.Facts.Reverse()], null, true);

        Assert.Equal(ReportText(forward), ReportText(reversed));
    }

    [Fact]
    public void FactsForCardsOutsideTheConstructionAreIgnored()
    {
        var draft = Shell(NivMizzet);
        var extra = Card("Unrelated Card", "Sorcery", ["B"]);
        var malformed = Card("Malformed", "Sorcery", ["B"]) with { OracleCardId = "not-a-guid" };

        var report = CommanderDeckDraft.Validator().Validate(draft.Construction(), [.. draft.Facts, extra, malformed], null, true);

        Assert.Empty(report.Errors);
        Assert.DoesNotContain(report.Warnings, issue => issue.OracleCardId == IdOf(extra));
    }

    [Fact]
    public void TwoFactsRecordsForOneCardAreRefused()
    {
        var draft = Shell(NivMizzet);
        var duplicate = NivMizzet with { OracleCardId = NivMizzet.OracleCardId.ToUpperInvariant() };

        Assert.Throws<ArgumentException>(() =>
            CommanderDeckDraft.Validator().Validate(draft.Construction(), [.. draft.Facts, duplicate], null, true));
    }

    private static string ReportText(DeckCommanderValidationReport report) => string.Join(
        "\n",
        new[] { report.Status.ToString() }
            .Concat(report.Errors.Select(static issue => "E " + IssueText(issue)))
            .Concat(report.Warnings.Select(static issue => "W " + IssueText(issue)))
            .Append(string.Join(",", report.Facts.CombinedColorIdentity))
            .Append((report.Facts with { CombinedColorIdentity = [] }).ToString()));

    private static string IssueText(DeckCommanderValidationIssue issue) =>
        $"{issue.Code}|{issue.Message}|{issue.OracleCardId}|{issue.Name}|{issue.Section}|{issue.Quantity}|" +
        $"{string.Join(",", issue.Colors ?? [])}|{issue.Legality}|{string.Join(",", issue.Reasons ?? [])}";
}
