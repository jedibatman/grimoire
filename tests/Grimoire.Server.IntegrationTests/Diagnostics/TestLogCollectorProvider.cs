using System.Collections.Concurrent;
using Microsoft.Extensions.Logging;

namespace Grimoire.Server.IntegrationTests.Diagnostics;

internal sealed class TestLogCollectorProvider : ILoggerProvider
{
    private readonly ConcurrentQueue<CapturedLogEntry> entries = new();

    public IReadOnlyList<CapturedLogEntry> Entries => [.. entries];

    public ILogger CreateLogger(string categoryName)
    {
        return new TestLogger(categoryName, entries);
    }

    public void Dispose()
    {
    }

    private sealed class TestLogger(
        string category,
        ConcurrentQueue<CapturedLogEntry> entries) : ILogger
    {
        public IDisposable? BeginScope<TState>(TState state)
            where TState : notnull
        {
            return null;
        }

        public bool IsEnabled(LogLevel logLevel)
        {
            return logLevel != LogLevel.None;
        }

        public void Log<TState>(
            LogLevel logLevel,
            EventId eventId,
            TState state,
            Exception? exception,
            Func<TState, Exception?, string> formatter)
        {
            var properties = state is IEnumerable<KeyValuePair<string, object?>> values
                ? values.ToDictionary(
                    static value => value.Key,
                    static value => value.Value,
                    StringComparer.Ordinal)
                : new Dictionary<string, object?>(StringComparer.Ordinal);

            entries.Enqueue(new CapturedLogEntry(
                category,
                logLevel,
                eventId,
                formatter(state, exception),
                exception?.ToString(),
                properties));
        }
    }
}

internal sealed record CapturedLogEntry(
    string Category,
    LogLevel Level,
    EventId EventId,
    string Message,
    string? Exception,
    IReadOnlyDictionary<string, object?> Properties)
{
    public string SearchableText => string.Join(
        " ",
        new[]
        {
            Category,
            EventId.Id.ToString(System.Globalization.CultureInfo.InvariantCulture),
            EventId.Name ?? string.Empty,
            Message,
            Exception ?? string.Empty
        }.Concat(Properties.Select(static property =>
            $"{property.Key}={property.Value}")));
}
