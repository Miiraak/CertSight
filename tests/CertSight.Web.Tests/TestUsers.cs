using CertSight.Infrastructure.Identity;
using Microsoft.AspNetCore.Identity;
using Microsoft.Extensions.DependencyInjection;

namespace CertSight.Web.Tests;

internal static class TestUsers
{
    public const string Password = "Correct-Horse-42";

    /// <summary>Creates an active user with <see cref="Password"/>, who can sign in without changing it.</summary>
    public static async Task<Guid> CreateAsync(CertSightWebApplicationFactory factory, Guid mspAccountId, string email, string role)
    {
        await using var scope = factory.Services.CreateAsyncScope();
        var userManager = scope.ServiceProvider.GetRequiredService<UserManager<AppUser>>();
        var user = new AppUser(mspAccountId, email) { Email = email };
        Assert.True((await userManager.CreateAsync(user, Password)).Succeeded);
        Assert.True((await userManager.AddToRoleAsync(user, role)).Succeeded);
        return user.Id;
    }
}
