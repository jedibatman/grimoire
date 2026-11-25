using System.Globalization;

namespace Grimoire.Server.Features.Playtesting.Internal.Commands;

/// <summary>The exit codes both ingest commands answer.</summary>
internal static class PlaytestIngestExitCodes
{
    /// <summary>The ruleset or snapshot was stored completed.</summary>
    public const int Completed = 0;

    /// <summary><c>rules-ingest</c> stored failed provenance.</summary>
    public const int Failed = 1;

    /// <summary>A usage, input, validation, or duplicate error; nothing was written.</summary>
    public const int Invalid = 2;

    /// <summary>A shape the command depends on is absent or incompatible; nothing was read or written.</summary>
    public const int Unavailable = 3;
}

/// <summary>
/// The <c>rules-ingest</c> arguments:
/// <c>(--file &lt;name&gt; | --url &lt;https-url&gt;) [--rules-version &lt;v&gt;] [--effective-date &lt;yyyy-mm-dd&gt;]</c>,
/// each value also as <c>--option=value</c>. The URL scheme is checked by the command, so an
/// <c>http</c> URL is a refusal it reports, not a usage error. A usage error names only the
/// command and the flag, never a value, and the record never prints its values.
/// </summary>
internal sealed record RulesIngestArguments(string? File, Uri? Url, string? RulesVersion, DateOnly? EffectiveDate)
{
    public const string Command = "rules-ingest";
    public const string FileOption = "--file";
    public const string UrlOption = "--url";
    public const string RulesVersionOption = "--rules-version";
    public const string EffectiveDateOption = "--effective-date";

    /// <summary>The longest stored rules version (<c>character varying(255)</c>).</summary>
    public const int MaxRulesVersionLength = 255;

    /// <summary><c>file</c> or <c>url</c>, as the ruleset's <c>source_kind</c> stores it.</summary>
    public string SourceKind => Url is null ? "file" : "url";

    public static bool TryParse(IReadOnlyList<string> arguments, out RulesIngestArguments? parsed, out string error)
    {
        ArgumentNullException.ThrowIfNull(arguments);

        parsed = null;
        if (!PlaytestIngestArgumentReader.TryRead(
                Command,
                arguments,
                [FileOption, UrlOption, RulesVersionOption, EffectiveDateOption],
                out var values,
                out error))
        {
            return false;
        }

        values.TryGetValue(FileOption, out var file);
        values.TryGetValue(UrlOption, out var urlText);
        if ((file is null) == (urlText is null))
        {
            error = $"{Command} requires exactly one of {FileOption} <name> and {UrlOption} <https-url>.";
            return false;
        }

        if (file is not null && string.IsNullOrWhiteSpace(file))
        {
            error = $"{Command} {FileOption} requires a file name.";
            return false;
        }

        Uri? url = null;
        if (urlText is not null && !Uri.TryCreate(urlText, UriKind.Absolute, out url))
        {
            error = $"{Command} {UrlOption} requires an absolute URL.";
            return false;
        }

        values.TryGetValue(RulesVersionOption, out var rulesVersion);
        if (rulesVersion is not null &&
            (string.IsNullOrWhiteSpace(rulesVersion) ||
             rulesVersion.Length > MaxRulesVersionLength ||
             !PlaytestIngestText.IsStorable(rulesVersion)))
        {
            error = $"{Command} {RulesVersionOption} requires a version of 1 to {MaxRulesVersionLength} characters.";
            return false;
        }

        DateOnly? effectiveDate = null;
        if (values.TryGetValue(EffectiveDateOption, out var dateText))
        {
            if (!PlaytestIngestText.TryParseDate(dateText, out var date))
            {
                error = $"{Command} {EffectiveDateOption} requires a date as yyyy-mm-dd.";
                return false;
            }

            effectiveDate = date;
        }

        parsed = new RulesIngestArguments(file, url, rulesVersion, effectiveDate);
        error = string.Empty;
        return true;
    }

    /// <summary>The file name, URL, and version are never printed, even when the record is.</summary>
    public override string ToString() => nameof(RulesIngestArguments);
}

/// <summary>
/// The <c>banlist-ingest</c> arguments: <c>--file &lt;name&gt;</c>, also as
/// <c>--file=&lt;name&gt;</c>. A usage error names only the command and the flag.
/// </summary>
internal sealed record BanlistIngestArguments(string File)
{
    public const string Command = "banlist-ingest";
    public const string FileOption = "--file";

    public static bool TryParse(IReadOnlyList<string> arguments, out BanlistIngestArguments? parsed, out string error)
    {
        ArgumentNullException.ThrowIfNull(arguments);

        parsed = null;
        if (!PlaytestIngestArgumentReader.TryRead(Command, arguments, [FileOption], out var values, out error))
        {
            return false;
        }

        if (!values.TryGetValue(FileOption, out var file) || string.IsNullOrWhiteSpace(file))
        {
            error = $"{Command} requires {FileOption} <name>.";
            return false;
        }

        parsed = new BanlistIngestArguments(file);
        error = string.Empty;
        return true;
    }

    /// <summary>The file name is never printed, even when the record is.</summary>
    public override string ToString() => nameof(BanlistIngestArguments);
}

/// <summary>Reads <c>--option value</c> and <c>--option=value</c> pairs for one command.</summary>
internal static class PlaytestIngestArgumentReader
{
    public static bool TryRead(
        string command,
        IReadOnlyList<string> arguments,
        IReadOnlyCollection<string> options,
        out Dictionary<string, string> values,
        out string error)
    {
        values = new Dictionary<string, string>(StringComparer.Ordinal);
        for (var index = 0; index < arguments.Count; index++)
        {
            var argument = arguments[index] ?? string.Empty;
            var separator = argument.IndexOf('=', StringComparison.Ordinal);
            var option = argument.StartsWith("--", StringComparison.Ordinal) && separator >= 0 ? argument[..separator] : argument;
            if (!options.Contains(option))
            {
                error = argument.StartsWith('-')
                    ? $"{command} does not accept {SafeOption(option)}; it accepts {string.Join(", ", options)}."
                    : $"{command} does not accept positional arguments; it accepts {string.Join(", ", options)}.";
                return false;
            }

            string value;
            if (separator >= 0 && option.Length == separator)
            {
                value = argument[(separator + 1)..];
            }
            else if (index + 1 < arguments.Count && !(arguments[index + 1] ?? string.Empty).StartsWith("--", StringComparison.Ordinal))
            {
                value = arguments[++index] ?? string.Empty;
            }
            else
            {
                error = $"{command} {option} requires a value.";
                return false;
            }

            if (!values.TryAdd(option, value))
            {
                error = $"{command} {option} is given more than once.";
                return false;
            }
        }

        error = string.Empty;
        return true;
    }

    /// <summary>An unknown flag is named only when it looks like a flag name, never a value.</summary>
    private static string SafeOption(string option) =>
        option.Length <= 40 && option.Skip(1).All(static symbol => char.IsAsciiLetterOrDigit(symbol) || symbol == '-')
            ? option
            : "that option";
}

/// <summary>Shared checks on text the ingest commands store.</summary>
internal static class PlaytestIngestText
{
    /// <summary>A date written exactly as <c>yyyy-MM-dd</c>.</summary>
    public static bool TryParseDate(string? text, out DateOnly date) =>
        DateOnly.TryParseExact(text, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out date);

    /// <summary>Text PostgreSQL can store: no NUL character and no unpaired surrogate.</summary>
    public static bool IsStorable(string value)
    {
        ArgumentNullException.ThrowIfNull(value);

        for (var index = 0; index < value.Length; index++)
        {
            var symbol = value[index];
            if (symbol == '\0')
            {
                return false;
            }

            if (char.IsHighSurrogate(symbol))
            {
                if (index + 1 >= value.Length || !char.IsLowSurrogate(value[index + 1]))
                {
                    return false;
                }

                index++;
            }
            else if (char.IsLowSurrogate(symbol))
            {
                return false;
            }
        }

        return true;
    }
}
