using System.Collections.Immutable;
using System.Globalization;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using Grimoire.GameRules.Canonical;
using Grimoire.GameRules.Capabilities;
using Grimoire.Server.Features.Decks.Contracts;
using Grimoire.Server.Features.Playtesting.Internal.Adapter;
using Grimoire.Server.Features.Playtesting.Internal.Readiness;

namespace Grimoire.Server.Features.Playtesting.Internal.Coverage;

/// <summary>
/// Writes the coverage reports: the report JSON (snake_case members, indented UTF-8) and the
/// compact summary. The summary names seats and requirement codes and carries counts; it never
/// names a deck, a card, or an identifier, because with <c>--json</c> it shares standard error
/// with the logs. The JSON is the operator's report and carries the deck and card identities
/// and fingerprints, but never the seed or the user.
/// </summary>
internal static class PlaytestCoverageOutput
{
    public const string TableReportType = "selected_table_coverage";
    public const string CatalogReportType = "commander_catalog_coverage";

    /// <summary>How many requirement groups the summary lists per deck or for the catalog.</summary>
    public const int SummaryGroupLimit = 12;

    private static readonly JsonWriterOptions WriterOptions = new()
    {
        Indented = true,
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
    };

    /// <summary>
    /// The UTF-8 bytes the JSON writer holds before it hands them on: one card or group is
    /// written whole, then the writer flushes once this much is pending, so a catalog report
    /// is never held in full.
    /// </summary>
    public const int FlushThreshold = 64 * 1024;

    /// <summary>Writes the table report JSON to <paramref name="target"/> in chunks, with no trailing line break.</summary>
    public static void WriteJson(PlaytestTableCoverage coverage, TextWriter target)
    {
        ArgumentNullException.ThrowIfNull(coverage);
        WriteJson(target, writer => WriteTable(writer, coverage));
    }

    /// <summary>Writes the catalog report JSON to <paramref name="target"/> in chunks, with no trailing line break.</summary>
    public static void WriteJson(PlaytestCatalogCoverage coverage, TextWriter target)
    {
        ArgumentNullException.ThrowIfNull(coverage);
        WriteJson(target, writer => WriteCatalog(writer, coverage));
    }

    /// <summary>The table report JSON as one string, for tests and small reports.</summary>
    public static string Json(PlaytestTableCoverage coverage)
    {
        using var text = new StringWriter(CultureInfo.InvariantCulture);
        WriteJson(coverage, text);
        return text.ToString();
    }

    /// <summary>The catalog report JSON as one string, for tests and small reports.</summary>
    public static string Json(PlaytestCatalogCoverage coverage)
    {
        using var text = new StringWriter(CultureInfo.InvariantCulture);
        WriteJson(coverage, text);
        return text.ToString();
    }

    public static ImmutableArray<string> Summary(PlaytestTableCoverage coverage)
    {
        ArgumentNullException.ThrowIfNull(coverage);
        var lines = ImmutableArray.CreateBuilder<string>();
        lines.Add(Line($"Playtest coverage: {ReadyToken(coverage.Readiness.Ready)} · unsupported cards: {coverage.UnsupportedCardCount} · requirement groups: {coverage.RequirementGroupCount}"));
        foreach (var deck in coverage.Decks)
        {
            lines.Add(Line($"{deck.Readiness.PlayerId} ({ControllerToken(deck.Readiness.Controller)}): {deck.UnsupportedCards.Length} unsupported cards"));
            lines.AddRange(deck.RequirementGroups.Take(SummaryGroupLimit).Select(GroupLine));
        }

        return lines.ToImmutable();
    }

    public static ImmutableArray<string> Summary(PlaytestCatalogCoverage coverage)
    {
        ArgumentNullException.ThrowIfNull(coverage);
        return
        [
            Line($"Commander catalog coverage: {CatalogStatus(coverage)} · cards: {coverage.CardCount} · supported: {coverage.SupportedCardCount} · unsupported: {coverage.UnsupportedCards.Length} · requirement groups: {coverage.RequirementGroups.Length}"),
            .. coverage.RequirementGroups.Take(SummaryGroupLimit).Select(GroupLine),
        ];
    }

    public static string ReadyToken(bool ready) => ready ? "ready" : "blocked";

    public static string CatalogStatus(PlaytestCatalogCoverage coverage)
    {
        ArgumentNullException.ThrowIfNull(coverage);
        return coverage.Complete ? "complete" : "incomplete";
    }

    public static string ControllerToken(PlaytestSeatController controller) => controller switch
    {
        PlaytestSeatController.Human => "human",
        PlaytestSeatController.Ai => "ai",
        _ => throw new ArgumentOutOfRangeException(nameof(controller), controller, null),
    };

    public static string ValidationToken(DeckCommanderValidationStatus status) => status switch
    {
        DeckCommanderValidationStatus.Valid => "valid",
        DeckCommanderValidationStatus.Invalid => "invalid",
        _ => throw new ArgumentOutOfRangeException(nameof(status), status, null),
    };

    private static string GroupLine(CoverageGroup group) => Line(
        $"  {group.Code} · {group.Category} · {group.Count} cards · types: {Counts(group.CardTypeCounts)} · status: {Counts(group.SupportStatusCounts)}");

    private static string Counts(ImmutableSortedDictionary<string, long> counts) =>
        string.Join(", ", counts.Select(static pair => Line($"{pair.Key}={pair.Value}")));

    private static string Line(FormattableString text) => text.ToString(CultureInfo.InvariantCulture);

    private static void WriteJson(TextWriter target, Action<Utf8JsonWriter> write)
    {
        ArgumentNullException.ThrowIfNull(target);
        using var stream = new TextWriterStream(target);
        using (var writer = new Utf8JsonWriter(stream, WriterOptions))
        {
            write(writer);
        }

        stream.Complete();
    }

    /// <summary>Hands the pending bytes on once a whole card or group has pushed them past <see cref="FlushThreshold"/>.</summary>
    private static void FlushIfFull(Utf8JsonWriter writer)
    {
        if (writer.BytesPending >= FlushThreshold)
        {
            writer.Flush();
        }
    }

    private static void WriteTable(Utf8JsonWriter writer, PlaytestTableCoverage coverage)
    {
        var report = coverage.Readiness;
        var table = coverage.Table;
        var facts = report.Facts;
        var bundle = table.Bundle;

        writer.WriteStartObject();
        writer.WriteString("report_type", TableReportType);
        writer.WriteString("status", ReadyToken(report.Ready));
        writer.WriteBoolean("ready", report.Ready);

        writer.WriteStartObject("request");
        writer.WriteString("human_deck_id", PlaytestDeckMapping.Text(table.Assignments[0].DeckId));
        writer.WriteStartArray("opponent_deck_ids");
        foreach (var assignment in table.Assignments.Skip(1))
        {
            writer.WriteStringValue(PlaytestDeckMapping.Text(assignment.DeckId));
        }

        writer.WriteEndArray();
        writer.WriteStartObject("policy_settings");
        writer.WriteEndObject();
        writer.WriteEndObject();

        writer.WriteStartObject("summary");
        writer.WriteBoolean("ready", report.Ready);
        writer.WriteString("status", ReadyToken(report.Ready));
        writer.WriteNumber("table_blocker_count", coverage.TableBlockerCount);
        writer.WriteNumber("deck_blocker_count", coverage.DeckBlockerCount);
        writer.WriteNumber("unsupported_card_count", coverage.UnsupportedCardCount);
        writer.WriteNumber("requirement_group_count", coverage.RequirementGroupCount);
        writer.WriteEndObject();

        writer.WriteStartObject("readiness");
        writer.WriteString("ruleset_status", facts.RulesetStatus);
        writer.WriteString("ruleset_version", facts.RulesetVersion);
        writer.WriteString("banlist_snapshot_id", facts.BanlistSnapshotId is { } snapshotId ? PlaytestDeckMapping.Text(snapshotId) : null);
        writer.WriteString("banlist_status", facts.BanlistStatus);
        writer.WriteNumber("banlist_unresolved_entry_count", facts.BanlistUnresolvedEntryCount);
        writer.WriteBoolean("catalog_ready", facts.CatalogReady);
        writer.WriteString("capability_bundle_version", facts.CapabilityBundleVersion);
        writer.WriteNumber("unsupported_card_count", facts.UnsupportedCardCount);
        writer.WriteStartArray("blockers");
        foreach (var blocker in report.Blockers)
        {
            writer.WriteStartObject();
            writer.WriteString("scope", blocker.Scope);
            writer.WriteString("deck_id", blocker.DeckId is { } deckId ? PlaytestDeckMapping.Text(deckId) : null);
            writer.WriteString("code", blocker.Code);
            writer.WriteNumber("count", blocker.Count);
            writer.WriteString("message", blocker.Message);
            writer.WriteEndObject();
        }

        writer.WriteEndArray();
        writer.WriteEndObject();

        writer.WriteStartArray("deck_reports");
        foreach (var deck in coverage.Decks)
        {
            var seat = deck.Readiness;
            writer.WriteStartObject();
            writer.WriteString("deck_id", PlaytestDeckMapping.Text(seat.DeckId));
            writer.WriteString("deck_name", seat.DeckName);
            writer.WriteString("player_id", seat.PlayerId);
            writer.WriteString("controller", ControllerToken(seat.Controller));
            writer.WriteString("status", ReadyToken(seat.Ready));
            writer.WriteString("validation_status", ValidationToken(seat.ValidationStatus));
            writer.WriteNumber("unsupported_count", deck.UnsupportedCards.Length);
            WriteCards(writer, "unsupported_cards", deck.UnsupportedCards, withRequirements: true);
            WriteGroups(writer, deck.RequirementGroups);
            writer.WriteEndObject();
        }

        writer.WriteEndArray();

        writer.WriteStartObject("fingerprints");
        writer.WriteString("session", table.SessionFingerprint);
        writer.WriteString("snapshot", facts.SnapshotDigest);
        writer.WriteStartObject("decks");
        foreach (var (deckId, fingerprint) in table.DeckFingerprints)
        {
            writer.WriteString(PlaytestDeckMapping.Text(deckId), fingerprint);
        }

        writer.WriteEndObject();
        writer.WriteEndObject();

        writer.WriteStartObject("versions");
        writer.WriteString("ruleset", bundle.Ruleset?.RulesVersion);
        writer.WriteString("banlist", bundle.Banlist?.Version);
        writer.WriteString("catalog", bundle.Catalog?.Version);
        writer.WriteString("capabilities", bundle.Capabilities?.Version);
        writer.WriteString("ai_policy", table.AiPolicyVersion);
        writer.WriteEndObject();

        writer.WriteEndObject();
    }

    private static void WriteCatalog(Utf8JsonWriter writer, PlaytestCatalogCoverage coverage)
    {
        writer.WriteStartObject();
        writer.WriteString("report_type", CatalogReportType);
        writer.WriteString("status", CatalogStatus(coverage));

        writer.WriteStartObject("summary");
        writer.WriteNumber("commander_legal_card_count", coverage.CardCount);
        writer.WriteNumber("supported_card_count", coverage.SupportedCardCount);
        writer.WriteNumber("unsupported_card_count", coverage.UnsupportedCards.Length);
        writer.WriteNumber("requirement_group_count", coverage.RequirementGroups.Length);
        writer.WriteEndObject();

        WriteCounts(writer, "support_status_counts", "support_status", coverage.SupportStatusCounts);
        WriteGroups(writer, coverage.RequirementGroups);
        WriteCards(writer, "unsupported_cards", coverage.UnsupportedCards, withRequirements: true);

        writer.WriteStartObject("versions");
        writer.WriteString("capabilities", coverage.CapabilityVersion);
        writer.WriteEndObject();

        writer.WriteEndObject();
    }

    private static void WriteGroups(Utf8JsonWriter writer, ImmutableArray<CoverageGroup> groups)
    {
        writer.WriteStartArray("requirement_groups");
        foreach (var group in groups)
        {
            writer.WriteStartObject();
            writer.WriteString("code", group.Code);
            writer.WriteString("category", group.Category);
            writer.WriteString("confidence", group.Confidence);
            writer.WriteNumber("count", group.Count);
            WriteCounts(writer, "card_type_counts", "card_type", group.CardTypeCounts);
            WriteCounts(writer, "support_status_counts", "support_status", group.SupportStatusCounts);
            WriteCards(writer, "cards", group.Cards, withRequirements: false);
            writer.WriteEndObject();
            FlushIfFull(writer);
        }

        writer.WriteEndArray();
    }

    private static void WriteCounts(Utf8JsonWriter writer, string name, string key, ImmutableSortedDictionary<string, long> counts)
    {
        writer.WriteStartArray(name);
        foreach (var (value, count) in counts)
        {
            writer.WriteStartObject();
            writer.WriteString(key, value);
            writer.WriteNumber("count", count);
            writer.WriteEndObject();
        }

        writer.WriteEndArray();
    }

    private static void WriteCards(Utf8JsonWriter writer, string name, ImmutableArray<CoverageCard> cards, bool withRequirements)
    {
        writer.WriteStartArray(name);
        foreach (var card in cards)
        {
            writer.WriteStartObject();
            writer.WriteString("oracle_card_id", card.OracleCardId);
            writer.WriteString("name", card.Name);
            writer.WriteString("support_status", PlaytestCoverageReports.StatusToken(card.SupportStatus));
            writer.WriteString("type_line", card.TypeLine);
            WriteTexts(writer, "card_types", card.CardTypes);
            WriteTexts(writer, "subtypes", card.Subtypes);
            WriteTexts(writer, "reasons", card.Reasons);
            if (withRequirements)
            {
                writer.WriteStartArray("requirements");
                foreach (var requirement in card.Requirements.IsDefault ? ImmutableArray<CapabilityRequirement>.Empty : card.Requirements)
                {
                    writer.WriteStartObject();
                    writer.WriteString("code", requirement.Code);
                    writer.WriteString("category", requirement.Category);
                    writer.WriteString("confidence", requirement.Confidence);
                    writer.WriteString("source", requirement.Source);
                    writer.WritePropertyName("details");
                    WriteValue(writer, requirement.Details);
                    writer.WriteEndObject();
                }

                writer.WriteEndArray();
            }

            writer.WriteEndObject();
            FlushIfFull(writer);
        }

        writer.WriteEndArray();
    }

    private static void WriteTexts(Utf8JsonWriter writer, string name, ImmutableArray<string> values)
    {
        writer.WriteStartArray(name);
        foreach (var value in values.IsDefault ? ImmutableArray<string>.Empty : values)
        {
            writer.WriteStringValue(value);
        }

        writer.WriteEndArray();
    }

    private static void WriteValue(Utf8JsonWriter writer, RulesValue value)
    {
        switch (value)
        {
            case RulesText text:
                writer.WriteStringValue(text.Value);
                break;
            case RulesInteger integer:
                writer.WriteNumberValue(integer.Value);
                break;
            case RulesBoolean boolean:
                writer.WriteBooleanValue(boolean.Value);
                break;
            case RulesList list:
                writer.WriteStartArray();
                foreach (var item in list.Items)
                {
                    WriteValue(writer, item);
                }

                writer.WriteEndArray();
                break;
            case RulesMap map:
                writer.WriteStartObject();
                foreach (var (key, item) in map.Entries)
                {
                    writer.WritePropertyName(key);
                    WriteValue(writer, item);
                }

                writer.WriteEndObject();
                break;
            default:
                writer.WriteNullValue();
                break;
        }
    }

    /// <summary>
    /// A write-only stream that decodes the JSON writer's UTF-8 bytes into a text writer as they
    /// arrive. The decoder keeps a character split across two writes until its last byte comes.
    /// </summary>
    private sealed class TextWriterStream(TextWriter target) : Stream
    {
        private readonly Decoder _decoder = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false, throwOnInvalidBytes: true).GetDecoder();
        private char[] _chars = [];

        public override bool CanRead => false;

        public override bool CanSeek => false;

        public override bool CanWrite => true;

        public override long Length => throw new NotSupportedException();

        public override long Position
        {
            get => throw new NotSupportedException();
            set => throw new NotSupportedException();
        }

        public override void Write(ReadOnlySpan<byte> buffer) => Decode(buffer, flush: false);

        public override void Write(byte[] buffer, int offset, int count) => Write(buffer.AsSpan(offset, count));

        /// <summary>Writes whatever the decoder still holds; the JSON writer has already flushed.</summary>
        public void Complete() => Decode([], flush: true);

        public override void Flush()
        {
        }

        public override int Read(byte[] buffer, int offset, int count) => throw new NotSupportedException();

        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();

        public override void SetLength(long value) => throw new NotSupportedException();

        private void Decode(ReadOnlySpan<byte> bytes, bool flush)
        {
            var needed = _decoder.GetCharCount(bytes, flush);
            if (_chars.Length < needed)
            {
                _chars = new char[needed];
            }

            var count = _decoder.GetChars(bytes, _chars, flush);
            target.Write(_chars, 0, count);
        }
    }
}
