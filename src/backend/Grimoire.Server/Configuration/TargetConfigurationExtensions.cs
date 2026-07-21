using Microsoft.Extensions.Options;

namespace Grimoire.Server.Configuration;

internal static class TargetConfigurationExtensions
{
    public static IServiceCollection AddTargetConfiguration(
        this IServiceCollection services,
        IConfiguration configuration)
    {
        services.AddSingleton<IValidateOptions<TargetOptions>, TargetOptionsValidator>();
        services
            .AddOptions<TargetOptions>()
            .Bind(configuration.GetRequiredSection(TargetOptions.SectionName))
            .ValidateOnStart();

        return services;
    }
}
