using System.Text.Json;

namespace Grimoire.Server.Features.Operations.Contracts;

/// <summary>
/// How a feature declares its job kinds and recurring schedules to Operations, from its own
/// module. Operations owns no product rules: the kinds, their partition keys, which kinds
/// administrators may retry and cancel, and the schedules all come from the declaring feature.
/// </summary>
public static class OperationsRegistration
{
    /// <summary>
    /// Declares <paramref name="kind"/>, run by <typeparamref name="THandler"/> (resolved in a
    /// fresh scope per attempt). Each kind is declared once.
    /// </summary>
    public static IServiceCollection AddJobKind<TArgs, THandler>(this IServiceCollection services, JobKind kind)
        where THandler : class, IJobHandler<TArgs>
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(kind);
        ArgumentException.ThrowIfNullOrWhiteSpace(kind.Kind);
        ArgumentException.ThrowIfNullOrWhiteSpace(kind.Queue);
        ArgumentOutOfRangeException.ThrowIfLessThan(kind.MaxAttempts, 1);

        services.AddSingleton(new JobKindRegistration(kind, typeof(TArgs), typeof(THandler)));
        services.AddScoped<THandler>();
        return services;
    }

    /// <summary>
    /// Declares a recurring schedule. The worker registers every declared schedule idempotently
    /// at start, as a UTC cron trigger with the <c>DoNothing</c> misfire instruction that fires
    /// the separate enqueue job, which enqueues through the ordinary partition rules.
    /// </summary>
    public static IServiceCollection AddJobSchedule(this IServiceCollection services, JobSchedule schedule)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(schedule);

        services.AddSingleton(schedule);
        return services;
    }
}

/// <summary>A declared job kind and the types that run it.</summary>
public sealed record JobKindRegistration(JobKind Kind, Type ArgsType, Type HandlerType);

/// <summary>
/// A recurring schedule (design Decision 6): a Quartz cron expression evaluated in UTC, and the
/// job it enqueues.
/// </summary>
/// <param name="Name">The stable schedule name; its trigger is <c>schedule-{Name}</c>.</param>
/// <param name="CronExpression">A Quartz cron expression, such as <c>0 30 0 * * ?</c>.</param>
/// <param name="Kind">The declared kind to enqueue.</param>
/// <param name="ArgsJson">The arguments, as <see cref="JobArgsJson"/> writes them.</param>
/// <param name="UniqueKey">The partition key, so a schedule fire reuses an incomplete job.</param>
public sealed record JobSchedule(
    string Name,
    string CronExpression,
    string Kind,
    string ArgsJson,
    string? UniqueKey)
{
    public static JobSchedule Create<TArgs>(
        string name,
        string cronExpression,
        string kind,
        TArgs args,
        string? uniqueKey)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        ArgumentException.ThrowIfNullOrWhiteSpace(cronExpression);
        ArgumentException.ThrowIfNullOrWhiteSpace(kind);

        return new JobSchedule(name, cronExpression, kind, JobArgsJson.Serialize(args), uniqueKey);
    }
}

/// <summary>
/// The one JSON form of job arguments: <c>snake_case</c> members, strict numbers, and
/// <c>required</c> members enforced, so a payload missing one is malformed.
/// </summary>
public static class JobArgsJson
{
    public static JsonSerializerOptions Options { get; } = CreateOptions();

    public static string Serialize<TArgs>(TArgs args) => JsonSerializer.Serialize(args, Options);

    private static JsonSerializerOptions CreateOptions()
    {
        var options = new JsonSerializerOptions(JsonSerializerDefaults.General)
        {
            PropertyNamingPolicy = JsonNamingPolicy.SnakeCaseLower,
            RespectNullableAnnotations = true,
            RespectRequiredConstructorParameters = true
        };
        options.MakeReadOnly(populateMissingResolver: true);
        return options;
    }
}
