using System;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Reflection;
using System.Security.Claims;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Moq;
using Newtonsoft.Json;
using NUnit.Framework;
using RFE.Auth.API.Controllers;
using RFE.Auth.Core.Interfaces.Services;
using RFE.Auth.Core.Models.License;

namespace RFE.Auth.Tests
{
    [TestFixture]
    public class LicenseControllerTests
    {
        [Test]
        public void ControllerActions_HaveExpectedAuthorizationAttributes()
        {
            var controllerType = typeof(LicenseController);

            var adminMethods = new[]
            {
                nameof(LicenseController.IssueLicense),
                nameof(LicenseController.ListLicenses),
                nameof(LicenseController.GetLicenseById),
                nameof(LicenseController.UpdateLicense),
                nameof(LicenseController.RevokeLicense),
                nameof(LicenseController.ForceDeactivateActivation)
            };

            foreach (var methodName in adminMethods)
            {
                var method = controllerType.GetMethod(methodName)!;
                Assert.That(method, Is.Not.Null, $"Missing method {methodName}");
                var auth = method.GetCustomAttribute<AuthorizeAttribute>();
                Assert.That(auth, Is.Not.Null, $"{methodName} must require authorization");
                Assert.That(auth!.Policy, Is.EqualTo("AdminOnly"), $"{methodName} must use AdminOnly policy");
                Assert.That(method.GetCustomAttribute<AllowAnonymousAttribute>(), Is.Null, $"{methodName} must not allow anonymous access");
            }

            var publicMethods = new[]
            {
                nameof(LicenseController.Verify),
                nameof(LicenseController.Deactivate),
                nameof(LicenseController.GetJwks)
            };

            foreach (var methodName in publicMethods)
            {
                var method = controllerType.GetMethod(methodName)!;
                Assert.That(method, Is.Not.Null, $"Missing method {methodName}");
                Assert.That(method.GetCustomAttribute<AllowAnonymousAttribute>(), Is.Not.Null, $"{methodName} must allow anonymous access");
                Assert.That(method.GetCustomAttribute<AuthorizeAttribute>(), Is.Null, $"{methodName} must not have [Authorize]");
            }

            var jwksMethod = controllerType.GetMethod(nameof(LicenseController.GetJwks))!;
            var routeTemplates = jwksMethod.GetCustomAttributes<HttpGetAttribute>().Select(a => a.Template).ToArray();
            Assert.That(routeTemplates, Does.Contain("/.well-known/license-jwks.json"));
            Assert.That(routeTemplates, Does.Contain("jwks.json"));
        }

        [TestCase(ClaimTypes.NameIdentifier)]
        [TestCase("sub")]
        [TestCase("userId")]
        public async Task IssueLicense_Returns201Created_AndExtractsCreatedByUserIdFromSupportedClaims(string claimType)
        {
            var expectedUserId = Guid.NewGuid();
            var serviceMock = new Mock<ILicenseService>();
            serviceMock.Setup(s => s.IssueLicenseAsync(It.IsAny<IssueLicenseRequest>(), expectedUserId))
                .ReturnsAsync(LicenseServiceResult<IssueLicenseResponse>.Ok(
                    new IssueLicenseResponse
                    {
                        LicenseId = Guid.NewGuid(),
                        AppId = "sa-gallery",
                        ProductKey = "rfe_lic_secret",
                        KeyPrefix = "rfe_lic_secret",
                        Status = "Active",
                        MaxInstances = 1,
                        CreatedAt = DateTime.UtcNow
                    },
                    StatusCodes.Status201Created));

            var controller = new LicenseController(serviceMock.Object)
            {
                ControllerContext = new ControllerContext
                {
                    HttpContext = new DefaultHttpContext
                    {
                        User = new ClaimsPrincipal(new ClaimsIdentity(new[]
                        {
                            new Claim(claimType, expectedUserId.ToString()),
                            new Claim("role", "Admin")
                        }, "TestAuth"))
                    }
                }
            };

            var actionResult = await controller.IssueLicense(new IssueLicenseRequest { AppId = "sa-gallery" });
            var objectResult = actionResult as ObjectResult;

            Assert.That(objectResult, Is.Not.Null);
            Assert.That(objectResult!.StatusCode, Is.EqualTo(StatusCodes.Status201Created));
            serviceMock.Verify(s => s.IssueLicenseAsync(It.IsAny<IssueLicenseRequest>(), expectedUserId), Times.Once);
        }

        [Test]
        public async Task Verify_MapsSuccessAndErrorStatusCodes()
        {
            var serviceMock = new Mock<ILicenseService>();
            serviceMock.SetupSequence(s => s.VerifyLicenseAsync(It.IsAny<VerifyLicenseRequest>(), "198.51.100.7"))
                .ReturnsAsync(LicenseServiceResult<VerifyLicenseResponse>.Ok(new VerifyLicenseResponse
                {
                    Valid = true,
                    LeaseToken = "eyJ...",
                    ExpiresAt = DateTime.UtcNow.AddHours(24),
                    LeaseTtlSeconds = 86400,
                    GraceSeconds = 259200
                }))
                .ReturnsAsync(LicenseServiceResult<VerifyLicenseResponse>.Fail(400, "invalid_request", "Missing fields"))
                .ReturnsAsync(LicenseServiceResult<VerifyLicenseResponse>.Fail(401, "invalid_key", "Invalid key"))
                .ReturnsAsync(LicenseServiceResult<VerifyLicenseResponse>.Fail(403, "license_revoked", "Revoked"));

            var controller = new LicenseController(serviceMock.Object)
            {
                ControllerContext = new ControllerContext
                {
                    HttpContext = new DefaultHttpContext
                    {
                        Connection = { RemoteIpAddress = IPAddress.Parse("198.51.100.7") }
                    }
                }
            };

            var ok = await controller.Verify(new VerifyLicenseRequest()) as OkObjectResult;
            Assert.That(ok, Is.Not.Null);
            Assert.That(ok!.StatusCode, Is.EqualTo(StatusCodes.Status200OK));

            var bad = await controller.Verify(new VerifyLicenseRequest()) as ObjectResult;
            Assert.That(bad!.StatusCode, Is.EqualTo(StatusCodes.Status400BadRequest));

            var unauth = await controller.Verify(new VerifyLicenseRequest()) as ObjectResult;
            Assert.That(unauth!.StatusCode, Is.EqualTo(StatusCodes.Status401Unauthorized));

            var forbidden = await controller.Verify(new VerifyLicenseRequest()) as ObjectResult;
            Assert.That(forbidden!.StatusCode, Is.EqualTo(StatusCodes.Status403Forbidden));
        }

        [Test]
        public void GetJwks_SetsCacheControlAndApplicationJsonContent()
        {
            var jwksJson = "{\"keys\":[{\"kty\":\"EC\",\"crv\":\"P-256\"}]}";
            var serviceMock = new Mock<ILicenseService>();
            serviceMock.Setup(s => s.GetJwksJson()).Returns(jwksJson);

            var httpContext = new DefaultHttpContext();
            var controller = new LicenseController(serviceMock.Object)
            {
                ControllerContext = new ControllerContext { HttpContext = httpContext }
            };

            var result = controller.GetJwks() as ContentResult;

            Assert.That(result, Is.Not.Null);
            Assert.That(result!.ContentType, Is.EqualTo("application/json"));
            Assert.That(result.Content, Is.EqualTo(jwksJson));
            Assert.That(httpContext.Response.Headers["Cache-Control"].ToString(), Is.EqualTo("public, max-age=3600"));
        }

        [Test]
        public async Task AdminReadAndMutationEndpoints_ReturnExpectedResponsesWithoutKeyHash()
        {
            var licenseId = Guid.NewGuid();
            var activationId = Guid.NewGuid();

            var serviceMock = new Mock<ILicenseService>();
            serviceMock.Setup(s => s.ListLicensesAsync("sa-gallery", null))
                .ReturnsAsync(LicenseServiceResult<IReadOnlyList<LicenseSummaryDto>>.Ok(new List<LicenseSummaryDto>
                {
                    new LicenseSummaryDto
                    {
                        LicenseId = licenseId,
                        AppId = "sa-gallery",
                        KeyPrefix = "rfe_lic_12345678",
                        Status = "Active",
                        MaxInstances = 2,
                        ActiveInstances = 1
                    }
                }));

            serviceMock.Setup(s => s.GetLicenseByIdAsync(licenseId))
                .ReturnsAsync(LicenseServiceResult<LicenseDetailDto>.Ok(new LicenseDetailDto
                {
                    LicenseId = licenseId,
                    AppId = "sa-gallery",
                    KeyPrefix = "rfe_lic_12345678",
                    Status = "Active",
                    MaxInstances = 2,
                    ActiveInstances = 1,
                    Activations = new List<LicenseActivationDto>
                    {
                        new LicenseActivationDto
                        {
                            ActivationId = activationId,
                            LicenseId = licenseId,
                            InstanceId = "inst-01",
                            Status = "Active"
                        }
                    }
                }));

            serviceMock.Setup(s => s.UpdateLicenseAsync(licenseId, It.IsAny<UpdateLicenseRequest>()))
                .ReturnsAsync(LicenseServiceResult<LicenseSummaryDto>.Ok(new LicenseSummaryDto
                {
                    LicenseId = licenseId,
                    AppId = "sa-gallery",
                    KeyPrefix = "rfe_lic_12345678",
                    Status = "Suspended",
                    MaxInstances = 3
                }));

            serviceMock.Setup(s => s.RevokeLicenseAsync(licenseId, It.IsAny<RevokeLicenseRequest>()))
                .ReturnsAsync(LicenseServiceResult<bool>.Ok(true, StatusCodes.Status200OK, "License revoked successfully."));

            serviceMock.Setup(s => s.ForceDeactivateActivationAsync(licenseId, activationId))
                .ReturnsAsync(LicenseServiceResult<bool>.Ok(true, StatusCodes.Status200OK, "Activation deactivated successfully."));

            serviceMock.Setup(s => s.DeactivateByKeyAsync(It.IsAny<DeactivateLicenseRequest>()))
                .ReturnsAsync(LicenseServiceResult<bool>.Fail(StatusCodes.Status404NotFound, "activation_not_found", "Not found."));

            var controller = new LicenseController(serviceMock.Object)
            {
                ControllerContext = new ControllerContext { HttpContext = new DefaultHttpContext() }
            };

            var listResult = await controller.ListLicenses("sa-gallery") as OkObjectResult;
            Assert.That(listResult, Is.Not.Null);
            var listJson = JsonConvert.SerializeObject(listResult!.Value);
            Assert.That(listJson, Does.Not.Contain("KeyHash"));
            Assert.That(listJson, Does.Not.Contain("keyHash"));

            var getResult = await controller.GetLicenseById(licenseId) as OkObjectResult;
            Assert.That(getResult, Is.Not.Null);
            var getJson = JsonConvert.SerializeObject(getResult!.Value);
            Assert.That(getJson, Does.Not.Contain("KeyHash"));
            Assert.That(getJson, Does.Not.Contain("keyHash"));

            var patchResult = await controller.UpdateLicense(licenseId, new UpdateLicenseRequest { Status = "Suspended" }) as OkObjectResult;
            Assert.That(patchResult, Is.Not.Null);
            Assert.That(patchResult!.StatusCode, Is.EqualTo(StatusCodes.Status200OK));

            var revokeResult = await controller.RevokeLicense(licenseId, new RevokeLicenseRequest { Reason = "Refund" }) as OkObjectResult;
            Assert.That(revokeResult, Is.Not.Null);
            Assert.That(revokeResult!.StatusCode, Is.EqualTo(StatusCodes.Status200OK));

            var forceDeactivateResult = await controller.ForceDeactivateActivation(licenseId, activationId) as OkObjectResult;
            Assert.That(forceDeactivateResult, Is.Not.Null);
            Assert.That(forceDeactivateResult!.StatusCode, Is.EqualTo(StatusCodes.Status200OK));

            var deactivateNotFound = await controller.Deactivate(new DeactivateLicenseRequest()) as ObjectResult;
            Assert.That(deactivateNotFound, Is.Not.Null);
            Assert.That(deactivateNotFound!.StatusCode, Is.EqualTo(StatusCodes.Status404NotFound));
        }
    }
}
