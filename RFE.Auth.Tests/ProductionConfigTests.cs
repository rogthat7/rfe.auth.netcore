using System;
using System.Collections.Generic;
using System.IdentityModel.Tokens.Jwt;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Net.Sockets;
using System.Security.Claims;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Text;
using System.Threading.Tasks;
using AutoMapper;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Microsoft.IdentityModel.Tokens;
using Moq;
using Newtonsoft.Json;
using NUnit.Framework;
using OpenIddict.Validation.AspNetCore;
using RFE.Auth.API.Controllers;
using RFE.Auth.API.Helpers;
using RFE.Auth.API.Models;
using RFE.Auth.API.Models.User;
using RFE.Auth.Core.Interfaces.Repositories;
using RFE.Auth.Core.Interfaces.Services;
using RFE.Auth.Core.Models.License;
using RFE.Auth.Core.Models.Shared;
using RFE.Auth.Core.Models.User;
using RFE.Auth.Core.Services;

namespace RFE.Auth.Tests
{
    [TestFixture]
    public class ProductionConfigTests
    {
        private static IConfiguration BuildConfig(IDictionary<string, string?> values)
        {
            return new ConfigurationBuilder()
                .AddInMemoryCollection(values)
                .Build();
        }

        [Test]
        public void ResolveOpenIddictIssuer_PrefersExplicitIssuer_ThenRenderUrl_ThenLocalhost()
        {
            var explicitConfig = BuildConfig(new Dictionary<string, string?>
            {
                ["OpenIddict:Issuer"] = "https://auth.example.com",
                ["RENDER_EXTERNAL_URL"] = "https://rfe-auth-api.onrender.com"
            });
            Assert.That(RFE.Auth.API.Helpers.ServiceCollectionExtensions.ResolveOpenIddictIssuer(explicitConfig),
                Is.EqualTo("https://auth.example.com/"));

            var renderConfig = BuildConfig(new Dictionary<string, string?>
            {
                ["RENDER_EXTERNAL_URL"] = "https://rfe-auth-api.onrender.com"
            });
            Assert.That(RFE.Auth.API.Helpers.ServiceCollectionExtensions.ResolveOpenIddictIssuer(renderConfig),
                Is.EqualTo("https://rfe-auth-api.onrender.com/"));

            var emptyConfig = BuildConfig(new Dictionary<string, string?>());
            Assert.That(RFE.Auth.API.Helpers.ServiceCollectionExtensions.ResolveOpenIddictIssuer(emptyConfig),
                Is.EqualTo("https://localhost:5001/"));
        }

        [Test]
        public void ResolveAllowedOrigins_ParsesCommaSeparatedStringAndArray()
        {
            var stringConfig = BuildConfig(new Dictionary<string, string?>
            {
                ["AllowedOrigins"] = "https://rfe-auth-web.onrender.com/, https://glam.onrender.com ; https://rfe-auth-web.onrender.com"
            });
            var parsedFromString = RFE.Auth.API.Helpers.ServiceCollectionExtensions.ResolveAllowedOrigins(stringConfig);
            Assert.That(parsedFromString, Is.EqualTo(new[]
            {
                "https://rfe-auth-web.onrender.com",
                "https://glam.onrender.com"
            }));

            var arrayConfig = BuildConfig(new Dictionary<string, string?>
            {
                ["AllowedOrigins:0"] = "https://app1.example.com/",
                ["AllowedOrigins:1"] = "https://app2.example.com"
            });
            var parsedFromArray = RFE.Auth.API.Helpers.ServiceCollectionExtensions.ResolveAllowedOrigins(arrayConfig);
            Assert.That(parsedFromArray, Is.EqualTo(new[]
            {
                "https://app1.example.com",
                "https://app2.example.com"
            }));
        }

        [Test]
        public void LoadCertificateFromBase64_LoadsValidPkcs12Certificate()
        {
            using var rsa = RSA.Create(2048);
            var req = new CertificateRequest("CN=rfe-auth-test", rsa, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
            using var cert = req.CreateSelfSigned(DateTimeOffset.UtcNow.AddDays(-1), DateTimeOffset.UtcNow.AddDays(30));
            var pfxBytes = cert.Export(X509ContentType.Pfx, "test-secret");
            var base64 = Convert.ToBase64String(pfxBytes);

            using var loaded = RFE.Auth.API.Helpers.ServiceCollectionExtensions.LoadCertificateFromBase64(base64, "test-secret");
            Assert.That(loaded.Subject, Is.EqualTo("CN=rfe-auth-test"));
            Assert.That(loaded.HasPrivateKey, Is.True);
        }

        [Test]
        public void AddOpenIddictServer_InProductionWithoutCerts_RegistersSuccessfully()
        {
            var services = new ServiceCollection();
            var config = BuildConfig(new Dictionary<string, string?>
            {
                ["OpenIddict:Issuer"] = "https://rfe-auth-api.onrender.com/"
            });

            var envMock = new Mock<IWebHostEnvironment>();
            envMock.Setup(e => e.EnvironmentName).Returns(Environments.Production);

            Assert.DoesNotThrow(() => services.AddOpenIddictServer(config, envMock.Object));
        }

        [Test]
        public void ShouldSeedDemoUsers_GatesOnDevelopmentOrSeedDemoUsersFlag()
        {
            var devEnv = new Mock<IWebHostEnvironment>();
            devEnv.Setup(e => e.EnvironmentName).Returns(Environments.Development);

            var prodEnv = new Mock<IWebHostEnvironment>();
            prodEnv.Setup(e => e.EnvironmentName).Returns(Environments.Production);

            var emptyConfig = BuildConfig(new Dictionary<string, string?>());
            var enabledConfig = BuildConfig(new Dictionary<string, string?> { ["SeedDemoUsers"] = "true" });

            Assert.That(PrepDB.ShouldSeedDemoUsers(devEnv.Object, emptyConfig), Is.True);
            Assert.That(PrepDB.ShouldSeedDemoUsers(prodEnv.Object, emptyConfig), Is.False);
            Assert.That(PrepDB.ShouldSeedDemoUsers(prodEnv.Object, enabledConfig), Is.True);
        }

        [Test]
        public void BuildClientRedirectUris_IncludesClientAppUrlAndConfiguredRedirectUris()
        {
            var config = BuildConfig(new Dictionary<string, string?>
            {
                ["ClientAppUrl"] = "https://rfe-auth-web.onrender.com/",
                ["OpenIddict:RedirectUris"] = "https://glam.onrender.com/oauth-callback;https://admin.onrender.com/callback"
            });

            var uris = PrepDB.BuildClientRedirectUris(config, new[] { "http://localhost:3001/oauth-callback" });
            var uriStrings = uris.Select(u => u.AbsoluteUri).ToList();

            Assert.That(uriStrings, Does.Contain("http://localhost:3001/oauth-callback"));
            Assert.That(uriStrings, Does.Contain("https://rfe-auth-web.onrender.com/oauth-callback"));
            Assert.That(uriStrings, Does.Contain("https://rfe-auth-web.onrender.com/signin-oidc"));
            Assert.That(uriStrings, Does.Contain("https://rfe-auth-web.onrender.com/callback"));
            Assert.That(uriStrings, Does.Contain("https://rfe-auth-web.onrender.com/"));
            Assert.That(uriStrings, Does.Contain("https://glam.onrender.com/oauth-callback"));
            Assert.That(uriStrings, Does.Contain("https://admin.onrender.com/callback"));
        }

        [Test]
        public void IsTransientDatabaseException_DetectsTransientNetworkErrors()
        {
            Assert.That(PrepDB.IsTransientDatabaseException(new TimeoutException("timeout")), Is.True);
            Assert.That(PrepDB.IsTransientDatabaseException(new InvalidOperationException("wrap", new SocketException())), Is.True);
            Assert.That(PrepDB.IsTransientDatabaseException(new InvalidOperationException("non-transient")), Is.False);
        }

        [Test]
        public async Task UserController_RegisterAndConfirmEmail_UsesConfiguredUrls()
        {
            var userServiceMock = new Mock<IUserService>();
            userServiceMock.Setup(s => s.GetAllRegisteredUsers()).ReturnsAsync(new List<AuthUserByIdGetResponse>());
            userServiceMock.Setup(s => s.AddNewAuthUser(It.IsAny<AuthUser>(), It.IsAny<string>(), It.IsAny<string>()))
                .Returns(Task.CompletedTask);
            userServiceMock.Setup(s => s.MarkUserAsVerified(It.IsAny<string>()))
                .Returns(Task.CompletedTask);

            var mapperMock = new Mock<IMapper>();
            mapperMock.Setup(m => m.Map<AuthUser>(It.IsAny<AuthUserAddPostRequestDto>()))
                .Returns(new AuthUser { Username = "user@example.com", Email = "user@example.com" });

            var emailSenderMock = new Mock<IEmailSender>();
            emailSenderMock.Setup(s => s.SendUserConfirmationEmail(It.IsAny<AuthUser>(), It.IsAny<string>(), It.IsAny<string>()))
                .ReturnsAsync(false);

            var jwtOptions = Options.Create(new JwtOptions
            {
                Secret = "SuperSecretKeyForTestingThatIsLongEnoughToNotThrowErrors",
                Issuer = "rfe.auth.service",
                JwtKeyForEmail = "SuperSecretKeyForEmailTestingConfirmation"
            });

            var config = BuildConfig(new Dictionary<string, string?>
            {
                ["ApiBaseUrl"] = "https://rfe-auth-api.onrender.com/",
                ["ClientAppUrl"] = "https://rfe-auth-web.onrender.com/"
            });

            var controller = new UserController(
                userServiceMock.Object,
                new Mock<IJwtAuthenticationService>().Object,
                mapperMock.Object,
                emailSenderMock.Object,
                new Mock<ISmsSender>().Object,
                jwtOptions,
                new Mock<IAuthService>().Object,
                new Mock<DatabaseContext>(new DbContextOptions<DatabaseContext>()).Object,
                new Mock<ILogger<UserController>>().Object,
                config);

            controller.ControllerContext = new ControllerContext
            {
                HttpContext = new DefaultHttpContext()
            };

            var regResult = await controller.Register(new RegisterRequestModel
            {
                Email = "user@example.com",
                Password = "Password123"
            }) as OkObjectResult;

            Assert.That(regResult, Is.Not.Null);
            var devLink = regResult!.Value?.GetType().GetProperty("devLink")?.GetValue(regResult.Value) as string;
            Assert.That(devLink, Does.StartWith("https://rfe-auth-api.onrender.com/api/auth/v1/User/confirmuserwithconfirmationlink?tokenPayload="));

            var tokenPayload = devLink!.Split("tokenPayload=")[1];
            var confirmResult = await controller.ConfirmUserWithEmailLink(tokenPayload) as RedirectResult;
            Assert.That(confirmResult, Is.Not.Null);
            Assert.That(confirmResult!.Url, Is.EqualTo("https://rfe-auth-web.onrender.com/verify-email?status=confirmed"));
        }

        [Test]
        public async Task EmailSender_UsesConfiguredApiAndClientUrls()
        {
            var handler = new CapturingHttpMessageHandler();
            var httpClient = new HttpClient(handler);
            var httpFactoryMock = new Mock<IHttpClientFactory>();
            httpFactoryMock.Setup(f => f.CreateClient("CommunicationService")).Returns(httpClient);

            var commConfig = Options.Create(new CommunicationServiceConfiguration
            {
                BaseUrl = "https://rfe-comm-api.onrender.com"
            });
            var jwtOptions = Options.Create(new JwtOptions
            {
                Secret = "SuperSecretKeyForTestingThatIsLongEnoughToNotThrowErrors",
                Issuer = "rfe.auth.service",
                JwtKeyForEmail = "SuperSecretKeyForEmailTestingConfirmation"
            });
            var config = BuildConfig(new Dictionary<string, string?>
            {
                ["ApiBaseUrl"] = "https://rfe-auth-api.onrender.com/",
                ["ClientAppUrl"] = "https://rfe-auth-web.onrender.com/"
            });

            var emailSender = new EmailSender(
                commConfig,
                httpFactoryMock.Object,
                new Mock<ILogger<EmailSender>>().Object,
                jwtOptions,
                config);

            var sent = await emailSender.SendUserConfirmationEmail(
                new AuthUser { Email = "user@example.com", Username = "user@example.com" },
                "appUser",
                "rfe-auth");

            Assert.That(sent, Is.True);
            Assert.That(handler.LastBody, Does.Contain("https://rfe-auth-api.onrender.com/api/auth/v1/User/confirmuserwithconfirmationlink?tokenPayload="));
            Assert.That(handler.LastBody, Does.Contain("https://rfe-auth-web.onrender.com"));
            Assert.That(handler.LastBody, Does.Not.Contain("localhost"));
        }

        [Test]
        public async Task ServiceRegistration_RegistersAdminOnlyPolicyAndLicenseServices_WhenConfiguredInProduction()
        {
            using var ecdsa = ECDsa.Create(ECCurve.NamedCurves.nistP256);
            var privatePem = ecdsa.ExportPkcs8PrivateKeyPem();

            var config = BuildConfig(new Dictionary<string, string?>
            {
                ["ASPNETCORE_ENVIRONMENT"] = Environments.Production,
                ["ConnectionStrings:DefaultConection"] = "Host=localhost;Port=5436;Database=rfe-auth;Username=postgres;Password=test",
                ["JwtConfig:Secret"] = "SuperSecretKeyForTestingThatIsLongEnoughToNotThrowErrors",
                ["JwtConfig:Issuer"] = "rfe.auth.service",
                ["OpenIddict:Issuer"] = "https://rfe-auth-api.onrender.com/",
                ["LicenseSigning:PrivateKeyPem"] = privatePem,
                ["LicenseSigning:DefaultLeaseTtlSeconds"] = "86400",
                ["LicenseSigning:DefaultGraceSeconds"] = "259200"
            });

            var envMock = new Mock<IWebHostEnvironment>();
            envMock.SetupGet(e => e.EnvironmentName).Returns(Environments.Production);

            var services = new ServiceCollection();
            services.AddLogging();
            services.AddSingleton<IConfiguration>(config);
            services.AddSingleton<IWebHostEnvironment>(envMock.Object);
            services.AddSingleton<IHostEnvironment>(envMock.Object);
            services.AddCustomOptions(config)
                .AddJwtAndGoogleAuthentication(config, envMock.Object)
                .AddAppServicesAndRepositories(config)
                .AddLicenseRequestRateLimiting();

            await using var provider = services.BuildServiceProvider();

            var policyProvider = provider.GetRequiredService<IAuthorizationPolicyProvider>();
            var adminPolicy = await policyProvider.GetPolicyAsync("AdminOnly");
            Assert.That(adminPolicy, Is.Not.Null);
            Assert.That(adminPolicy!.AuthenticationSchemes, Does.Contain(JwtBearerDefaults.AuthenticationScheme));
            Assert.That(adminPolicy.AuthenticationSchemes, Does.Contain(OpenIddictValidationAspNetCoreDefaults.AuthenticationScheme));

            var authService = provider.GetRequiredService<IAuthorizationService>();
            var roleClaimAdmin = new ClaimsPrincipal(new ClaimsIdentity(new[] { new Claim(ClaimTypes.Role, "admin") }, "Test"));
            var rawRoleAdmin = new ClaimsPrincipal(new ClaimsIdentity(new[] { new Claim("role", "Admin") }, "Test"));
            var nonAdmin = new ClaimsPrincipal(new ClaimsIdentity(new[] { new Claim("role", "appUser") }, "Test"));

            Assert.That((await authService.AuthorizeAsync(roleClaimAdmin, "AdminOnly")).Succeeded, Is.True);
            Assert.That((await authService.AuthorizeAsync(rawRoleAdmin, "AdminOnly")).Succeeded, Is.True);
            Assert.That((await authService.AuthorizeAsync(nonAdmin, "AdminOnly")).Succeeded, Is.False);

            using var scope = provider.CreateScope();
            Assert.That(scope.ServiceProvider.GetRequiredService<ILicenseCryptoService>(), Is.Not.Null);
            Assert.That(scope.ServiceProvider.GetRequiredService<ILicenseRepository>(), Is.Not.Null);
            Assert.That(scope.ServiceProvider.GetRequiredService<ILicenseService>(), Is.Not.Null);
            Assert.That(scope.ServiceProvider.GetRequiredService<ILicenseRequestRepository>(), Is.Not.Null);
            Assert.That(scope.ServiceProvider.GetRequiredService<ILicenseRequestService>(), Is.Not.Null);
            Assert.That(provider.GetRequiredService<IOptions<RateLimiterOptions>>().Value, Is.Not.Null);
        }

        [Test]
        public void LicenseCryptoServiceResolution_InProductionWithoutKey_FailsFastWithInvalidOperationException()
        {
            var config = BuildConfig(new Dictionary<string, string?>
            {
                ["ASPNETCORE_ENVIRONMENT"] = Environments.Production,
                ["ConnectionStrings:DefaultConection"] = "Host=localhost;Port=5436;Database=rfe-auth;Username=postgres;Password=test",
                ["JwtConfig:Secret"] = "SuperSecretKeyForTestingThatIsLongEnoughToNotThrowErrors"
            });

            var envMock = new Mock<IWebHostEnvironment>();
            envMock.SetupGet(e => e.EnvironmentName).Returns(Environments.Production);

            var services = new ServiceCollection();
            services.AddLogging();
            services.AddSingleton<IConfiguration>(config);
            services.AddSingleton<IWebHostEnvironment>(envMock.Object);
            services.AddSingleton<IHostEnvironment>(envMock.Object);
            services.AddCustomOptions(config)
                .AddAppServicesAndRepositories(config);

            using var provider = services.BuildServiceProvider();

            Assert.Throws<InvalidOperationException>(() => provider.GetRequiredService<ILicenseCryptoService>());

            var hostedServices = provider.GetServices<IHostedService>();
            var startupValidator = hostedServices.FirstOrDefault(s => s.GetType().Name == "LicenseCryptoStartupValidator");
            Assert.That(startupValidator, Is.Not.Null);
            Assert.Throws<InvalidOperationException>(() =>
                startupValidator!.StartAsync(System.Threading.CancellationToken.None).GetAwaiter().GetResult());
        }

        private sealed class CapturingHttpMessageHandler : HttpMessageHandler
        {
            public string? LastBody { get; private set; }

            protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, System.Threading.CancellationToken cancellationToken)
            {
                LastBody = request.Content != null
                    ? await request.Content.ReadAsStringAsync(cancellationToken)
                    : null;
                return new HttpResponseMessage(HttpStatusCode.OK);
            }
        }
    }
}
