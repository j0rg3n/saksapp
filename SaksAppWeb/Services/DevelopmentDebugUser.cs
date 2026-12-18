using Microsoft.AspNetCore.Identity;
using SaksAppWeb.Models;

namespace SaksAppWeb.Services;

/// <summary>
/// Local preview convenience: ensures an approved, confirmed admin when the app runs in Development
/// and <c>DebugUser:Password</c> is configured. Does nothing in any other environment, so a stray
/// variable on a server cannot create a login.
/// </summary>
public static class DevelopmentDebugUser
{
    public const string Email = "debug@saksapp.test";

    public static async Task EnsureAsync(IServiceProvider services, IHostEnvironment env, IConfiguration config)
    {
        var password = config["DebugUser:Password"];
        if (!env.IsDevelopment() || string.IsNullOrWhiteSpace(password)) return;

        var users = services.GetRequiredService<UserManager<ApplicationUser>>();
        var user = await users.FindByEmailAsync(Email);
        if (user is null)
        {
            user = new ApplicationUser { UserName = Email, Email = Email, EmailConfirmed = true };
            var created = await users.CreateAsync(user, password);
            if (!created.Succeeded)
                throw new InvalidOperationException("Could not create the debug user: " +
                    string.Join(", ", created.Errors.Select(e => e.Code)));
        }
        else if (!await users.CheckPasswordAsync(user, password))
        {
            var token = await users.GeneratePasswordResetTokenAsync(user);
            await users.ResetPasswordAsync(user, token, password);
        }

        // AppUserManager promotes only the very first user, so set the flags explicitly.
        user.EmailConfirmed = true;
        user.IsApproved = true;
        user.IsAdmin = true;
        await users.UpdateAsync(user);
    }
}
