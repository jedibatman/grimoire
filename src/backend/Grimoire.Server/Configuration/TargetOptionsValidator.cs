using Microsoft.Extensions.Options;

namespace Grimoire.Server.Configuration;

internal sealed class TargetOptionsValidator(IHostEnvironment environment) : IValidateOptions<TargetOptions>
{
    private const string BootstrapEnvironmentError =
        "Target:BootstrapPrincipal may be enabled only in the Development environment.";

    public ValidateOptionsResult Validate(string? name, TargetOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);

        if (options.BootstrapPrincipal.Enabled && !environment.IsDevelopment())
        {
            return ValidateOptionsResult.Fail(BootstrapEnvironmentError);
        }

        if (options.BootstrapPrincipal.Enabled &&
            string.IsNullOrWhiteSpace(options.BootstrapPrincipal.Subject))
        {
            return ValidateOptionsResult.Fail(
                "Target:BootstrapPrincipal:Subject is required when the bootstrap principal is enabled.");
        }

        return ValidateOptionsResult.Success;
    }
}
