using System.Reflection;

using Bunit;

using Hexalith.Folders.UI.Components;

using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Components;
using Microsoft.Extensions.DependencyInjection;

using Shouldly;

using Xunit;

namespace Hexalith.Folders.UI.Tests;

/// <summary>Verifies <see cref="Routes"/> authorization ordering, query-key leak screening, Fluent UI V5 rendering, and page <see cref="AuthorizeAttribute"/> coverage.</summary>
public sealed class RoutesTests
{
    private const string SensitiveTokenSentinel = "ghp_1234567890abcdefghijklmnopqrstuvwxyz1234";

    [Fact]
    public void EveryPageComponentDeclaresAuthorizeAttribute()
    {
        Type[] pageTypes = typeof(Program).Assembly
            .GetTypes()
            .Where(static type => type.IsClass && !type.IsAbstract && type.GetCustomAttributes<RouteAttribute>(inherit: true).Any())
            .ToArray();

        pageTypes.ShouldNotBeEmpty();
        foreach (Type pageType in pageTypes)
        {
            pageType.GetCustomAttributes<AuthorizeAttribute>(inherit: true)
                .ShouldNotBeEmpty($"Page component {pageType.FullName} must declare [Authorize] so AuthorizeRouteView enforces authentication.");
        }
    }

    [Fact]
    public void UnauthenticatedNavigationWithSensitiveQueryRendersNotAuthorizedFluentTextBeforeLeakScreening()
    {
        using BunitContext ctx = BadgeRenderingFixture.Create();
        ctx.AddAuthorization().SetNotAuthorized();
        NavigationManager navigation = ctx.Services.GetRequiredService<NavigationManager>();
        navigation.NavigateTo($"/folders?{SensitiveTokenSentinel}=value&token={SensitiveTokenSentinel}");

        IRenderedComponent<Routes> cut = ctx.Render<Routes>();

        cut.Markup.ShouldContain("Authentication is required to access this resource.");
        cut.Markup.ShouldNotContain("<p role=\"alert\"");
        cut.FindAll("[data-fc-disclosure=\"redacted\"]").ShouldBeEmpty();
        cut.Markup.ShouldNotContain(SensitiveTokenSentinel, Case.Sensitive);
    }

    [Theory]
    [InlineData("/folders?ghp_1234567890abcdefghijklmnopqrstuvwxyz1234=1")]
    [InlineData("/folders?token=ghp_1234567890abcdefghijklmnopqrstuvwxyz1234")]
    [InlineData("/folders/ghp_1234567890abcdefghijklmnopqrstuvwxyz1234")]
    public void AuthenticatedNavigationScreensSensitiveRouteValuesQueryKeysAndQueryValues(string targetUri)
    {
        using BunitContext ctx = BadgeRenderingFixture.Create();
        ctx.AddAuthorization().SetAuthorized("operator-a");
        NavigationManager navigation = ctx.Services.GetRequiredService<NavigationManager>();
        navigation.NavigateTo(targetUri);

        IRenderedComponent<Routes> cut = ctx.Render<Routes>();

        cut.FindAll("[data-fc-disclosure=\"redacted\"]").Count.ShouldBe(1, targetUri);
        cut.Markup.ShouldNotContain(SensitiveTokenSentinel, Case.Sensitive);
    }
}
