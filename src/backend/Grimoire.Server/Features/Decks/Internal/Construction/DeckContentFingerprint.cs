using System.Globalization;
using System.Security.Cryptography;
using System.Text.Json;
using Grimoire.Server.Features.Decks.Internal.Persistence;

namespace Grimoire.Server.Features.Decks.Internal.Construction;

/// <summary>
/// The deck content fingerprint: the lowercase SHA-256 hex of a canonical UTF-8 JSON text of
/// the sorted entry tuples (section, Oracle card, exact print, quantity) and the sorted
/// commander tuples (position, role, Oracle card, exact print, designation identifier).
/// Identifiers are lowercase hyphenated text and an absent print is JSON <c>null</c>; tuples
/// sort field by field, text ordinally and numbers numerically. Row identifiers and
/// timestamps are not inputs, so two decks with the same content share a fingerprint. It is
/// an opaque token: callers compare it and never parse it.
/// </summary>
internal static class DeckContentFingerprint
{
    private const string Version = "grimoire-deck-content-v1";

    public static string Compute(IEnumerable<DeckEntryRow> entries, IEnumerable<DeckCommanderRow> commanders) =>
        Convert.ToHexStringLower(SHA256.HashData(CanonicalBytes(entries, commanders)));

    /// <summary>The canonical UTF-8 JSON text that <see cref="Compute"/> hashes.</summary>
    public static byte[] CanonicalBytes(IEnumerable<DeckEntryRow> entries, IEnumerable<DeckCommanderRow> commanders)
    {
        ArgumentNullException.ThrowIfNull(entries);
        ArgumentNullException.ThrowIfNull(commanders);

        var entryTuples = entries
            .Select(static entry => (
                Section: entry.Section,
                Oracle: Key(entry.OracleCardId),
                Print: entry.CatalogPrintId is { } print ? Key(print) : null,
                entry.Quantity))
            .OrderBy(static tuple => tuple.Section, StringComparer.Ordinal)
            .ThenBy(static tuple => tuple.Oracle, StringComparer.Ordinal)
            .ThenBy(static tuple => tuple.Print, StringComparer.Ordinal)
            .ThenBy(static tuple => tuple.Quantity)
            .ToList();
        var commanderTuples = commanders
            .Select(static commander => (
                commander.Position,
                commander.Role,
                Oracle: Key(commander.OracleCardId),
                Print: commander.CatalogPrintId is { } print ? Key(print) : null,
                Designation: Key(commander.CommanderDesignationId)))
            .OrderBy(static tuple => tuple.Position)
            .ThenBy(static tuple => tuple.Role, StringComparer.Ordinal)
            .ThenBy(static tuple => tuple.Oracle, StringComparer.Ordinal)
            .ThenBy(static tuple => tuple.Print, StringComparer.Ordinal)
            .ThenBy(static tuple => tuple.Designation, StringComparer.Ordinal)
            .ToList();

        using var buffer = new MemoryStream();
        using (var writer = new Utf8JsonWriter(buffer))
        {
            writer.WriteStartArray();
            writer.WriteStringValue(Version);
            writer.WriteStartArray();
            foreach (var (section, oracle, print, quantity) in entryTuples)
            {
                writer.WriteStartArray();
                writer.WriteStringValue(section);
                writer.WriteStringValue(oracle);
                WriteNullable(writer, print);
                writer.WriteNumberValue(quantity);
                writer.WriteEndArray();
            }

            writer.WriteEndArray();
            writer.WriteStartArray();
            foreach (var (position, role, oracle, print, designation) in commanderTuples)
            {
                writer.WriteStartArray();
                writer.WriteNumberValue(position);
                writer.WriteStringValue(role);
                writer.WriteStringValue(oracle);
                WriteNullable(writer, print);
                writer.WriteStringValue(designation);
                writer.WriteEndArray();
            }

            writer.WriteEndArray();
            writer.WriteEndArray();
        }

        return buffer.ToArray();
    }

    /// <summary>A GUID as PostgreSQL writes a <c>uuid</c>: lowercase, hyphenated.</summary>
    public static string Key(Guid id) => id.ToString("D", CultureInfo.InvariantCulture);

    private static void WriteNullable(Utf8JsonWriter writer, string? value)
    {
        if (value is null)
        {
            writer.WriteNullValue();
        }
        else
        {
            writer.WriteStringValue(value);
        }
    }
}
