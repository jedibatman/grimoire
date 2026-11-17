using System.Data.Common;
using System.Xml.Linq;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.DataProtection.KeyManagement;
using Microsoft.AspNetCore.DataProtection.Repositories;
using Microsoft.AspNetCore.DataProtection.XmlEncryption;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using Npgsql;

namespace Grimoire.Server.Infrastructure.Persistence;

/// <summary>
/// The <c>Grimoire.Target</c> Data Protection key ring in
/// <c>grimoire_platform.data_protection_keys</c>. It only reads and inserts, which is
/// all the web role may do there, and its statements run through the platform
/// context's gate-aware interceptor, so no key is written before the readiness gate
/// opens. Both <c>migrate</c> and <c>web</c> use the same ring.
/// </summary>
public sealed class PlatformDataProtectionXmlRepository(
    IDbContextFactory<PlatformDbContext> contextFactory) : IXmlRepository
{
    public const string ApplicationName = "Grimoire.Target";

    public IReadOnlyCollection<XElement> GetAllElements()
    {
        try
        {
            using var context = contextFactory.CreateDbContext();

            return context.DataProtectionKeys
                .AsNoTracking()
                .OrderBy(static key => key.Id)
                .Select(static key => key.Xml)
                .AsEnumerable()
                .Select(static xml => XElement.Parse(xml))
                .ToArray();
        }
        catch (Exception exception) when (IsDatabaseFailure(exception))
        {
            throw Redacted("read", exception);
        }
    }

    public void StoreElement(XElement element, string friendlyName)
    {
        ArgumentNullException.ThrowIfNull(element);

        try
        {
            using var context = contextFactory.CreateDbContext();
            context.DataProtectionKeys.Add(PlatformDataProtectionKey.Create(
                string.IsNullOrWhiteSpace(friendlyName) ? null : friendlyName,
                element.ToString(SaveOptions.DisableFormatting)));
            context.SaveChanges();
        }
        catch (Exception exception) when (IsDatabaseFailure(exception))
        {
            throw Redacted("written", exception);
        }
    }

    /// <summary>
    /// True when any exception in the inner chain is a database failure. EF Core wraps
    /// some of them, for example an unreachable server inside its execution strategy's
    /// <see cref="InvalidOperationException"/>.
    /// </summary>
    private static bool IsDatabaseFailure(Exception exception)
    {
        for (Exception? current = exception; current is not null; current = current.InnerException)
        {
            if (current is DbException or DbUpdateException)
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>
    /// Data Protection logs a key-ring failure with the full exception, and before the
    /// gate opens (an unreachable or not-yet-migrated database) that would carry the
    /// Npgsql text, server address included. The replacement keeps only the fixed
    /// SQLSTATE and drops the inner exception, as the target's Npgsql and EF Core
    /// logging is silenced for the same reason.
    /// </summary>
    private static InvalidOperationException Redacted(string action, Exception exception)
    {
        string? sqlState = null;
        for (Exception? current = exception; current is not null; current = current.InnerException)
        {
            if (current is PostgresException postgres)
            {
                sqlState = postgres.SqlState;
                break;
            }
        }

        sqlState ??= "unavailable";
        return new InvalidOperationException(
            $"The platform Data Protection key ring could not be {action} (sqlState={sqlState}).");
    }
}

/// <summary>
/// The <c>migrate</c> part of the key ring: before any credential is protected, let
/// Data Protection make every key decision web would otherwise make, while the
/// migration role can still write. Before the gate opens web cannot write a key, so a
/// web that needs one (an empty ring, no usable default key, or a default key within
/// Data Protection's regeneration window of about 72 hours) cannot protect or
/// unprotect, and the credential audit refuses it.
/// </summary>
public sealed class PlatformDataProtectionKeyRing(
    IDataProtectionProvider dataProtection,
    IKeyManager keyManager)
{
    /// <summary>
    /// The purpose of the throwaway protect call that forces the key-ring load. Nothing
    /// is ever unprotected under it.
    /// </summary>
    public const string KeyRingLoadPurpose = "Grimoire.Target.KeyRing";

    /// <summary>
    /// Forces a key-ring load and Data Protection's own key decision with write access:
    /// it creates a first key for an empty ring or one with no usable default key, and
    /// a successor that activates when the current key expires once that key is inside
    /// its regeneration window. Returns true when the ring gained a key.
    /// </summary>
    public bool EnsureActiveKey()
    {
        var keysBefore = keyManager.GetAllKeys().Count;
        dataProtection.CreateProtector(KeyRingLoadPurpose).Protect([]);
        return keyManager.GetAllKeys().Count > keysBefore;
    }
}

internal static class PlatformDataProtectionRegistration
{
    /// <summary>
    /// Binds the <c>Grimoire.Target</c> key ring to the platform database. Under
    /// build-time document generation the ring lives only in memory instead: the
    /// Data Protection hosted service loads the ring at host start, and that run must
    /// touch neither a database nor the default key directory on disk.
    /// </summary>
    public static void AddPlatformDataProtection(this IServiceCollection services, bool documentGeneration)
    {
        services.AddSingleton<PlatformDataProtectionXmlRepository>();
        services.AddDataProtection().SetApplicationName(PlatformDataProtectionXmlRepository.ApplicationName);
        if (documentGeneration)
        {
            services.AddSingleton<IConfigureOptions<KeyManagementOptions>>(
                new ConfigureOptions<KeyManagementOptions>(static options =>
                {
                    options.XmlRepository = new InMemoryXmlRepository();
                    options.XmlEncryptor = new NullXmlEncryptor();
                }));
        }
        else
        {
            services.AddSingleton<IConfigureOptions<KeyManagementOptions>>(serviceProvider =>
                new ConfigureOptions<KeyManagementOptions>(options =>
                    options.XmlRepository =
                        serviceProvider.GetRequiredService<PlatformDataProtectionXmlRepository>()));
        }

        services.AddSingleton<PlatformDataProtectionKeyRing>();
    }

    /// <summary>A key ring that never leaves the process; build-time generation only.</summary>
    private sealed class InMemoryXmlRepository : IXmlRepository
    {
        private readonly List<XElement> _elements = [];
        private readonly Lock _sync = new();

        public IReadOnlyCollection<XElement> GetAllElements()
        {
            lock (_sync)
            {
                return [.. _elements.Select(static element => new XElement(element))];
            }
        }

        public void StoreElement(XElement element, string friendlyName)
        {
            lock (_sync)
            {
                _elements.Add(new XElement(element));
            }
        }
    }
}
