using Hexalith.Folders.Server.Authentication;
using Hexalith.Folders.Testing.Paths;

using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.FileProviders;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Options;
using Shouldly;
using Xunit;

namespace Hexalith.Folders.Server.Tests.Authentication;

public sealed class FoldersProductionAuthenticationTests
{
    [Fact]
    public void ProductionAuthenticationShouldConfigureFrozenS2JwtBearerOptions()
    {
        using ServiceProvider provider = Services(new Dictionary<string, string?>
        {
            ["Folders:Authentication:Authority"] = "https://oidc.example.invalid/realms/folders",
            ["Folders:Authentication:MetadataAddress"] = "https://oidc.example.invalid/realms/folders/.well-known/openid-configuration",
            ["Folders:Authentication:ValidIssuer"] = "https://oidc.example.invalid/realms/folders",
            ["Folders:Authentication:Audience"] = "api://hexalith-folders.example.invalid",
            ["Folders:Authentication:RequireHttpsMetadata"] = "true",
        }).BuildServiceProvider();

        JwtBearerOptions options = provider.GetRequiredService<IOptionsMonitor<JwtBearerOptions>>()
            .Get(JwtBearerDefaults.AuthenticationScheme);

        options.MapInboundClaims.ShouldBeFalse();
        options.RequireHttpsMetadata.ShouldBeTrue();
        options.AutomaticRefreshInterval.ShouldBe(TimeSpan.FromMinutes(10));
        options.RefreshInterval.ShouldBe(TimeSpan.FromMinutes(1));
        options.TokenValidationParameters.ClockSkew.ShouldBe(TimeSpan.FromMinutes(1));
        options.TokenValidationParameters.RequireExpirationTime.ShouldBeTrue();
        options.TokenValidationParameters.RequireSignedTokens.ShouldBeTrue();
        options.TokenValidationParameters.ValidateIssuer.ShouldBeTrue();
        options.TokenValidationParameters.ValidIssuer.ShouldBe("https://oidc.example.invalid/realms/folders");
        options.TokenValidationParameters.ValidateAudience.ShouldBeTrue();
        options.TokenValidationParameters.ValidAudience.ShouldBeNull();
        options.TokenValidationParameters.ValidAudiences.ShouldBe(["api://hexalith-folders.example.invalid"]);
        options.TokenValidationParameters.IgnoreTrailingSlashWhenValidatingAudience.ShouldBeFalse();
        options.TokenValidationParameters.ValidAlgorithms.ShouldBe([Microsoft.IdentityModel.Tokens.SecurityAlgorithms.RsaSha256]);
        options.TokenValidationParameters.ValidateLifetime.ShouldBeTrue();
        options.TokenValidationParameters.ValidateIssuerSigningKey.ShouldBeTrue();
        options.TokenValidationParameters.NameClaimType.ShouldBe("sub");
    }

    [Fact]
    public async Task ProductionValidatorShouldRejectNonJwtBearerScheme()
    {
        ServiceCollection services = new();
        services.AddSingleton<IHostEnvironment>(new StubEnvironment("Production"));
        services.AddOptions<FoldersOidcOptions>().Configure(static options =>
        {
            options.Authority = "https://oidc.example.invalid/realms/folders";
            options.ValidIssuer = "https://oidc.example.invalid/realms/folders";
            options.Audience = "api://hexalith-folders.example.invalid";
            options.RequireHttpsMetadata = true;
        });
        services.AddAuthentication(CookieAuthenticationDefaults.AuthenticationScheme).AddCookie();
        services.AddSingleton<IHostedService, FoldersAuthSchemeValidator>();

        using ServiceProvider provider = services.BuildServiceProvider();
        IHostedService validator = provider.GetRequiredService<IHostedService>();

        InvalidOperationException ex = await Should.ThrowAsync<InvalidOperationException>(
            () => validator.StartAsync(TestContext.Current.CancellationToken));
        ex.Message.ShouldContain("JWT bearer scheme");
    }

    [Fact]
    public async Task ProductionValidatorShouldRejectMissingIssuerOrAudiencePins()
    {
        using ServiceProvider provider = Services(new Dictionary<string, string?>
        {
            ["Folders:Authentication:MetadataAddress"] = "https://oidc.example.invalid/realms/folders/.well-known/openid-configuration",
            ["Folders:Authentication:RequireHttpsMetadata"] = "true",
        }).BuildServiceProvider();

        IHostedService validator = provider.GetServices<IHostedService>().OfType<FoldersAuthSchemeValidator>().Single();

        OptionsValidationException ex = await Should.ThrowAsync<OptionsValidationException>(
            () => validator.StartAsync(TestContext.Current.CancellationToken));
        ex.Failures.ShouldContain(static failure => failure.Contains("Audience", StringComparison.Ordinal));
        ex.Failures.ShouldContain(static failure => failure.Contains("ValidIssuer", StringComparison.Ordinal));
    }

    [Fact]
    public async Task ProductionValidatorShouldRejectMissingMetadataAndUnsafeMetadataTransport()
    {
        using ServiceProvider provider = Services(new Dictionary<string, string?>
        {
            ["Folders:Authentication:Audience"] = "api://hexalith-folders.example.invalid",
            ["Folders:Authentication:ValidIssuer"] = "https://oidc.example.invalid/realms/folders",
            ["Folders:Authentication:Authority"] = "http://oidc.example.invalid/realms/folders",
            ["Folders:Authentication:RequireHttpsMetadata"] = "false",
        }).BuildServiceProvider();

        IHostedService validator = provider.GetServices<IHostedService>().OfType<FoldersAuthSchemeValidator>().Single();

        OptionsValidationException ex = await Should.ThrowAsync<OptionsValidationException>(
            () => validator.StartAsync(TestContext.Current.CancellationToken));
        ex.Failures.ShouldContain(static failure => failure.Contains("RequireHttpsMetadata", StringComparison.Ordinal));
        ex.Failures.ShouldContain(static failure => failure.Contains("Authority", StringComparison.Ordinal));
        ex.Failures.ShouldContain(static failure => failure.Contains("absolute HTTPS URI", StringComparison.Ordinal));
    }

    [Fact]
    public async Task ProductionValidatorShouldRejectMissingAuthorityAndMetadataAddress()
    {
        using ServiceProvider provider = Services(new Dictionary<string, string?>
        {
            ["Folders:Authentication:Audience"] = "api://hexalith-folders.example.invalid",
            ["Folders:Authentication:ValidIssuer"] = "https://oidc.example.invalid/realms/folders",
            ["Folders:Authentication:RequireHttpsMetadata"] = "true",
        }).BuildServiceProvider();

        IHostedService validator = provider.GetServices<IHostedService>().OfType<FoldersAuthSchemeValidator>().Single();

        OptionsValidationException ex = await Should.ThrowAsync<OptionsValidationException>(
            () => validator.StartAsync(TestContext.Current.CancellationToken));
        ex.Failures.ShouldContain(static failure => failure.Contains("Authority or MetadataAddress", StringComparison.Ordinal));
    }

    [Fact]
    public async Task ProductionAuthenticationShouldSupportMetadataAddressOnlyConfigWithHardenedParameters()
    {
        using ServiceProvider provider = Services(new Dictionary<string, string?>
        {
            ["Folders:Authentication:MetadataAddress"] = "https://oidc.example.invalid/realms/folders/.well-known/openid-configuration",
            ["Folders:Authentication:ValidIssuer"] = "https://oidc.example.invalid/realms/folders",
            ["Folders:Authentication:Audience"] = "api://hexalith-folders.example.invalid",
            ["Folders:Authentication:RequireHttpsMetadata"] = "true",
        }).BuildServiceProvider();

        JwtBearerOptions options = provider.GetRequiredService<IOptionsMonitor<JwtBearerOptions>>()
            .Get(JwtBearerDefaults.AuthenticationScheme);

        options.Authority.ShouldBeNull();
        options.MetadataAddress.ShouldBe("https://oidc.example.invalid/realms/folders/.well-known/openid-configuration");
        options.RequireHttpsMetadata.ShouldBeTrue();
        options.MapInboundClaims.ShouldBeFalse();
        options.TokenValidationParameters.ClockSkew.ShouldBe(TimeSpan.FromMinutes(1));
        options.TokenValidationParameters.ValidIssuer.ShouldBe("https://oidc.example.invalid/realms/folders");
        options.TokenValidationParameters.ValidAudiences.ShouldBe(["api://hexalith-folders.example.invalid"]);
        options.TokenValidationParameters.IgnoreTrailingSlashWhenValidatingAudience.ShouldBeFalse();
        options.TokenValidationParameters.ValidAlgorithms.ShouldBe([Microsoft.IdentityModel.Tokens.SecurityAlgorithms.RsaSha256]);

        IHostedLifecycleService validator = provider.GetServices<IHostedService>()
            .OfType<FoldersAuthSchemeValidator>()
            .Single();
        await validator.StartingAsync(TestContext.Current.CancellationToken);
    }

    [Fact]
    public void ProductionAuthenticationShouldNotLeakLegacySigningKeyWhenPrimaryAuthorityIsSet()
    {
        using ServiceProvider provider = Services(new Dictionary<string, string?>
        {
            ["Folders:Authentication:Authority"] = "https://oidc.example.invalid/realms/folders",
            ["Folders:Authentication:ValidIssuer"] = "https://oidc.example.invalid/realms/folders",
            ["Folders:Authentication:Audience"] = "api://hexalith-folders.example.invalid",
            ["Folders:Authentication:RequireHttpsMetadata"] = "true",
            ["Authentication:JwtBearer:SigningKey"] = "legacy-dev-key-that-must-not-leak-0123456789",
        }).BuildServiceProvider();

        JwtBearerOptions options = provider.GetRequiredService<IOptionsMonitor<JwtBearerOptions>>()
            .Get(JwtBearerDefaults.AuthenticationScheme);

        options.Authority.ShouldBe("https://oidc.example.invalid/realms/folders");
        options.TokenValidationParameters.IssuerSigningKey.ShouldBeNull();
        options.TokenValidationParameters.ValidAlgorithms.ShouldBe([Microsoft.IdentityModel.Tokens.SecurityAlgorithms.RsaSha256]);
    }

    [Fact]
    public void TestEnvironmentShouldConfigureHardenedJwtOptionsRatherThanDisablingReceiver()
    {
        IConfiguration configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["Folders:Authentication:Authority"] = "http://127.0.0.1:8085/realms/folders",
                ["Folders:Authentication:ValidIssuer"] = "http://127.0.0.1:8085/realms/folders",
                ["Folders:Authentication:Audience"] = "folders",
                ["Folders:Authentication:RequireHttpsMetadata"] = "false",
            })
            .Build();

        ServiceCollection services = new();
        StubEnvironment testEnv = new("Test");
        services.AddSingleton<IHostEnvironment>(testEnv);
        services.AddFoldersProductionAuthentication(configuration, testEnv);

        using ServiceProvider provider = services.BuildServiceProvider();
        JwtBearerOptions options = provider.GetRequiredService<IOptionsMonitor<JwtBearerOptions>>()
            .Get(JwtBearerDefaults.AuthenticationScheme);

        options.Authority.ShouldBe("http://127.0.0.1:8085/realms/folders");
        options.TokenValidationParameters.ValidIssuer.ShouldBe("http://127.0.0.1:8085/realms/folders");
        options.TokenValidationParameters.ValidAudiences.ShouldBe(["folders"]);
        options.TokenValidationParameters.ValidAlgorithms.ShouldBe([Microsoft.IdentityModel.Tokens.SecurityAlgorithms.RsaSha256]);
        options.TokenValidationParameters.ClockSkew.ShouldBe(TimeSpan.FromMinutes(1));
    }

    [Fact]
    public async Task ProductionValidatorRunsPreBindInStartingAsyncAndRejectsTamperedAlgorithmsOrUserInfo()
    {
        using ServiceProvider invalidUserInfo = Services(new Dictionary<string, string?>
        {
            ["Folders:Authentication:Authority"] = "https://user:pass@oidc.example.invalid/realms/folders",
            ["Folders:Authentication:ValidIssuer"] = "https://oidc.example.invalid/realms/folders",
            ["Folders:Authentication:Audience"] = "api://hexalith-folders.example.invalid",
            ["Folders:Authentication:RequireHttpsMetadata"] = "true",
        }).BuildServiceProvider();
        IHostedLifecycleService userInfoValidator = invalidUserInfo.GetServices<IHostedService>()
            .OfType<FoldersAuthSchemeValidator>()
            .Single();
        await Should.ThrowAsync<OptionsValidationException>(
            () => userInfoValidator.StartingAsync(TestContext.Current.CancellationToken));

        ServiceCollection tamperedServices = Services(new Dictionary<string, string?>
        {
            ["Folders:Authentication:Authority"] = "https://oidc.example.invalid/realms/folders",
            ["Folders:Authentication:ValidIssuer"] = "https://oidc.example.invalid/realms/folders",
            ["Folders:Authentication:Audience"] = "api://hexalith-folders.example.invalid",
            ["Folders:Authentication:RequireHttpsMetadata"] = "true",
        });
        tamperedServices.PostConfigure<JwtBearerOptions>(JwtBearerDefaults.AuthenticationScheme, static jwt =>
        {
            jwt.TokenValidationParameters.ValidAlgorithms = [Microsoft.IdentityModel.Tokens.SecurityAlgorithms.HmacSha256];
            jwt.TokenValidationParameters.ClockSkew = TimeSpan.FromMinutes(5);
        });
        using ServiceProvider tamperedProvider = tamperedServices.BuildServiceProvider();
        IHostedLifecycleService tamperedValidator = tamperedProvider.GetServices<IHostedService>()
            .OfType<FoldersAuthSchemeValidator>()
            .Single();
        InvalidOperationException ex = await Should.ThrowAsync<InvalidOperationException>(
            () => tamperedValidator.StartingAsync(TestContext.Current.CancellationToken));
        ex.Message.ShouldContain("asymmetric algorithm allowlist");
        ex.Message.ShouldContain("frozen S-2 token validation parameters");
    }

    [Fact]
    public void InvalidConfigurationNeverSilentlyDowngradesJwtBearerOptions()
    {
        using ServiceProvider provider = Services(new Dictionary<string, string?>
        {
            ["Folders:Authentication:Audience"] = "folders",
            ["Folders:Authentication:ValidIssuer"] = "https://oidc.example.invalid/realms/folders",
            ["Folders:Authentication:AllowedAlgorithms:0"] = "HS256",
            ["Folders:Authentication:Authority"] = "https://oidc.example.invalid/realms/folders",
            ["Folders:Authentication:RequireHttpsMetadata"] = "true",
        }).BuildServiceProvider();

        JwtBearerOptions options = provider.GetRequiredService<IOptionsMonitor<JwtBearerOptions>>()
            .Get(JwtBearerDefaults.AuthenticationScheme);

        options.Authority.ShouldBeNull();
        options.MetadataAddress.ShouldBeNullOrWhiteSpace();
        options.TokenValidationParameters.ValidAlgorithms.ShouldBeEmpty();
        options.TokenValidationParameters.ValidAudiences.ShouldBeEmpty();
        options.TokenValidationParameters.IgnoreTrailingSlashWhenValidatingAudience.ShouldBeFalse();
    }

    [Fact]
    public void ProgramShouldUseAuthenticationBeforeAuthorizationAndEndpointMapping()
    {
        // Program.cs delegates its pipeline to the extracted host composition.
        File.ReadAllText(RepositoryPath("src/Hexalith.Folders.Server/Program.cs"))
            .ShouldContain("app.UseFoldersServerPipeline();", Case.Sensitive);
        string program = File.ReadAllText(RepositoryPath("src/Hexalith.Folders.Server/FoldersServerHostComposition.cs"));
        int authentication = program.IndexOf("app.UseAuthentication();", StringComparison.Ordinal);
        int authorization = program.IndexOf("app.UseAuthorization();", StringComparison.Ordinal);
        int endpoints = program.IndexOf("app.MapFoldersServerEndpoints();", StringComparison.Ordinal);

        authentication.ShouldBeGreaterThanOrEqualTo(0);
        authorization.ShouldBeGreaterThan(authentication);
        endpoints.ShouldBeGreaterThan(authorization);
    }

    private static ServiceCollection Services(IReadOnlyDictionary<string, string?> values)
    {
        IConfiguration configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(values)
            .Build();

        ServiceCollection services = new();
        services.AddSingleton<IHostEnvironment>(new StubEnvironment("Production"));
        services.AddFoldersProductionAuthentication(configuration, new StubEnvironment("Production"));
        services.AddSingleton<IHostedService, FoldersAuthSchemeValidator>();
        return services;
    }

    private static string RepositoryPath(string relativePath)
        => RepositoryTestPaths.ResolveArtifactPath(relativePath);

    private sealed class StubEnvironment(string environmentName) : IHostEnvironment
    {
        public string EnvironmentName { get; set; } = environmentName;

        public string ApplicationName { get; set; } = "Hexalith.Folders.Server.Tests";

        public string ContentRootPath { get; set; } = Directory.GetCurrentDirectory();

        public IFileProvider ContentRootFileProvider { get; set; } = null!;
    }
}
