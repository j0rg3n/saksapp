using System.Reflection;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Xunit;

namespace SaksAppWeb.Tests.Security;

/// <summary>
/// There is no fallback authorization policy, so a controller is protected only if it says so.
/// This makes a forgotten [Authorize] on a new controller fail the build instead of shipping.
/// </summary>
public class AuthorizationCoverageTests
{
    /// <summary>Controllers that are deliberately reachable without login (landing page, error page).</summary>
    private static readonly HashSet<string> AnonymousControllers = ["HomeController"];

    private static IEnumerable<Type> Controllers() =>
        typeof(Program).Assembly.GetTypes()
            .Where(t => typeof(Controller).IsAssignableFrom(t) && !t.IsAbstract && t.IsPublic);

    [Fact]
    public void EveryController_RequiresAuthorization_UnlessListedAsAnonymous()
    {
        var open = Controllers()
            .Where(t => !AnonymousControllers.Contains(t.Name))
            .Where(t => !t.IsDefined(typeof(AuthorizeAttribute), inherit: true))
            .Select(t => t.Name)
            .ToList();

        Assert.True(open.Count == 0, "Controllers without [Authorize]: " + string.Join(", ", open));
    }

    [Fact]
    public void ActionsOnProtectedControllers_DoNotOptOutWithAllowAnonymous()
    {
        var optedOut = Controllers()
            .Where(t => !AnonymousControllers.Contains(t.Name))
            .SelectMany(t => t.GetMethods(BindingFlags.Public | BindingFlags.Instance | BindingFlags.DeclaredOnly)
                .Where(m => m.IsDefined(typeof(AllowAnonymousAttribute), inherit: true))
                .Select(m => $"{t.Name}.{m.Name}"))
            .ToList();

        Assert.True(optedOut.Count == 0, "Anonymous actions on protected controllers: " + string.Join(", ", optedOut));
    }

    [Fact]
    public void AnonymousControllersList_OnlyNamesExistingControllers()
    {
        var names = Controllers().Select(t => t.Name).ToHashSet();
        Assert.All(AnonymousControllers, n => Assert.Contains(n, names));
    }
}
