using System.Security.Claims;

using Hexalith.FrontComposer.Contracts.Rendering;
using Hexalith.FrontComposer.Shell.Services.Auth;

using Microsoft.AspNetCore.Components.Authorization;
using Microsoft.AspNetCore.Components.Server;
using Microsoft.AspNetCore.Components.Server.Circuits;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Hosting;

using NSubstitute;

using Shouldly;

using Xunit;

namespace Hexalith.Folders.UI.Tests;

public sealed class UserContextAccessorRegistrationTests
{
    [Theory]
    [InlineData("oidc-production")]
    [InlineData("oidc-development")]
    [InlineData("development-no-authority")]
    [InlineData("hermetic-test")]
    public void Composition_Registers_FrontComposer_ServerCircuitUserContextAccessor_And_CircuitServices(string mode)
    {
        (IServiceCollection services, _, _) = BuildForMode(mode);

        ServiceDescriptor accessorDescriptor = services
            .Last(d => d.ServiceType == typeof(IUserContextAccessor));
        accessorDescriptor.ImplementationType.ShouldBe(typeof(ServerCircuitUserContextAccessor));
        accessorDescriptor.Lifetime.ShouldBe(ServiceLifetime.Scoped);

        // Guard rail: a stray TryAddScoped of NullUserContextAccessor must never survive.
        services
            .Where(d => d.ServiceType == typeof(IUserContextAccessor))
            .Select(d => d.ImplementationType?.Name)
            .ShouldNotContain("NullUserContextAccessor");

        ServiceDescriptor authStateDescriptor = services
            .Last(d => d.ServiceType == typeof(AuthenticationStateProvider));
        authStateDescriptor.ImplementationType.ShouldBe(typeof(ServerAuthenticationStateProvider));
        authStateDescriptor.Lifetime.ShouldBe(ServiceLifetime.Scoped);

        services
            .Where(d => d.ServiceType == typeof(CircuitHandler))
            .Select(d => d.ImplementationType)
            .ShouldContain(typeof(FrontComposerCircuitServicesHandler));
    }

    [Fact]
    public void ServerCircuitUserContextAccessor_ReturnsNullForUnauthenticatedUser()
    {
        using ServiceProvider provider = BuildProviderWithHttpPrincipal(new ClaimsPrincipal(new ClaimsIdentity()));
        using IServiceScope scope = provider.CreateScope();
        IUserContextAccessor accessor = scope.ServiceProvider.GetRequiredService<IUserContextAccessor>();

        accessor.TenantId.ShouldBeNull();
        accessor.UserId.ShouldBeNull();
    }

    [Theory]
    [InlineData("eventstore:tenant", ClaimTypes.NameIdentifier)]
    [InlineData("eventstore:tenant", "sub")]
    [InlineData("tenant_id", ClaimTypes.NameIdentifier)]
    [InlineData("tenant_id", "sub")]
    public void ServerCircuitUserContextAccessor_ReadsTenantIdAndPrincipalIdFromConfiguredClaims(
        string tenantClaimType,
        string userClaimType)
    {
        ClaimsPrincipal principal = CreateAuthenticatedPrincipal((tenantClaimType, "tenant-a"), (userClaimType, "user-a"));
        using ServiceProvider provider = BuildProviderWithHttpPrincipal(principal);
        using IServiceScope scope = provider.CreateScope();
        IUserContextAccessor accessor = scope.ServiceProvider.GetRequiredService<IUserContextAccessor>();

        accessor.TenantId.ShouldBe("tenant-a");
        accessor.UserId.ShouldBe("user-a");
    }

    [Fact]
    public void ServerCircuitUserContextAccessor_AllowsAgreeingEventStoreAndWireTenantAliases()
    {
        ClaimsPrincipal principal = CreateAuthenticatedPrincipal(
            ("eventstore:tenant", "tenant-a"),
            ("tenant_id", "tenant-a"),
            ("sub", "user-a"));
        using ServiceProvider provider = BuildProviderWithHttpPrincipal(principal);
        using IServiceScope scope = provider.CreateScope();
        IUserContextAccessor accessor = scope.ServiceProvider.GetRequiredService<IUserContextAccessor>();

        accessor.TenantId.ShouldBe("tenant-a");
        accessor.UserId.ShouldBe("user-a");
    }

    [Theory]
    [InlineData("oidc-production", "eventstore:tenant")]
    [InlineData("oidc-production", "tenant_id")]
    [InlineData("development-no-authority", "eventstore:tenant")]
    [InlineData("development-no-authority", "tenant_id")]
    [InlineData("hermetic-test", "tenant_id")]
    public async Task ServerCircuitUserContextAccessor_ResolvesInteractiveCircuitIdentity_WithoutHttpContext(
        string mode,
        string tenantClaimType)
    {
        (IServiceCollection services, _, _) = BuildForMode(mode);
        AuthenticationStateProvider authStateProvider = CreateAuthStateProvider(
            CreateAuthenticatedPrincipal((tenantClaimType, "tenant-a"), ("sub", "user-circuit")));
        services.Replace(ServiceDescriptor.Scoped(_ => authStateProvider));

        using ServiceProvider provider = services.BuildServiceProvider(validateScopes: true);
        using IServiceScope circuitScope = provider.CreateScope();
        CircuitServicesAccessor circuitAccessor = provider.GetRequiredService<CircuitServicesAccessor>();
        FrontComposerCircuitServicesHandler circuitHandler = new(circuitScope.ServiceProvider, circuitAccessor);
        IUserContextAccessor userContext = circuitScope.ServiceProvider.GetRequiredService<IUserContextAccessor>();

        string? observedTenant = null;
        string? observedUser = null;
        await circuitHandler.CreateInboundActivityHandler(_ =>
        {
            observedTenant = userContext.TenantId;
            observedUser = userContext.UserId;
            return Task.CompletedTask;
        })(null!).ConfigureAwait(true);

        observedTenant.ShouldBe("tenant-a");
        observedUser.ShouldBe("user-circuit");
        circuitAccessor.Services.ShouldBeNull();
    }

    [Fact]
    public async Task ServerCircuitUserContextAccessor_FailsClosedOnMissingWhitespaceConflictingAndColonClaims()
    {
        ClaimsPrincipal[] invalidPrincipals =
        [
            CreateAuthenticatedPrincipal(("tenant_id", "   "), (ClaimTypes.NameIdentifier, string.Empty)),
            CreateAuthenticatedPrincipal(("eventstore:tenant", "   "), ("sub", "user-a")),
            CreateAuthenticatedPrincipal(("tenant_id", "tenant-a")),
            CreateAuthenticatedPrincipal(("eventstore:tenant", "tenant-a")),
            CreateAuthenticatedPrincipal((ClaimTypes.NameIdentifier, "user-a")),
            CreateAuthenticatedPrincipal(("tenant_id", "tenant:colon"), (ClaimTypes.NameIdentifier, "user-a")),
            CreateAuthenticatedPrincipal(("eventstore:tenant", "tenant:colon"), ("sub", "user-a")),
            CreateAuthenticatedPrincipal(("tenant_id", "tenant-a"), (ClaimTypes.NameIdentifier, "user:colon")),
            CreateAuthenticatedPrincipal(("tenant_id", "tenant-a"), ("tenant_id", "tenant-b"), (ClaimTypes.NameIdentifier, "user-a")),
            CreateAuthenticatedPrincipal(("eventstore:tenant", "tenant-a"), ("eventstore:tenant", "tenant-b"), ("sub", "user-a")),
            CreateAuthenticatedPrincipal(("eventstore:tenant", "tenant-a"), ("tenant_id", "tenant-b"), ("sub", "user-a")),
            CreateAuthenticatedPrincipal(("tenant_id", "tenant-a"), (ClaimTypes.NameIdentifier, "user-a"), ("sub", "user-b")),
        ];

        foreach (ClaimsPrincipal invalidPrincipal in invalidPrincipals)
        {
            using ServiceProvider provider = BuildProviderWithHttpPrincipal(invalidPrincipal);
            using IServiceScope scope = provider.CreateScope();
            IUserContextAccessor accessor = scope.ServiceProvider.GetRequiredService<IUserContextAccessor>();

            accessor.TenantId.ShouldBeNull();
            accessor.UserId.ShouldBeNull();
        }

        // Also verify circuit-first authority: an unauthenticated interactive circuit must not inherit
        // a stale authenticated HttpContext principal.
        (IServiceCollection services, _, _) = CompositionRootFactory.Build(
            CompositionRootFactory.WithAuthority("https://example.invalid/realm"),
            Environments.Production);
        IHttpContextAccessor httpContextAccessor = Substitute.For<IHttpContextAccessor>();
        httpContextAccessor.HttpContext.Returns(new DefaultHttpContext
        {
            User = CreateAuthenticatedPrincipal(("tenant_id", "stale-tenant"), ("sub", "stale-user")),
        });
        services.Replace(ServiceDescriptor.Singleton(httpContextAccessor));

        AuthenticationStateProvider circuitAuthState = CreateAuthStateProvider(new ClaimsPrincipal(new ClaimsIdentity()));
        services.Replace(ServiceDescriptor.Scoped(_ => circuitAuthState));

        using ServiceProvider circuitProvider = services.BuildServiceProvider(validateScopes: true);
        using IServiceScope circuitScope = circuitProvider.CreateScope();
        CircuitServicesAccessor circuitAccessor = circuitProvider.GetRequiredService<CircuitServicesAccessor>();
        FrontComposerCircuitServicesHandler circuitHandler = new(circuitScope.ServiceProvider, circuitAccessor);
        IUserContextAccessor circuitUserContext = circuitScope.ServiceProvider.GetRequiredService<IUserContextAccessor>();

        await circuitHandler.CreateInboundActivityHandler(_ =>
        {
            circuitUserContext.TenantId.ShouldBeNull();
            circuitUserContext.UserId.ShouldBeNull();
            return Task.CompletedTask;
        })(null!).ConfigureAwait(true);
    }

    [Fact]
    public async Task ServerCircuitUserContextAccessor_ReflectsPrincipalChangesAcrossCircuitActivities()
    {
        (IServiceCollection services, _, _) = CompositionRootFactory.Build(
            CompositionRootFactory.WithAuthority("https://example.invalid/realm"),
            Environments.Production);
        AuthenticationStateProvider authStateProvider = CreateAuthStateProvider(
            CreateAuthenticatedPrincipal(("tenant_id", "tenant-a"), (ClaimTypes.NameIdentifier, "user-a")));
        services.Replace(ServiceDescriptor.Scoped(_ => authStateProvider));

        using ServiceProvider provider = services.BuildServiceProvider(validateScopes: true);
        using IServiceScope scope = provider.CreateScope();
        CircuitServicesAccessor circuitAccessor = provider.GetRequiredService<CircuitServicesAccessor>();
        FrontComposerCircuitServicesHandler circuitHandler = new(scope.ServiceProvider, circuitAccessor);
        IUserContextAccessor accessor = scope.ServiceProvider.GetRequiredService<IUserContextAccessor>();

        await circuitHandler.CreateInboundActivityHandler(_ =>
        {
            accessor.TenantId.ShouldBe("tenant-a");
            accessor.UserId.ShouldBe("user-a");
            return Task.CompletedTask;
        })(null!).ConfigureAwait(true);

        authStateProvider.GetAuthenticationStateAsync()
            .Returns(Task.FromResult(new AuthenticationState(new ClaimsPrincipal(new ClaimsIdentity()))));

        await circuitHandler.CreateInboundActivityHandler(_ =>
        {
            accessor.TenantId.ShouldBeNull();
            accessor.UserId.ShouldBeNull();
            return Task.CompletedTask;
        })(null!).ConfigureAwait(true);
    }

    private static (IServiceCollection Services, Microsoft.Extensions.Configuration.IConfiguration Configuration, IHostEnvironment Environment) BuildForMode(string mode)
        => mode switch
        {
            "oidc-production" => CompositionRootFactory.Build(
                CompositionRootFactory.WithAuthority("https://example.invalid/realm"),
                Environments.Production),
            "oidc-development" => CompositionRootFactory.Build(
                CompositionRootFactory.WithAuthority("http://localhost:8080/realms/hexalith"),
                Environments.Development),
            "development-no-authority" => CompositionRootFactory.Build(
                configuration: null,
                environmentName: Environments.Development),
            "hermetic-test" => CompositionRootFactory.Build(
                CompositionRootFactory.WithHermeticTestMode(),
                CompositionRoot.TestEnvironmentName),
            _ => throw new ArgumentOutOfRangeException(nameof(mode), mode, "Unknown mode."),
        };

    private static ServiceProvider BuildProviderWithHttpPrincipal(ClaimsPrincipal principal)
    {
        (IServiceCollection services, _, _) = CompositionRootFactory.Build(
            CompositionRootFactory.WithAuthority("https://example.invalid/realm"),
            Environments.Production);
        IHttpContextAccessor httpContextAccessor = Substitute.For<IHttpContextAccessor>();
        httpContextAccessor.HttpContext.Returns(new DefaultHttpContext { User = principal });
        services.Replace(ServiceDescriptor.Singleton(httpContextAccessor));
        return services.BuildServiceProvider(validateScopes: true);
    }

    private static ClaimsPrincipal CreateAuthenticatedPrincipal(params (string Type, string Value)[] claims)
        => new(new ClaimsIdentity(claims.Select(static c => new Claim(c.Type, c.Value)), "Test"));

    private static AuthenticationStateProvider CreateAuthStateProvider(ClaimsPrincipal principal)
    {
        AuthenticationStateProvider provider = Substitute.For<AuthenticationStateProvider>();
        provider.GetAuthenticationStateAsync()
            .Returns(Task.FromResult(new AuthenticationState(principal)));
        return provider;
    }
}
