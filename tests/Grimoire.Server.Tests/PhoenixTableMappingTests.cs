using System.Reflection;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Metadata;

namespace Grimoire.Server.Tests;

/// <summary>
/// No EF Core model in the server maps Phoenix's <c>users_tokens</c> or any Boruta
/// <c>oauth_</c> object (design Decision 14; the "Inspect target data access" scenario).
/// Every <see cref="DbContext"/> in the server assembly is found by reflection, so a new
/// context is covered without editing this test, and its design-time relational model is
/// read without opening a connection.
/// </summary>
public sealed class PhoenixTableMappingTests
{
    private const string PlaceholderConnection = "Host=mapping.invalid;Database=mapping;Username=mapping";

    public static TheoryData<string> ContextNames => [.. FindContextTypes().Select(static type => type.FullName!)];

    /// <summary>Discovery found the three known contexts; a broken scan would pass vacuously.</summary>
    [Fact]
    public void EveryKnownContextIsDiscovered()
    {
        var names = FindContextTypes().Select(static type => type.Name).ToArray();

        Assert.Contains("AccountsDbContext", names);
        Assert.Contains("PlatformDbContext", names);
        Assert.Contains("LegacyCatalogDbContext", names);

        // The two contexts with a configure helper are built through it, not the fallback.
        foreach (var type in FindContextTypes().Where(static type => type.Name is "AccountsDbContext" or "PlatformDbContext"))
        {
            Assert.NotNull(FindConfigure(type));
        }
    }

    /// <summary>
    /// The scan sees real mappings: the Accounts model maps the adopted <c>users</c> table
    /// and the OpenIddict token store, so an empty relational model cannot pass.
    /// </summary>
    [Fact]
    public void TheScanSeesTheAccountsMappings()
    {
        var accounts = FindContextTypes().Single(static type => type.Name == "AccountsDbContext");

        var objects = MappedObjects(accounts);

        Assert.Contains("public.users", objects);
        Assert.Contains("public.external_identities", objects);
        Assert.Contains("grimoire_identity.openiddict_tokens", objects);
    }

    [Theory]
    [MemberData(nameof(ContextNames))]
    public void NoContextMapsAPhoenixTokenOrBorutaObject(string contextName)
    {
        var type = FindContextTypes().Single(type => type.FullName == contextName);

        var objects = MappedObjects(type);

        Assert.NotEmpty(objects);
        Assert.DoesNotContain(objects, static name => IsPhoenixTokenObject(name));
    }

    private static bool IsPhoenixTokenObject(string qualifiedName)
    {
        var name = qualifiedName[(qualifiedName.LastIndexOf('.') + 1)..];
        return name.Equals("users_tokens", StringComparison.OrdinalIgnoreCase) ||
            name.StartsWith("oauth_", StringComparison.OrdinalIgnoreCase);
    }

    private static IReadOnlyList<Type> FindContextTypes()
    {
        return [.. typeof(Program).Assembly.GetTypes()
            .Where(static type => type is { IsClass: true, IsAbstract: false } && typeof(DbContext).IsAssignableFrom(type))
            .OrderBy(static type => type.FullName, StringComparer.Ordinal)];
    }

    /// <summary>
    /// Every table, view, function, SQL query, and sequence the context's relational model
    /// maps, schema-qualified, plus every entity's own table, view, and SQL-query mapping.
    /// </summary>
    private static HashSet<string> MappedObjects(Type contextType)
    {
        using var context = CreateContext(contextType);
        var model = context.GetService<IDesignTimeModel>().Model;
        var relational = model.GetRelationalModel();
        var objects = new HashSet<string>(StringComparer.Ordinal);

        foreach (var table in relational.Tables)
        {
            objects.Add(Qualify(table.Schema, table.Name));
        }

        foreach (var view in relational.Views)
        {
            objects.Add(Qualify(view.Schema, view.Name));
        }

        foreach (var function in relational.Functions)
        {
            objects.Add(Qualify(function.Schema, function.Name));
        }

        foreach (var query in relational.Queries)
        {
            objects.Add(query.Name);
        }

        foreach (var sequence in relational.Sequences)
        {
            objects.Add(Qualify(sequence.Schema, sequence.Name));
        }

        foreach (var procedure in relational.StoredProcedures)
        {
            objects.Add(Qualify(procedure.Schema, procedure.Name));
        }

        foreach (var entity in model.GetEntityTypes())
        {
            if (entity.GetTableName() is { } table)
            {
                objects.Add(Qualify(entity.GetSchema(), table));
            }

            if (entity.GetViewName() is { } view)
            {
                objects.Add(Qualify(entity.GetViewSchema(), view));
            }

            if (entity.GetSqlQuery() is { } sql)
            {
                foreach (var token in sql.Split(
                    [' ', '\t', '\r', '\n', ',', '(', ')', '"', ';'],
                    StringSplitOptions.RemoveEmptyEntries))
                {
                    objects.Add(token);
                }
            }
        }

        return objects;
    }

    private static MethodInfo? FindConfigure(Type contextType)
    {
        return contextType.Assembly.GetType($"{contextType.Namespace}.{contextType.Name}Options")?.GetMethod(
            "Configure",
            BindingFlags.Public | BindingFlags.Static,
            [typeof(DbContextOptionsBuilder), typeof(string)]);
    }

    private static string Qualify(string? schema, string name) => $"{schema ?? "public"}.{name}";

    /// <summary>
    /// Builds the context the way the server does where it can: through its
    /// <c>{Context}Options.Configure(builder, connectionString)</c> helper when one exists
    /// (Accounts and Platform), otherwise with plain Npgsql (the legacy catalog context,
    /// which the server configures from a registered data source).
    /// </summary>
    private static DbContext CreateContext(Type contextType)
    {
        var builderType = typeof(DbContextOptionsBuilder<>).MakeGenericType(contextType);
        var builder = (DbContextOptionsBuilder)Activator.CreateInstance(builderType)!;
        if (FindConfigure(contextType) is { } configure)
        {
            configure.Invoke(null, [builder, PlaceholderConnection]);
        }
        else
        {
            builder.UseNpgsql(PlaceholderConnection);
        }

        var options = builderType.GetProperty(nameof(DbContextOptionsBuilder.Options), BindingFlags.Public | BindingFlags.Instance | BindingFlags.DeclaredOnly)!
            .GetValue(builder)!;
        return (DbContext)Activator.CreateInstance(contextType, options)!;
    }
}
