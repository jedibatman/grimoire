namespace Grimoire.Server.Configuration;

public sealed class TargetOptions
{
    public const string SectionName = "Target";

    public BootstrapPrincipalOptions BootstrapPrincipal { get; set; } = new();
}

public sealed class BootstrapPrincipalOptions
{
    public bool Enabled { get; set; }

    public string Subject { get; set; } = "local-development";

    public string DisplayName { get; set; } = "Local Developer";
}
