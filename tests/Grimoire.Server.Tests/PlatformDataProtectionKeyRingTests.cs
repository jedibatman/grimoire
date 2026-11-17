using System.Xml.Linq;
using Grimoire.Server.Infrastructure.Persistence;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.DataProtection.KeyManagement;
using Microsoft.AspNetCore.DataProtection.Repositories;
using Microsoft.AspNetCore.DataProtection.XmlEncryption;
using Microsoft.Extensions.DependencyInjection;

namespace Grimoire.Server.Tests;

/// <summary>
/// <c>migrate</c>'s key-ring step against real Data Protection over an in-memory ring.
/// Each case seeds the ring, shows that web before its gate opens (every write refused)
/// cannot protect, runs the <c>migrate</c> step with write access in a fresh process,
/// and then shows that a fresh web with writes still refused protects and unprotects.
/// Data Protection reads the system clock, so key times are relative to now.
/// </summary>
public sealed class PlatformDataProtectionKeyRingTests
{
    private readonly InMemoryXmlRepository _ring = new();
    private readonly DateTimeOffset _now = DateTimeOffset.UtcNow;

    [Fact]
    public void EmptyRingGetsAKey()
    {
        AssertWebCannotLoadWithoutWriting();

        Assert.True(RunMigrateStep());

        Assert.Single(AllKeys());
        AssertWebLoadsWithoutWriting();
    }

    [Fact]
    public void ExpiredKeyIsReplaced()
    {
        Seed(keys => keys.CreateNewKey(_now - TimeSpan.FromDays(91), _now - TimeSpan.FromDays(1)));
        AssertWebCannotLoadWithoutWriting();

        Assert.True(RunMigrateStep());

        Assert.Equal(2, AllKeys().Count);
        AssertWebLoadsWithoutWriting();
    }

    [Fact]
    public void OnlyKeyRevokedIsReplaced()
    {
        Seed(keys =>
        {
            var key = keys.CreateNewKey(_now - TimeSpan.FromDays(10), _now + TimeSpan.FromDays(80));
            keys.RevokeKey(key.KeyId, "test");
        });
        AssertWebCannotLoadWithoutWriting();

        Assert.True(RunMigrateStep());

        Assert.Equal(2, AllKeys().Count);
        AssertWebLoadsWithoutWriting();
    }

    /// <summary>
    /// Data Protection's default key is the most recently activated one, so a revoked
    /// newer key leaves no default even beside a valid older key.
    /// </summary>
    [Fact]
    public void NewerRevokedKeyBesideAnOlderValidKeyIsReplaced()
    {
        Seed(keys =>
        {
            keys.CreateNewKey(_now - TimeSpan.FromDays(10), _now + TimeSpan.FromDays(80));
            var newer = keys.CreateNewKey(_now - TimeSpan.FromDays(1), _now + TimeSpan.FromDays(89));
            keys.RevokeKey(newer.KeyId, "test");
        });
        AssertWebCannotLoadWithoutWriting();

        Assert.True(RunMigrateStep());

        Assert.Equal(3, AllKeys().Count);
        AssertWebLoadsWithoutWriting();
    }

    /// <summary>
    /// Inside Data Protection's regeneration window (about 72 hours before expiry) web
    /// needs a successor; <c>migrate</c> adds one that activates when the current key
    /// expires.
    /// </summary>
    [Theory]
    [InlineData(24)]
    [InlineData(60)]
    [InlineData(71)]
    public void KeyInsideTheRegenerationWindowGetsASuccessor(int hoursLeft)
    {
        var expiration = _now + TimeSpan.FromHours(hoursLeft);
        Seed(keys => keys.CreateNewKey(_now - TimeSpan.FromDays(80), expiration));
        AssertWebCannotLoadWithoutWriting();

        Assert.True(RunMigrateStep());

        var keys = AllKeys();
        Assert.Equal(2, keys.Count);
        Assert.Contains(keys, key => key.ActivationDate == expiration && !key.IsRevoked);
        AssertWebLoadsWithoutWriting();
    }

    [Fact]
    public void KeyOutsideTheRegenerationWindowIsKept()
    {
        Seed(keys => keys.CreateNewKey(_now - TimeSpan.FromDays(80), _now + TimeSpan.FromHours(73)));
        AssertWebLoadsWithoutWriting();

        Assert.False(RunMigrateStep());

        Assert.Single(AllKeys());
        AssertWebLoadsWithoutWriting();
    }

    [Fact]
    public void SecondRunAddsNothingOnceASuccessorExists()
    {
        Seed(keys => keys.CreateNewKey(_now - TimeSpan.FromDays(80), _now + TimeSpan.FromHours(24)));
        Assert.True(RunMigrateStep());
        var afterFirstRun = AllKeys().Count;

        Assert.False(RunMigrateStep());

        Assert.Equal(afterFirstRun, AllKeys().Count);
        AssertWebLoadsWithoutWriting();
    }

    /// <summary>The <c>migrate</c> step in a fresh process with write access.</summary>
    private bool RunMigrateStep()
    {
        using var services = DataProtectionServices(_ring);
        return services.GetRequiredService<PlatformDataProtectionKeyRing>().EnsureActiveKey();
    }

    private void Seed(Action<IKeyManager> seed)
    {
        using var services = DataProtectionServices(_ring);
        seed(services.GetRequiredService<IKeyManager>());
    }

    private IReadOnlyCollection<IKey> AllKeys()
    {
        using var services = DataProtectionServices(_ring);
        return services.GetRequiredService<IKeyManager>().GetAllKeys();
    }

    /// <summary>A fresh web before its gate opens: it reads the ring and every write is refused.</summary>
    private void AssertWebLoadsWithoutWriting()
    {
        using var services = DataProtectionServices(new WritesRefusedXmlRepository(_ring));
        var protector = services.GetDataProtector("probe");
        Assert.Equal("probe", protector.Unprotect(protector.Protect("probe")));
    }

    private void AssertWebCannotLoadWithoutWriting()
    {
        using var services = DataProtectionServices(new WritesRefusedXmlRepository(_ring));
        var protector = services.GetDataProtector("probe");
        Assert.ThrowsAny<Exception>(() => protector.Protect("probe"));
    }

    private static ServiceProvider DataProtectionServices(IXmlRepository repository)
    {
        var services = new ServiceCollection();
        services.AddDataProtection().SetApplicationName(PlatformDataProtectionXmlRepository.ApplicationName);
        services.Configure<KeyManagementOptions>(options =>
        {
            options.XmlRepository = repository;
            options.XmlEncryptor = new NullXmlEncryptor();
        });
        services.AddSingleton<PlatformDataProtectionKeyRing>();
        return services.BuildServiceProvider();
    }

    private sealed class InMemoryXmlRepository : IXmlRepository
    {
        private readonly List<XElement> _elements = [];

        public IReadOnlyCollection<XElement> GetAllElements() =>
            [.. _elements.Select(static element => new XElement(element))];

        public void StoreElement(XElement element, string friendlyName) =>
            _elements.Add(new XElement(element));
    }

    private sealed class WritesRefusedXmlRepository(IXmlRepository inner) : IXmlRepository
    {
        public IReadOnlyCollection<XElement> GetAllElements() => inner.GetAllElements();

        public void StoreElement(XElement element, string friendlyName) =>
            throw new InvalidOperationException("gate closed");
    }
}
