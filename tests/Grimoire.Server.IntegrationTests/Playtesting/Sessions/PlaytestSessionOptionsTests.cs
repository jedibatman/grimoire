using Grimoire.Server.Features.Playtesting.Internal.Sessions;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Options;

namespace Grimoire.Server.IntegrationTests.Playtesting.Sessions;

/// <summary>
/// The idle timeout and lifetime options: two and twelve hours by default, each bounded to one
/// minute through 24 hours, with startup failing outside the bounds.
/// </summary>
public sealed class PlaytestSessionOptionsTests
{
    [Theory]
    [InlineData("Playtesting:IdleTimeout", "00:00:59")]
    [InlineData("Playtesting:IdleTimeout", "1.00:00:01")]
    [InlineData("Playtesting:IdleTimeout", "00:00:00")]
    [InlineData("Playtesting:MaxLifetime", "00:00:59")]
    [InlineData("Playtesting:MaxLifetime", "1.00:00:01")]
    [InlineData("Playtesting:MaxLifetime", "-01:00:00")]
    public async Task StartupFailsOutsideTheBounds(string key, string value)
    {
        using var host = BuildHost(new Dictionary<string, string?> { [key] = value });

        var failure = await Assert.ThrowsAsync<OptionsValidationException>(
            () => host.StartAsync(TestContext.Current.CancellationToken));

        Assert.Contains($"{key} must be between 00:01:00 and 1.00:00:00.", failure.Failures);
    }

    [Theory]
    [InlineData("00:01:00", "1.00:00:00")]
    [InlineData("1.00:00:00", "00:01:00")]
    public async Task StartupAcceptsTheBounds(string idleTimeout, string maxLifetime)
    {
        using var host = BuildHost(new Dictionary<string, string?>
        {
            ["Playtesting:IdleTimeout"] = idleTimeout,
            ["Playtesting:MaxLifetime"] = maxLifetime
        });

        await host.StartAsync(TestContext.Current.CancellationToken);
        var options = host.Services.GetRequiredService<IOptions<PlaytestSessionOptions>>().Value;
        var store = host.Services.GetRequiredService<IPlaytestSessionStore<FakeStoredState>>();
        await host.StopAsync(TestContext.Current.CancellationToken);

        Assert.Equal((TimeSpan.Parse(idleTimeout, null), TimeSpan.Parse(maxLifetime, null)), (options.IdleTimeout, options.MaxLifetime));
        Assert.IsType<PlaytestSessionStore<FakeStoredState>>(store);
    }

    [Fact]
    public void TheDefaultsAreTwoHoursIdleAndTwelveHoursInAll()
    {
        using var host = BuildHost([]);

        var options = host.Services.GetRequiredService<IOptions<PlaytestSessionOptions>>().Value;

        Assert.Equal((TimeSpan.FromHours(2), TimeSpan.FromHours(12)), (options.IdleTimeout, options.MaxLifetime));
    }

    private static IHost BuildHost(Dictionary<string, string?> settings)
    {
        var builder = Host.CreateEmptyApplicationBuilder(new HostApplicationBuilderSettings());
        builder.Configuration.AddInMemoryCollection(settings);
        builder.Services.AddLogging();
        builder.Services.AddPlaytestSessions();
        return builder.Build();
    }
}
