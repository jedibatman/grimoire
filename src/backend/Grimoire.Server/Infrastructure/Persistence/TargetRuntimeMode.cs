namespace Grimoire.Server.Infrastructure.Persistence;

public enum TargetRuntimeMode
{
    Web,
    Migrate,
    InspectLegacy
}

public static class TargetRuntimeModeParser
{
    public static TargetRuntimeMode Parse(IReadOnlyList<string> arguments)
    {
        ArgumentNullException.ThrowIfNull(arguments);

        if (arguments.Count == 0 || arguments[0].StartsWith('-'))
        {
            return TargetRuntimeMode.Web;
        }

        if (arguments[0].Equals("web", StringComparison.OrdinalIgnoreCase))
        {
            return TargetRuntimeMode.Web;
        }

        if (arguments[0].Equals("migrate", StringComparison.OrdinalIgnoreCase))
        {
            return TargetRuntimeMode.Migrate;
        }

        if (arguments[0].Equals("inspect-legacy", StringComparison.OrdinalIgnoreCase))
        {
            return TargetRuntimeMode.InspectLegacy;
        }

        throw new InvalidOperationException(
            "The first positional argument must be web, migrate, or inspect-legacy.");
    }

    public static string[] HostArguments(IReadOnlyList<string> arguments)
    {
        ArgumentNullException.ThrowIfNull(arguments);

        if (arguments.Count == 0 || arguments[0].StartsWith('-'))
        {
            return [.. arguments];
        }

        _ = Parse(arguments);
        return [.. arguments.Skip(1)];
    }
}
