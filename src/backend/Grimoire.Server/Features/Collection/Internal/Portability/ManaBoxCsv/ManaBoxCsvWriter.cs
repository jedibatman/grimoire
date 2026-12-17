using System.Buffers;
using System.Globalization;
using System.Text;
using Grimoire.Server.Features.Collection.Internal.Backup;
using Grimoire.Server.Features.Collection.Internal.Rules;

namespace Grimoire.Server.Features.Collection.Internal.Portability.ManaBoxCsv;

/// <summary>
/// One ManaBox CSV row: a group of written copies, or a part of one split at 5,000. The set
/// name and rarity are the print's catalog labels, null when the catalog has none; the finish
/// and condition are stored tokens the export writes; <paramref name="Added"/> is the group's
/// earliest <c>inserted_at</c> (UTC).
/// </summary>
internal sealed record ManaBoxCsvRow(
    string Name,
    string? SetCode,
    string? SetName,
    string? CollectorNumber,
    string Finish,
    string? Rarity,
    int Quantity,
    Guid ScryfallId,
    string Condition,
    DateTime Added);

/// <summary>
/// The ManaBox CSV export's bytes (design, ManaBox CSV Export): UTF-8 with no byte-order mark,
/// the list export header first, then one line per row, each ending with a line feed. A field
/// is quoted, with inner quotes doubled, only when it holds a comma, a quote, a carriage
/// return, or a line feed; nothing else is escaped or prefixed. The condition is the ManaBox
/// import's mapping inverted, so each of the six reads back as itself.
/// </summary>
internal static class ManaBoxCsvWriter
{
    public const string Header =
        "Name,Set code,Set name,Collector number,Foil,Rarity,Quantity,ManaBox ID,Scryfall ID,Purchase price," +
        "Misprint,Altered,Signed,Condition,Language,Proxy,Purchase price currency,Added";

    private const string False = "false";
    private const string English = "en";

    private static readonly Encoding Utf8 = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false, throwOnInvalidBytes: true);

    /// <summary>The stored finishes the export writes, as ManaBox's <c>Foil</c> values.</summary>
    private static readonly IReadOnlyDictionary<string, string> Foils = new Dictionary<string, string>(StringComparer.Ordinal)
    {
        [CollectionTokens.Nonfoil] = "normal",
        [CollectionTokens.Foil] = "foil",
        [CollectionTokens.Etched] = "etched"
    };

    /// <summary>The six stored conditions as ManaBox's Cardmarket grades: the import's mapping inverted.</summary>
    private static readonly IReadOnlyDictionary<string, string> Conditions = new Dictionary<string, string>(StringComparer.Ordinal)
    {
        ["mint"] = "mint",
        ["near_mint"] = "near_mint",
        ["light_played"] = "excellent",
        ["moderately_played"] = "good",
        ["heavily_played"] = "light_played",
        ["damaged"] = "played"
    };

    /// <summary>The finishes the export writes.</summary>
    public static IEnumerable<string> WrittenFinishes => Foils.Keys;

    /// <summary>The conditions the export writes.</summary>
    public static IEnumerable<string> WrittenConditions => Conditions.Keys;

    /// <summary>The whole file for <paramref name="rows"/>, in the order given.</summary>
    public static byte[] Write(IEnumerable<ManaBoxCsvRow> rows)
    {
        ArgumentNullException.ThrowIfNull(rows);

        var output = new ArrayBufferWriter<byte>();
        WriteHeader(output);
        foreach (var row in rows)
        {
            WriteRow(output, row);
        }

        return output.WrittenSpan.ToArray();
    }

    /// <summary>The header line and its line feed.</summary>
    public static void WriteHeader(IBufferWriter<byte> output)
    {
        ArgumentNullException.ThrowIfNull(output);

        WriteLine(output, Header);
    }

    /// <summary>One row's line and its line feed. A finish or condition the export does not write is a defect.</summary>
    public static void WriteRow(IBufferWriter<byte> output, ManaBoxCsvRow row)
    {
        ArgumentNullException.ThrowIfNull(output);
        ArgumentNullException.ThrowIfNull(row);

        var foil = Foils.TryGetValue(row.Finish, out var mappedFoil)
            ? mappedFoil
            : throw new ArgumentException("The ManaBox CSV export writes only nonfoil, foil, and etched copies.", nameof(row));
        var condition = Conditions.TryGetValue(row.Condition, out var mappedCondition)
            ? mappedCondition
            : throw new ArgumentException("The ManaBox CSV export writes only the six conditions.", nameof(row));

        var line = new StringBuilder();
        Append(line, row.Name);
        Append(line, row.SetCode);
        Append(line, row.SetName);
        Append(line, row.CollectorNumber);
        Append(line, foil);
        Append(line, row.Rarity);
        Append(line, row.Quantity.ToString(CultureInfo.InvariantCulture));
        Append(line, null);
        Append(line, CollectionBackupFormat.IdText(row.ScryfallId));
        Append(line, null);
        Append(line, False);
        Append(line, False);
        Append(line, False);
        Append(line, condition);
        Append(line, English);
        Append(line, False);
        Append(line, null);
        Append(line, CollectionBackupFormat.FormatTimestamp(row.Added), last: true);
        WriteLine(output, line.ToString());
    }

    private static void Append(StringBuilder line, string? value, bool last = false)
    {
        var text = value ?? string.Empty;
        if (text.AsSpan().IndexOfAny(",\"\r\n") >= 0)
        {
            line.Append('"').Append(text.Replace("\"", "\"\"", StringComparison.Ordinal)).Append('"');
        }
        else
        {
            line.Append(text);
        }

        if (!last)
        {
            line.Append(',');
        }
    }

    private static void WriteLine(IBufferWriter<byte> output, string line)
    {
        Utf8.GetBytes(line, output);
        output.Write("\n"u8);
    }
}
