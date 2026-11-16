namespace Grimoire.Server.Infrastructure.Persistence.TargetDatabase;

/// <summary>
/// The <c>migrate</c> flags. They are parsed and removed before the host sees its
/// arguments, because the command-line configuration provider would otherwise read a
/// bare flag such as <c>--print-target-identity</c> as a key that swallows the next
/// argument.
/// </summary>
/// <param name="PrintIdentity">
/// <c>--print-target-identity</c>: the read-only preflight. It prints the server
/// identity and database name and runs nothing else.
/// </param>
/// <param name="AdoptExistingIdentity">
/// <c>--adopt-existing-identity &lt;server-identity&gt;:&lt;database&gt;</c>: verify
/// existing adopted tables and stamp the marker <c>adopted</c>.
/// </param>
/// <param name="RestampTargetMarker">
/// <c>--restamp-target-marker &lt;server-identity&gt;:&lt;database&gt;</c>: record a
/// restored database's new identity on its existing marker.
/// </param>
public sealed record TargetMigrationArguments(
    bool PrintIdentity,
    TargetDatabaseIdentity? AdoptExistingIdentity,
    TargetDatabaseIdentity? RestampTargetMarker)
{
    public const string PrintIdentityFlag = "--print-target-identity";
    public const string AdoptExistingIdentityFlag = "--adopt-existing-identity";
    public const string RestampTargetMarkerFlag = "--restamp-target-marker";

    public static TargetMigrationArguments None { get; } = new(false, null, null);

    /// <summary>The identity the run's opt-in names, if it carries one.</summary>
    public TargetDatabaseIdentity? OptInIdentity => AdoptExistingIdentity ?? RestampTargetMarker;

    /// <summary>
    /// Splits <c>migrate</c>'s own flags from the host arguments. Each flag may appear
    /// once; the preflight takes no other flag, and adoption and re-stamping exclude
    /// each other.
    /// </summary>
    public static TargetMigrationArguments Parse(
        IReadOnlyList<string> arguments,
        out string[] hostArguments)
    {
        ArgumentNullException.ThrowIfNull(arguments);

        var printIdentity = false;
        TargetDatabaseIdentity? adopt = null;
        TargetDatabaseIdentity? restamp = null;
        var remaining = new List<string>(arguments.Count);

        for (var index = 0; index < arguments.Count; index++)
        {
            var argument = arguments[index];
            var (flag, inlineValue) = SplitFlag(argument);

            switch (flag)
            {
                case PrintIdentityFlag:
                    if (inlineValue is not null || printIdentity)
                    {
                        throw Usage($"{PrintIdentityFlag} takes no value and may appear once.");
                    }

                    printIdentity = true;
                    break;
                case AdoptExistingIdentityFlag:
                    if (adopt is not null)
                    {
                        throw Usage($"{AdoptExistingIdentityFlag} may appear once.");
                    }

                    adopt = ReadIdentity(flag, inlineValue, arguments, ref index);
                    break;
                case RestampTargetMarkerFlag:
                    if (restamp is not null)
                    {
                        throw Usage($"{RestampTargetMarkerFlag} may appear once.");
                    }

                    restamp = ReadIdentity(flag, inlineValue, arguments, ref index);
                    break;
                default:
                    remaining.Add(argument);
                    break;
            }
        }

        if (adopt is not null && restamp is not null)
        {
            throw Usage(
                $"{AdoptExistingIdentityFlag} and {RestampTargetMarkerFlag} cannot be combined.");
        }

        if (printIdentity && (adopt is not null || restamp is not null))
        {
            throw Usage($"{PrintIdentityFlag} cannot be combined with another migrate flag.");
        }

        hostArguments = [.. remaining];
        return printIdentity || adopt is not null || restamp is not null
            ? new TargetMigrationArguments(printIdentity, adopt, restamp)
            : None;
    }

    private static (string Flag, string? InlineValue) SplitFlag(string argument)
    {
        var separator = argument.IndexOf('=', StringComparison.Ordinal);
        return separator < 0
            ? (argument, null)
            : (argument[..separator], argument[(separator + 1)..]);
    }

    private static TargetDatabaseIdentity ReadIdentity(
        string flag,
        string? inlineValue,
        IReadOnlyList<string> arguments,
        ref int index)
    {
        var value = inlineValue;
        if (value is null)
        {
            if (index + 1 >= arguments.Count || arguments[index + 1].StartsWith('-'))
            {
                throw Usage($"{flag} requires a <server-identity>:<database> value.");
            }

            value = arguments[++index];
        }

        return TargetDatabaseIdentity.TryParse(value, out var identity)
            ? identity
            : throw Usage($"{flag} requires a <server-identity>:<database> value.");
    }

    /// <summary>
    /// Refuses <c>migrate</c>'s flags in any other mode, where they would otherwise be
    /// passed to the host as configuration keys and silently ignored. It matches every
    /// spelling the command-line configuration provider reads as a key: <c>--name</c>,
    /// <c>-name</c>, <c>/name</c>, or a bare <c>name=value</c>, in any case.
    /// </summary>
    public static void RequireNoneOutsideMigrate(TargetRuntimeMode mode, IReadOnlyList<string> arguments)
    {
        ArgumentNullException.ThrowIfNull(arguments);

        if (mode == TargetRuntimeMode.Migrate)
        {
            return;
        }

        foreach (var argument in arguments)
        {
            if (MigrateFlagNamed(argument) is { } flag)
            {
                throw Usage($"{flag} applies only to migrate.");
            }
        }
    }

    /// <summary>
    /// The canonical flag <paramref name="argument"/> names as a configuration key, or
    /// <c>null</c>. A value-only argument (no prefix and no <c>=</c>) names no key.
    /// </summary>
    private static string? MigrateFlagNamed(string argument)
    {
        string key;
        if (argument.StartsWith("--", StringComparison.Ordinal))
        {
            key = argument[2..];
        }
        else if (argument.StartsWith('-') || argument.StartsWith('/'))
        {
            key = argument[1..];
        }
        else if (argument.Contains('=', StringComparison.Ordinal))
        {
            key = argument;
        }
        else
        {
            return null;
        }

        var separator = key.IndexOf('=', StringComparison.Ordinal);
        if (separator >= 0)
        {
            key = key[..separator];
        }

        return new[] { PrintIdentityFlag, AdoptExistingIdentityFlag, RestampTargetMarkerFlag }
            .FirstOrDefault(flag => string.Equals(flag[2..], key.Trim(), StringComparison.OrdinalIgnoreCase));
    }

    private static TargetUsageException Usage(string message)
    {
        return new TargetUsageException(message);
    }
}

/// <summary>
/// A command-line usage error. Its message names only flags, never a value, and the
/// process boundary reports it as <c>target_configuration_invalid</c> in every mode.
/// </summary>
public sealed class TargetUsageException(string message) : InvalidOperationException(message);
