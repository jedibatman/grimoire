using Microsoft.Extensions.Options;

namespace Grimoire.Server.Features.Playtesting.Internal.Sessions;

/// <summary>
/// How long a session lives: <c>Playtesting:IdleTimeout</c> since the owner's last request
/// that found it, and <c>Playtesting:MaxLifetime</c> since it started. Each is bounded to
/// <see cref="Minimum"/> through <see cref="Maximum"/>, and the host refuses to start outside
/// the bounds.
/// </summary>
internal sealed class PlaytestSessionOptions
{
    public const string SectionName = "Playtesting";

    /// <summary>The shortest allowed idle timeout or lifetime.</summary>
    public static readonly TimeSpan Minimum = TimeSpan.FromMinutes(1);

    /// <summary>The longest allowed idle timeout or lifetime.</summary>
    public static readonly TimeSpan Maximum = TimeSpan.FromHours(24);

    /// <summary>Time since the last request that found the session before it expires.</summary>
    public TimeSpan IdleTimeout { get; set; } = TimeSpan.FromHours(2);

    /// <summary>Time since the session started before it expires, however recently it was used.</summary>
    public TimeSpan MaxLifetime { get; set; } = TimeSpan.FromHours(12);
}

/// <summary>Refuses an idle timeout or lifetime outside the bounds.</summary>
internal sealed class PlaytestSessionOptionsValidator : IValidateOptions<PlaytestSessionOptions>
{
    public ValidateOptionsResult Validate(string? name, PlaytestSessionOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);

        var failures = new List<string>();
        AddIfOutOfBounds(failures, nameof(PlaytestSessionOptions.IdleTimeout), options.IdleTimeout);
        AddIfOutOfBounds(failures, nameof(PlaytestSessionOptions.MaxLifetime), options.MaxLifetime);

        return failures.Count == 0 ? ValidateOptionsResult.Success : ValidateOptionsResult.Fail(failures);
    }

    private static void AddIfOutOfBounds(List<string> failures, string key, TimeSpan value)
    {
        if (value < PlaytestSessionOptions.Minimum || value > PlaytestSessionOptions.Maximum)
        {
            failures.Add(
                $"{PlaytestSessionOptions.SectionName}:{key} must be between {PlaytestSessionOptions.Minimum:c} " +
                $"and {PlaytestSessionOptions.Maximum:c}.");
        }
    }
}
