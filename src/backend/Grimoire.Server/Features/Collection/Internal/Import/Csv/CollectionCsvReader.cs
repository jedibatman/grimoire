using System.Diagnostics.CodeAnalysis;
using System.Text;

namespace Grimoire.Server.Features.Collection.Internal.Import.Csv;

/// <summary>One CSV record: the 1-based line it starts on and its fields in order.</summary>
internal sealed record CollectionCsvRecord(int LineNumber, IReadOnlyList<string> Fields);

/// <summary>
/// A single forward pass over comma-delimited RFC 4180 text. It reads quoted fields, doubled
/// quotes inside a quoted field, and line breaks inside a quoted field; it ends a record at
/// <c>\r\n</c>, <c>\n</c>, or <c>\r</c>; it skips a leading byte-order mark and blank records.
/// It is lenient in two places RFC 4180 leaves undefined: a quote inside an unquoted field
/// and text after a closing quote are kept as literal characters. A quoted field that never
/// closes stops the reader and sets <see cref="UnterminatedQuoteLine"/>. It uses no regular
/// expressions and never backtracks, so its time is linear in the text's length.
/// </summary>
internal sealed class CollectionCsvReader
{
    private const char Delimiter = ',';
    private const char Quote = '"';
    private const char ByteOrderMark = '﻿';

    private readonly string _text;
    private readonly StringBuilder _field = new();
    private int _position;
    private int _line = 1;

    public CollectionCsvReader(string text)
    {
        ArgumentNullException.ThrowIfNull(text);
        _text = text;
        _position = text.Length > 0 && text[0] == ByteOrderMark ? 1 : 0;
    }

    /// <summary>The line on which an unterminated quoted field's record starts, once read.</summary>
    public int? UnterminatedQuoteLine { get; private set; }

    /// <summary>
    /// Reads the next non-blank record. False at the end of the text, or when a quoted field
    /// never closes (then <see cref="UnterminatedQuoteLine"/> is set).
    /// </summary>
    public bool TryRead([NotNullWhen(true)] out CollectionCsvRecord? record)
    {
        record = null;
        if (UnterminatedQuoteLine is not null)
        {
            return false;
        }

        while (_position < _text.Length && IsBreak(_text[_position]))
        {
            ConsumeBreak();
        }

        if (_position >= _text.Length)
        {
            return false;
        }

        var startLine = _line;
        var fields = new List<string>();
        var inQuotes = false;
        var atFieldStart = true;
        _field.Clear();

        while (true)
        {
            if (_position >= _text.Length)
            {
                if (inQuotes)
                {
                    UnterminatedQuoteLine = startLine;
                    return false;
                }

                fields.Add(TakeField());
                record = new CollectionCsvRecord(startLine, fields);
                return true;
            }

            var character = _text[_position];
            if (inQuotes)
            {
                if (character == Quote)
                {
                    if (_position + 1 < _text.Length && _text[_position + 1] == Quote)
                    {
                        _field.Append(Quote);
                        _position += 2;
                    }
                    else
                    {
                        inQuotes = false;
                        _position++;
                    }
                }
                else if (IsBreak(character))
                {
                    AppendBreak();
                }
                else
                {
                    _field.Append(character);
                    _position++;
                }

                continue;
            }

            if (character == Delimiter)
            {
                fields.Add(TakeField());
                atFieldStart = true;
                _position++;
            }
            else if (IsBreak(character))
            {
                ConsumeBreak();
                fields.Add(TakeField());
                record = new CollectionCsvRecord(startLine, fields);
                return true;
            }
            else if (character == Quote && atFieldStart)
            {
                inQuotes = true;
                atFieldStart = false;
                _position++;
            }
            else
            {
                _field.Append(character);
                atFieldStart = false;
                _position++;
            }
        }
    }

    private static bool IsBreak(char character) => character is '\r' or '\n';

    private string TakeField()
    {
        var value = _field.Length == 0 ? string.Empty : _field.ToString();
        _field.Clear();
        return value;
    }

    /// <summary>Skips one record end, <c>\r\n</c> counting as one.</summary>
    private void ConsumeBreak()
    {
        if (_text[_position] == '\r' && _position + 1 < _text.Length && _text[_position + 1] == '\n')
        {
            _position++;
        }

        _position++;
        _line++;
    }

    /// <summary>Keeps a line break inside a quoted field as written, <c>\r\n</c> counting as one line.</summary>
    private void AppendBreak()
    {
        var start = _position;
        ConsumeBreak();
        _field.Append(_text, start, _position - start);
    }
}
