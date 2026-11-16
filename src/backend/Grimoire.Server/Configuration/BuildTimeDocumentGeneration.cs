using System.Reflection;

namespace Grimoire.Server.Configuration;

/// <summary>
/// Detects build-time OpenAPI generation. <c>Microsoft.Extensions.ApiDescription.Server</c>
/// runs the built app under its <c>GetDocument.Insider</c> entry assembly, starts the
/// host, writes the document, and stops the host. That run must not reach any database,
/// so persistence registers no readiness monitor and keeps the Data Protection key ring
/// in memory while it is active.
/// </summary>
public static class BuildTimeDocumentGeneration
{
    internal const string GeneratorEntryAssemblyName = "GetDocument.Insider";

    public static bool IsActive { get; } = IsGenerator(Assembly.GetEntryAssembly());

    internal static bool IsGenerator(Assembly? entryAssembly)
    {
        return string.Equals(
            entryAssembly?.GetName().Name,
            GeneratorEntryAssemblyName,
            StringComparison.Ordinal);
    }
}
