using System.Buffers;
using System.Collections.Immutable;
using System.Globalization;
using System.Text;

namespace Grimoire.GameRules.Canonical;

/// <summary>A value that writes itself as one canonical JSON object.</summary>
internal interface ICanonicalRecord
{
    void WriteCanonical(CanonicalWriter writer);
}

/// <summary>
/// The forward-only writer of the <c>canonical-json-sha256-v1</c> form: UTF-8 JSON with no
/// whitespace; record fields in declared order; keyed collections and maps in ordinal key order;
/// integers as signed 64-bit decimal text; only <c>"</c>, <c>\</c>, and U+0000 to U+001F escaped
/// (as <c>\"</c>, <c>\\</c>, and lowercase <c>\u00xx</c>); instants as UTC
/// <c>yyyy-MM-ddTHH:mm:ss.fffffffZ</c>; dates as <c>yyyy-MM-dd</c>; absent values as <c>null</c>.
/// A string that is not valid UTF-16 is refused.
/// </summary>
public sealed class CanonicalWriter
{
    private const string InstantFormat = "yyyy-MM-dd'T'HH:mm:ss.fffffff'Z'";
    private const string DateFormat = "yyyy-MM-dd";
    private const string HexDigits = "0123456789abcdef";

    private readonly ArrayBufferWriter<byte> buffer = new();
    private readonly ImmutableArray<string>.Builder fieldNames = ImmutableArray.CreateBuilder<string>();
    private readonly ImmutableArray<int>.Builder objectStarts = ImmutableArray.CreateBuilder<int>();
    private readonly bool refuseInvalidText;
    private bool needsSeparator;

    /// <param name="refuseInvalidText">
    /// True to throw on a string that is not valid UTF-16; false to skip the bad code unit and set
    /// <see cref="HasInvalidText"/>, so an entry point can report the input instead of throwing.
    /// </param>
    internal CanonicalWriter(bool refuseInvalidText = true)
    {
        this.refuseInvalidText = refuseInvalidText;
    }

    internal ReadOnlySpan<byte> WrittenSpan => buffer.WrittenSpan;

    /// <summary>True when a string that is not valid UTF-16 was written in the lenient mode; such bytes are never hashed.</summary>
    internal bool HasInvalidText { get; private set; }

    /// <summary>True when every string the record writes is valid UTF-16.</summary>
    internal static bool IsValidText(ICanonicalRecord record)
    {
        var writer = new CanonicalWriter(refuseInvalidText: false);
        record.WriteCanonical(writer);
        return !writer.HasInvalidText;
    }

    /// <summary>True when the string is null or valid UTF-16: every surrogate is part of a pair.</summary>
    internal static bool IsValidText(string? value)
    {
        var remaining = value.AsSpan();
        while (!remaining.IsEmpty)
        {
            if (Rune.DecodeFromUtf16(remaining, out _, out var consumed) != OperationStatus.Done)
            {
                return false;
            }

            remaining = remaining[consumed..];
        }

        return true;
    }

    /// <summary>Returns the canonical UTF-8 bytes of one value.</summary>
    /// <exception cref="ArgumentException">A string in the value is not valid UTF-16.</exception>
    public static byte[] Write(RulesValue value)
    {
        ArgumentNullException.ThrowIfNull(value);
        var writer = new CanonicalWriter();
        value.WriteTo(writer);
        return writer.WrittenSpan.ToArray();
    }

    internal static byte[] BytesOf(ICanonicalRecord record)
    {
        var writer = new CanonicalWriter();
        record.WriteCanonical(writer);
        return writer.WrittenSpan.ToArray();
    }

    internal CanonicalWriter BeginObject()
    {
        BeginValue();
        WriteByte((byte)'{');
        objectStarts.Add(fieldNames.Count);
        needsSeparator = false;
        return this;
    }

    internal CanonicalWriter EndObject()
    {
        WriteByte((byte)'}');
        var start = objectStarts[^1];
        objectStarts.RemoveAt(objectStarts.Count - 1);
        fieldNames.Count = start;
        needsSeparator = true;
        return this;
    }

    internal CanonicalWriter BeginArray()
    {
        BeginValue();
        WriteByte((byte)'[');
        needsSeparator = false;
        return this;
    }

    internal CanonicalWriter EndArray()
    {
        WriteByte((byte)']');
        needsSeparator = true;
        return this;
    }

    /// <summary>Writes a record field name; a name repeated in one object is a programming error.</summary>
    /// <exception cref="InvalidOperationException">The current object already has this field.</exception>
    internal CanonicalWriter Name(string name)
    {
        var start = objectStarts.Count == 0
            ? throw new InvalidOperationException("A field name was written outside an object.")
            : objectStarts[^1];
        for (var index = start; index < fieldNames.Count; index++)
        {
            if (string.Equals(fieldNames[index], name, StringComparison.Ordinal))
            {
                throw new InvalidOperationException("The field \"" + name + "\" was written twice in one object.");
            }
        }

        fieldNames.Add(name);
        WriteKey(name);
        return this;
    }

    internal void WriteString(string? value)
    {
        if (value is null)
        {
            WriteNull();
            return;
        }

        BeginValue();
        WriteQuoted(value);
        needsSeparator = true;
    }

    internal void WriteInteger(long value)
    {
        BeginValue();
        var span = buffer.GetSpan(20);
        if (!value.TryFormat(span, out var written, default, CultureInfo.InvariantCulture))
        {
            throw new InvalidOperationException("An integer did not fit its buffer.");
        }

        buffer.Advance(written);
        needsSeparator = true;
    }

    internal void WriteBoolean(bool value)
    {
        BeginValue();
        WriteAscii(value ? "true" : "false");
        needsSeparator = true;
    }

    internal void WriteNull()
    {
        BeginValue();
        WriteAscii("null");
        needsSeparator = true;
    }

    internal void WriteInstant(DateTimeOffset value) =>
        WriteString(value.ToUniversalTime().ToString(InstantFormat, CultureInfo.InvariantCulture));

    internal void WriteDate(DateOnly value) => WriteString(value.ToString(DateFormat, CultureInfo.InvariantCulture));

    internal void WriteValue(RulesValue? value)
    {
        if (value is null)
        {
            WriteNull();
            return;
        }

        value.WriteTo(this);
    }

    internal void WriteRecord(ICanonicalRecord? record)
    {
        if (record is null)
        {
            WriteNull();
            return;
        }

        record.WriteCanonical(this);
    }

    internal void WriteArray<T>(IEnumerable<T> items, Action<CanonicalWriter, T> writeItem)
    {
        BeginArray();
        foreach (var item in items)
        {
            writeItem(this, item);
        }

        EndArray();
    }

    internal void WriteStrings(ImmutableArray<string> values) =>
        WriteArray(values.IsDefault ? [] : values, static (writer, value) => writer.WriteString(value));

    internal void WriteRecords<T>(IEnumerable<T> records)
        where T : ICanonicalRecord => WriteArray(records, static (writer, record) => writer.WriteRecord(record));

    /// <summary>Writes a keyed collection as an object in ordinal key order.</summary>
    /// <exception cref="InvalidOperationException">The dictionary is not ordered ordinally.</exception>
    internal void WriteMap<T>(ImmutableSortedDictionary<string, T> entries, Action<CanonicalWriter, T> writeValue)
    {
        if (!SortedKeyed.IsOrdinal(entries))
        {
            throw new InvalidOperationException("A keyed collection is not ordered by StringComparer.Ordinal.");
        }

        BeginValue();
        WriteByte((byte)'{');
        needsSeparator = false;
        foreach (var entry in entries)
        {
            WriteKey(entry.Key);
            writeValue(this, entry.Value);
        }

        WriteByte((byte)'}');
        needsSeparator = true;
    }

    internal CanonicalWriter Field(string name, string? value)
    {
        Name(name).WriteString(value);
        return this;
    }

    internal CanonicalWriter Field(string name, long value)
    {
        Name(name).WriteInteger(value);
        return this;
    }

    internal CanonicalWriter Field(string name, long? value)
    {
        Name(name);
        if (value is { } number)
        {
            WriteInteger(number);
        }
        else
        {
            WriteNull();
        }

        return this;
    }

    internal CanonicalWriter Field(string name, bool value)
    {
        Name(name).WriteBoolean(value);
        return this;
    }

    internal CanonicalWriter Field(string name, bool? value)
    {
        Name(name);
        if (value is { } flag)
        {
            WriteBoolean(flag);
        }
        else
        {
            WriteNull();
        }

        return this;
    }

    internal CanonicalWriter Field(string name, DateTimeOffset? value)
    {
        Name(name);
        if (value is { } instant)
        {
            WriteInstant(instant);
        }
        else
        {
            WriteNull();
        }

        return this;
    }

    internal CanonicalWriter Field(string name, DateOnly? value)
    {
        Name(name);
        if (value is { } date)
        {
            WriteDate(date);
        }
        else
        {
            WriteNull();
        }

        return this;
    }

    internal CanonicalWriter Field(string name, RulesValue? value)
    {
        Name(name).WriteValue(value);
        return this;
    }

    internal CanonicalWriter Field(string name, ICanonicalRecord? value)
    {
        Name(name).WriteRecord(value);
        return this;
    }

    internal CanonicalWriter Field(string name, ImmutableArray<string> values)
    {
        Name(name).WriteStrings(values);
        return this;
    }

    internal CanonicalWriter Field(string name, ImmutableArray<string>? values)
    {
        Name(name);
        if (values is { } present)
        {
            WriteStrings(present);
        }
        else
        {
            WriteNull();
        }

        return this;
    }

    internal CanonicalWriter Field(string name, ImmutableSortedDictionary<string, long> values)
    {
        Name(name).WriteMap(values, static (writer, value) => writer.WriteInteger(value));
        return this;
    }

    internal CanonicalWriter Field(string name, ImmutableSortedDictionary<string, string> values)
    {
        Name(name).WriteMap(values, static (writer, value) => writer.WriteString(value));
        return this;
    }

    internal CanonicalWriter FieldRecords<T>(string name, IEnumerable<T> records)
        where T : ICanonicalRecord
    {
        Name(name).WriteRecords(records);
        return this;
    }

    internal CanonicalWriter FieldRecords<T>(string name, ImmutableArray<T> records)
        where T : ICanonicalRecord
    {
        Name(name).WriteRecords(records.IsDefault ? [] : records);
        return this;
    }

    internal CanonicalWriter FieldRecords<T>(string name, ImmutableArray<T>? records)
        where T : ICanonicalRecord
    {
        if (records is { } present)
        {
            return FieldRecords(name, present);
        }

        Name(name).WriteNull();
        return this;
    }

    internal CanonicalWriter FieldMap<T>(string name, ImmutableSortedDictionary<string, T> entries, Action<CanonicalWriter, T> writeValue)
    {
        Name(name).WriteMap(entries, writeValue);
        return this;
    }

    internal CanonicalWriter FieldArray<T>(string name, IEnumerable<T> items, Action<CanonicalWriter, T> writeItem)
    {
        Name(name).WriteArray(items, writeItem);
        return this;
    }

    private void WriteKey(string key)
    {
        BeginValue();
        WriteQuoted(key);
        WriteByte((byte)':');
        needsSeparator = false;
    }

    private void BeginValue()
    {
        if (needsSeparator)
        {
            WriteByte((byte)',');
            needsSeparator = false;
        }
    }

    private void WriteQuoted(string value)
    {
        WriteByte((byte)'"');
        var remaining = value.AsSpan();
        while (!remaining.IsEmpty)
        {
            if (Rune.DecodeFromUtf16(remaining, out var rune, out var consumed) != OperationStatus.Done)
            {
                if (refuseInvalidText)
                {
                    throw new ArgumentException("A string is not valid UTF-16.", nameof(value));
                }

                HasInvalidText = true;
                remaining = remaining[Math.Max(consumed, 1)..];
                continue;
            }

            remaining = remaining[consumed..];
            switch (rune.Value)
            {
                case '"':
                    WriteAscii("\\\"");
                    break;
                case '\\':
                    WriteAscii("\\\\");
                    break;
                case < 0x20:
                    WriteAscii("\\u00");
                    WriteByte((byte)HexDigits[rune.Value >> 4]);
                    WriteByte((byte)HexDigits[rune.Value & 0xF]);
                    break;
                default:
                    var span = buffer.GetSpan(4);
                    buffer.Advance(rune.EncodeToUtf8(span));
                    break;
            }
        }

        WriteByte((byte)'"');
    }

    private void WriteAscii(string text)
    {
        var span = buffer.GetSpan(text.Length);
        for (var index = 0; index < text.Length; index++)
        {
            span[index] = (byte)text[index];
        }

        buffer.Advance(text.Length);
    }

    private void WriteByte(byte value)
    {
        buffer.GetSpan(1)[0] = value;
        buffer.Advance(1);
    }
}
