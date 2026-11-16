namespace Grimoire.Server.Configuration;

/// <summary>
/// A feature refused its own configuration with a fixed process-failure reason, such as
/// <c>target_client_manifest_invalid</c>. The process failure reporter writes
/// <see cref="Reason"/> as the run's reason. The message names the setting class and the
/// problem, never a configured value.
/// </summary>
internal sealed class TargetConfigurationRefusedException(string reason, string message) :
    InvalidOperationException(message)
{
    public string Reason { get; } = reason;
}
