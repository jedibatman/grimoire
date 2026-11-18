using System.Text;
using System.Text.RegularExpressions;
using Grimoire.Server.Features.Operations.Internal.Persistence;
using Grimoire.Server.Features.Operations.Internal.Persistence.Migrations;
using Quartz;

namespace Grimoire.Server.IntegrationTests.Operations;

/// <summary>
/// The <see cref="QuartzStore"/> migration carries the pinned Quartz.NET package's own
/// PostgreSQL script (design Decision 2, Schema), so the schema the migration role
/// creates is the one <c>SchemaProvisioning.Validate</c> checks.
/// </summary>
public sealed partial class QuartzStoreScriptTests
{
    private const string ScriptResource = "Quartz.Impl.AdoJobStore.Schema.create_postgres.sql";

    [Fact]
    public void TheMigrationIsThePinnedPackageScriptUnderTheOperationsPrefix()
    {
        var quartz = typeof(IScheduler).Assembly;
        Assert.Equal("4.7.3", quartz.GetName().Version?.ToString(3));

        Assert.Equal(PackageStatements(quartz), QuartzStore.Statements);
    }

    [Fact]
    public void TheGrantedQuartzTableListIsEveryTableTheScriptCreates()
    {
        var created = QuartzStore.Statements
            .Select(static statement => CreateTablePattern().Match(statement))
            .Where(static match => match.Success)
            .Select(static match => match.Groups["table"].Value)
            .ToArray();

        Assert.Equal(15, created.Length);
        Assert.Equal(created, OperationsDbContext.QuartzTables);
    }

    private static string[] PackageStatements(System.Reflection.Assembly quartz)
    {
        using var stream = quartz.GetManifestResourceStream(ScriptResource)
            ?? throw new InvalidOperationException($"{ScriptResource} is not embedded in Quartz.");
        using var reader = new StreamReader(stream, Encoding.UTF8);
        var script = reader.ReadToEnd().ReplaceLineEndings("\n");

        // The job store's own rule: statements are separated by a line reading exactly
        // '--;;', '{0}' is the configured prefix and '{1}' the prefix without its schema.
        return script
            .Split("\n--;;\n")
            .Select(static piece => string.Join(
                '\n',
                piece.Split('\n').Where(static line => !line.StartsWith("--", StringComparison.Ordinal))).Trim())
            .Where(static piece => piece.Length > 0)
            .Select(static piece => piece
                .Replace("{0}", OperationsDbContext.QuartzTablePrefix, StringComparison.Ordinal)
                .Replace("{1}", OperationsDbContext.QuartzTableNamePrefix, StringComparison.Ordinal))
            .ToArray();
    }

    [GeneratedRegex(@"^CREATE TABLE IF NOT EXISTS grimoire_operations\.qrtz_(?<table>\w+) \(")]
    private static partial Regex CreateTablePattern();
}
