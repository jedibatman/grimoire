using System.Diagnostics;
using System.Text.RegularExpressions;

namespace Grimoire.Server.IntegrationTests.Collection.Backup;

/// <summary>
/// The text of every Npgsql command the flow that runs inside this region issues, heard as the
/// driver's command activities under a trace of the region's own; connection opens are not
/// commands and are left out. It hears the commands of EF
/// Core contexts and of raw <c>NpgsqlCommand</c>s alike, such as the catalog lookup's.
/// </summary>
internal sealed partial class NpgsqlCommandLog : IDisposable
{
    private readonly ActivityListener _listener;
    private readonly Activity? _previous;
    private readonly Activity _region;
    private readonly List<string> _commands = [];

    public NpgsqlCommandLog()
    {
        _previous = Activity.Current;
        Activity.Current = null;
        _region = new Activity("npgsql-command-region").SetIdFormat(ActivityIdFormat.W3C).Start();
        var traceId = _region.TraceId;
        _listener = new ActivityListener
        {
            ShouldListenTo = static source => source.Name is "Npgsql",
            Sample = static (ref ActivityCreationOptions<ActivityContext> _) => ActivitySamplingResult.AllDataAndRecorded,
            ActivityStopped = activity =>
            {
                // A physical connection's open is an activity too, with no query text.
                if (activity.TraceId != traceId ||
                    (activity.GetTagItem("db.query.text") ?? activity.GetTagItem("db.statement")) is not string text)
                {
                    return;
                }

                lock (_commands)
                {
                    _commands.Add(text);
                }
            }
        };
        ActivitySource.AddActivityListener(_listener);
    }

    /// <summary>Every command, in the order each finished.</summary>
    public IReadOnlyList<string> Commands
    {
        get
        {
            lock (_commands)
            {
                return [.. _commands];
            }
        }
    }

    /// <summary>The commands against a catalog table: a <c>catalog_</c> name other than the <c>catalog_print_id</c> column.</summary>
    public IReadOnlyList<string> CatalogCommands => [.. Commands.Where(static text => CatalogTable().IsMatch(text))];

    public void Dispose()
    {
        _listener.Dispose();
        _region.Stop();
        Activity.Current = _previous;
    }

    [GeneratedRegex(@"\bcatalog_(?!print_id\b)\w+")]
    private static partial Regex CatalogTable();
}
