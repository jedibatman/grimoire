using System.Data.Common;
using Microsoft.EntityFrameworkCore.Diagnostics;

namespace Grimoire.Server.Infrastructure.Persistence;

/// <summary>
/// Rejects every EF Core command that <see cref="ReadOnlyCommandPolicy"/> does not
/// classify as a read, before the command reaches the server. It is the app-side
/// guard for a read-only context; the read-only PostgreSQL session and database
/// grants remain the backstop for anything a syntactic check cannot see.
/// <para>
/// <see cref="Instance"/> refuses every write for the life of the process, as the
/// legacy catalog context needs. <see cref="ForGate"/> builds the gate-aware variant
/// the platform and Accounts contexts use: it refuses writes only until the
/// <see cref="ITargetReadinessGate"/> opens, so nothing is written to a database the
/// target-database guard has not accepted.
/// </para>
/// </summary>
public sealed class ReadOnlyCommandInterceptor : DbCommandInterceptor
{
    private readonly ITargetReadinessGate? _gate;

    private ReadOnlyCommandInterceptor(ITargetReadinessGate? gate)
    {
        _gate = gate;
    }

    public static ReadOnlyCommandInterceptor Instance { get; } = new(null);

    public static ReadOnlyCommandInterceptor ForGate(ITargetReadinessGate gate)
    {
        ArgumentNullException.ThrowIfNull(gate);
        return new ReadOnlyCommandInterceptor(gate);
    }

    public override InterceptionResult<DbDataReader> ReaderExecuting(
        DbCommand command,
        CommandEventData eventData,
        InterceptionResult<DbDataReader> result)
    {
        Guard(command);
        return result;
    }

    public override ValueTask<InterceptionResult<DbDataReader>> ReaderExecutingAsync(
        DbCommand command,
        CommandEventData eventData,
        InterceptionResult<DbDataReader> result,
        CancellationToken cancellationToken = default)
    {
        Guard(command);
        return ValueTask.FromResult(result);
    }

    public override InterceptionResult<int> NonQueryExecuting(
        DbCommand command,
        CommandEventData eventData,
        InterceptionResult<int> result)
    {
        Guard(command);
        return result;
    }

    public override ValueTask<InterceptionResult<int>> NonQueryExecutingAsync(
        DbCommand command,
        CommandEventData eventData,
        InterceptionResult<int> result,
        CancellationToken cancellationToken = default)
    {
        Guard(command);
        return ValueTask.FromResult(result);
    }

    public override InterceptionResult<object> ScalarExecuting(
        DbCommand command,
        CommandEventData eventData,
        InterceptionResult<object> result)
    {
        Guard(command);
        return result;
    }

    public override ValueTask<InterceptionResult<object>> ScalarExecutingAsync(
        DbCommand command,
        CommandEventData eventData,
        InterceptionResult<object> result,
        CancellationToken cancellationToken = default)
    {
        Guard(command);
        return ValueTask.FromResult(result);
    }

    private void Guard(DbCommand command)
    {
        ArgumentNullException.ThrowIfNull(command);

        if (_gate is { IsOpen: true })
        {
            return;
        }

        if (!ReadOnlyCommandPolicy.IsRead(command.CommandText))
        {
            throw new ReadOnlyCommandRejectedException();
        }
    }
}

/// <summary>
/// Thrown when a read-only context is asked to run a command that is not a read.
/// The message never includes the command text.
/// </summary>
internal sealed class ReadOnlyCommandRejectedException() :
    InvalidOperationException("The read-only context rejected a command that is not a read.");

/// <summary>
/// The syntactic read rule for read-only contexts. A command is a read only when all
/// of these hold, outside comments, string literals, quoted identifiers, and
/// dollar-quoted bodies:
/// <list type="bullet">
/// <item>its first keyword is <c>SELECT</c> or <c>SHOW</c> (so <c>WITH</c> is refused:
/// a data-modifying CTE cannot be told apart without a full parser);</item>
/// <item>it contains no <c>;</c>, so it is exactly one statement;</item>
/// <item>it contains none of the words <c>INSERT</c>, <c>UPDATE</c>, <c>DELETE</c>,
/// <c>MERGE</c>, <c>INTO</c>, or <c>TRUNCATE</c>, which refuses <c>SELECT ... INTO</c>
/// and <c>FOR UPDATE</c> row locks.</item>
/// </list>
/// Unterminated comments, literals, or identifiers are refused. The rule fails closed:
/// a read it cannot classify is refused, never allowed.
/// </summary>
public static class ReadOnlyCommandPolicy
{
    private static readonly HashSet<string> ReadKeywords =
        new(["SELECT", "SHOW"], StringComparer.OrdinalIgnoreCase);

    private static readonly HashSet<string> ForbiddenWords =
        new(["INSERT", "UPDATE", "DELETE", "MERGE", "INTO", "TRUNCATE"], StringComparer.OrdinalIgnoreCase);

    public static bool IsRead(string? commandText)
    {
        if (string.IsNullOrWhiteSpace(commandText))
        {
            return false;
        }

        var text = commandText;
        string? firstWord = null;
        var index = 0;

        while (index < text.Length)
        {
            var current = text[index];
            var next = index + 1 < text.Length ? text[index + 1] : '\0';

            if (char.IsWhiteSpace(current))
            {
                index++;
            }
            else if (current == '-' && next == '-')
            {
                var lineEnd = text.IndexOf('\n', index);
                index = lineEnd < 0 ? text.Length : lineEnd + 1;
            }
            else if (current == '/' && next == '*')
            {
                if (!TrySkipBlockComment(text, ref index))
                {
                    return false;
                }
            }
            else if (current == '\'')
            {
                if (!TrySkipQuoted(text, ref index, '\'', backslashEscapes: false))
                {
                    return false;
                }
            }
            else if (current == '"')
            {
                if (!TrySkipQuoted(text, ref index, '"', backslashEscapes: false))
                {
                    return false;
                }
            }
            else if (current == '$')
            {
                if (!TrySkipDollar(text, ref index))
                {
                    return false;
                }
            }
            else if (current == ';')
            {
                return false;
            }
            else if (char.IsAsciiLetter(current) || current == '_')
            {
                var start = index;
                while (index < text.Length &&
                       (char.IsAsciiLetterOrDigit(text[index]) || text[index] is '_' or '$'))
                {
                    index++;
                }

                var word = text[start..index];
                if (word is "E" or "e" && index < text.Length && text[index] == '\'')
                {
                    if (!TrySkipQuoted(text, ref index, '\'', backslashEscapes: true))
                    {
                        return false;
                    }

                    continue;
                }

                firstWord ??= word;
                if (ForbiddenWords.Contains(word))
                {
                    return false;
                }
            }
            else
            {
                index++;
            }
        }

        return firstWord is not null && ReadKeywords.Contains(firstWord);
    }

    private static bool TrySkipBlockComment(string text, ref int index)
    {
        // PostgreSQL block comments nest.
        var depth = 0;
        while (index < text.Length)
        {
            if (text[index] == '/' && index + 1 < text.Length && text[index + 1] == '*')
            {
                depth++;
                index += 2;
            }
            else if (text[index] == '*' && index + 1 < text.Length && text[index + 1] == '/')
            {
                depth--;
                index += 2;
                if (depth == 0)
                {
                    return true;
                }
            }
            else
            {
                index++;
            }
        }

        return false;
    }

    private static bool TrySkipQuoted(
        string text,
        ref int index,
        char quote,
        bool backslashEscapes)
    {
        index++;
        while (index < text.Length)
        {
            var current = text[index];
            if (backslashEscapes && current == '\\')
            {
                index += 2;
            }
            else if (current == quote)
            {
                if (index + 1 < text.Length && text[index + 1] == quote)
                {
                    index += 2;
                }
                else
                {
                    index++;
                    return true;
                }
            }
            else
            {
                index++;
            }
        }

        return false;
    }

    private static bool TrySkipDollar(string text, ref int index)
    {
        var start = index;
        var cursor = index + 1;

        if (cursor < text.Length && char.IsAsciiDigit(text[cursor]))
        {
            // A positional parameter such as $1.
            while (cursor < text.Length && char.IsAsciiDigit(text[cursor]))
            {
                cursor++;
            }

            index = cursor;
            return true;
        }

        while (cursor < text.Length &&
               (char.IsAsciiLetterOrDigit(text[cursor]) || text[cursor] == '_'))
        {
            cursor++;
        }

        if (cursor >= text.Length || text[cursor] != '$' ||
            (cursor > start + 1 && char.IsAsciiDigit(text[start + 1])))
        {
            // Not a dollar-quote opener; skip the lone '$'.
            index = start + 1;
            return true;
        }

        var tag = text[start..(cursor + 1)];
        var close = text.IndexOf(tag, cursor + 1, StringComparison.Ordinal);
        if (close < 0)
        {
            return false;
        }

        index = close + tag.Length;
        return true;
    }
}
