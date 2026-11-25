using Grimoire.Server.Features.Analytics.Internal.Jobs;
using Grimoire.Server.Features.Analytics.Internal.Persistence;
using Grimoire.Server.Features.Collection.Contracts;
using Grimoire.Server.Features.Operations.Contracts;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace Grimoire.Server.Features.Analytics.Internal.Capture;

/// <summary>
/// The capture registrations. <see cref="AddAnalyticsCapture"/> registers the capture
/// service, the retry enqueue, and the <c>analytics.snapshot_capture</c> kind and its handler,
/// in every mode, so the worker can run the retry and the dashboard can capture.
/// <see cref="AddAnalyticsCaptureSubscriber"/> also attaches the collection observer, which
/// makes every collection change write a snapshot. Both register once, however often they
/// are called, so a test host may register them before the feature module does.
/// </summary>
internal static class AnalyticsCaptureRegistration
{
    public static IServiceCollection AddAnalyticsCapture(this IServiceCollection services)
    {
        ArgumentNullException.ThrowIfNull(services);

        if (services.Any(static descriptor =>
                descriptor.ServiceType == typeof(IAnalyticsSnapshotCapture) &&
                descriptor.ImplementationType == typeof(AnalyticsSnapshotCapture)))
        {
            return services;
        }

        services.AddAnalyticsPersistence();
        services.TryAddSingleton<IAnalyticsCaptureFaults, NoAnalyticsCaptureFaults>();
        services.AddSingleton<IAnalyticsSnapshotCapture, AnalyticsSnapshotCapture>();
        services.AddSingleton<AnalyticsSnapshotRetryEnqueuer>();
        services.AddJobKind<AnalyticsSnapshotCaptureJobArgs, AnalyticsSnapshotCaptureJobHandler>(AnalyticsSnapshotCaptureJobs.Kind);
        return services;
    }

    public static IServiceCollection AddAnalyticsCaptureSubscriber(this IServiceCollection services)
    {
        ArgumentNullException.ThrowIfNull(services);

        services.AddAnalyticsCapture();
        if (!services.Any(static descriptor =>
                descriptor.ServiceType == typeof(ICollectionMutationObserver) &&
                descriptor.ImplementationType == typeof(AnalyticsCaptureSubscriber)))
        {
            services.AddSingleton<ICollectionMutationObserver, AnalyticsCaptureSubscriber>();
        }

        return services;
    }
}
