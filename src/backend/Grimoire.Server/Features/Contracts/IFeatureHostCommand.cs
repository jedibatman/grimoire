using System.Reflection;
using Grimoire.Server.Infrastructure.Persistence;

namespace Grimoire.Server.Features.Contracts;

/// <summary>
/// A command a feature runs instead of any host, before a service container, configuration
/// binding, or database exists, such as the host-only <c>catalog-seed-refresh</c>. Like
/// <see cref="IFeatureModule"/>, each implementation lives beneath its feature's
/// <c>Internal</c> namespace and the composition root reaches it only through
/// <see cref="FeatureHostCommands"/>, so no feature implementation type is referenced outside
/// its feature.
/// </summary>
public interface IFeatureHostCommand
{
    /// <summary>The runtime mode this command runs; at most one command claims a mode.</summary>
    TargetRuntimeMode Mode { get; }

    /// <summary>Runs the command with the mode's own arguments; returns the process exit code.</summary>
    Task<int> RunAsync(IReadOnlyList<string> arguments, CancellationToken cancellationToken);
}

/// <summary>Discovers the <see cref="IFeatureHostCommand"/> implementations in the server assembly.</summary>
public static class FeatureHostCommands
{
    /// <summary>The command that claims <paramref name="mode"/>, or <see langword="null"/> when none does.</summary>
    public static IFeatureHostCommand? Find(TargetRuntimeMode mode)
    {
        var commands = typeof(IFeatureHostCommand)
            .Assembly
            .GetTypes()
            .Where(static type =>
                type is { IsClass: true, IsAbstract: false } &&
                typeof(IFeatureHostCommand).IsAssignableFrom(type))
            .OrderBy(static type => type.FullName, StringComparer.Ordinal)
            .Select(static type => (IFeatureHostCommand)Activator.CreateInstance(
                type,
                BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic,
                binder: null,
                args: null,
                culture: null)!)
            .Where(command => command.Mode == mode)
            .ToArray();

        return commands.Length switch
        {
            0 => null,
            1 => commands[0],
            _ => throw new InvalidOperationException($"More than one feature host command claims the {mode} mode.")
        };
    }
}
