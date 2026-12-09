using CertSight.Core.Monitoring;
using CertSight.Core.Tenancy;
using CertSight.Infrastructure;
using CertSight.Infrastructure.Identity;
using CertSight.Infrastructure.Monitoring;
using CertSight.Infrastructure.Persistence;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;

namespace CertSight.Infrastructure.Tests.Monitoring;

[Trait("Category", "Integration")]
public sealed class SmtpSettingsTests
{
    [Fact]
    public async Task PasswordIsProtectedRetainedOrRemovedAndSettingsAreIsolated()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await TestDatabase.CreateMigratedAsync(cancellationToken);
        var accountA = new MspAccount("MSP A", DateTimeOffset.UtcNow);
        var accountB = new MspAccount("MSP B", DateTimeOffset.UtcNow);
        await using (var context = database.CreateContext())
        {
            context.AddRange(accountA, accountB);
            await context.SaveChangesAsync(cancellationToken);
        }

        var tenantA = TestTenant.For(accountA.Id, Guid.NewGuid(), Roles.MspAdmin);
        var protector = new EphemeralDataProtectionProvider();
        await using (var context = database.CreateContext(tenantA))
        {
            var service = Service(context, tenantA, protector, keysPath: "/configured/keys");
            Assert.Equal(SmtpSettingsResult.Saved,
                await service.SaveAsync("smtp.example.com", 587, SmtpSecurity.StartTls, "sender@example.com", null, "login", "sample-password", cancellationToken));
            var encrypted = (await context.SmtpSettings.SingleAsync(cancellationToken)).ProtectedPassword;
            Assert.NotNull(encrypted);
            Assert.DoesNotContain("sample-password", encrypted, StringComparison.Ordinal);
            Assert.Equal("sample-password", protector.CreateProtector("CertSight.SmtpPassword.v1").Unprotect(encrypted));
            Assert.Equal(SmtpSettingsResult.Saved,
                await service.SaveAsync("smtp.example.com", 465, SmtpSecurity.Tls, "sender@example.com", null, "login", "", cancellationToken));
            Assert.Equal(encrypted, (await context.SmtpSettings.SingleAsync(cancellationToken)).ProtectedPassword);
            Assert.Equal(SmtpSettingsResult.Saved,
                await service.SaveAsync("smtp.example.com", 25, SmtpSecurity.None, "sender@example.com", null, null, null, cancellationToken));
            Assert.Equal(SmtpSecurity.None, (await context.SmtpSettings.SingleAsync(cancellationToken)).Security);
        }

        foreach (var tenant in new[]
        {
            TestTenant.For(accountB.Id, Guid.NewGuid(), Roles.MspAdmin),
            TestTenant.For(accountA.Id, Guid.NewGuid(), Roles.ClientUser),
            TestTenant.None(),
        })
        {
            await using var context = database.CreateContext(tenant);
            Assert.Empty(await context.SmtpSettings.ToListAsync(cancellationToken));
        }

        await using (var context = database.CreateContext(tenantA))
        {
            var service = Service(context, tenantA, protector, keysPath: "/configured/keys");
            Assert.Equal(SmtpSettingsResult.Invalid,
                await service.SaveAsync("smtp.example.com", 587, SmtpSecurity.StartTls, "invalid", null, "login", "", cancellationToken));
            Assert.Equal(SmtpSettingsResult.Saved,
                await service.SaveAsync("smtp.example.com", 587, SmtpSecurity.StartTls, "sender@example.com", null, "", "", cancellationToken));
            Assert.Null((await context.SmtpSettings.SingleAsync(cancellationToken)).ProtectedPassword);
        }
    }

    [Fact]
    public async Task RefusesSettingsWithoutSharedKeyDirectory()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await TestDatabase.CreateMigratedAsync(cancellationToken);
        var account = new MspAccount("MSP", DateTimeOffset.UtcNow);
        await using (var context = database.CreateContext())
        {
            context.Add(account);
            await context.SaveChangesAsync(cancellationToken);
        }

        var tenant = TestTenant.For(account.Id, Guid.NewGuid(), Roles.MspAdmin);
        await using var tenantContext = database.CreateContext(tenant);
        var service = Service(tenantContext, tenant, new EphemeralDataProtectionProvider(), keysPath: null);
        Assert.Equal(SmtpSettingsResult.KeysPathMissing,
            await service.SaveAsync("smtp.example.com", 587, SmtpSecurity.StartTls, "sender@example.com", null, "login", "password", cancellationToken));
        Assert.Empty(await tenantContext.SmtpSettings.ToListAsync(cancellationToken));
    }

    [Fact]
    public void SeparateProcessesCanUseTheSameProtectedKeyRing()
    {
        var directory = Directory.CreateTempSubdirectory("certsight-keys-");
        try
        {
            var configuration = new ConfigurationBuilder().AddInMemoryCollection(
                new Dictionary<string, string?> { ["DataProtection:KeysPath"] = directory.FullName }).Build();
            using var web = new ServiceCollection().AddLogging().AddCertSightDatabase(configuration).BuildServiceProvider();
            var ciphertext = web.GetRequiredService<IDataProtectionProvider>()
                .CreateProtector("CertSight.SmtpPassword.v1").Protect("sample-password");
            using var worker = new ServiceCollection().AddLogging().AddCertSightDatabase(configuration).BuildServiceProvider();
            Assert.Equal("sample-password", worker.GetRequiredService<IDataProtectionProvider>()
                .CreateProtector("CertSight.SmtpPassword.v1").Unprotect(ciphertext));
        }
        finally
        {
            directory.Delete(recursive: true);
        }
    }

    private static SmtpSettingsService Service(
        CertSightDbContext context, ITenantContext tenant, IDataProtectionProvider provider, string? keysPath)
    {
        var configuration = new ConfigurationBuilder().AddInMemoryCollection(
            new Dictionary<string, string?> { ["DataProtection:KeysPath"] = keysPath }).Build();
        return new SmtpSettingsService(context, tenant, provider, configuration, TimeProvider.System, NullLogger<SmtpSettingsService>.Instance);
    }
}
