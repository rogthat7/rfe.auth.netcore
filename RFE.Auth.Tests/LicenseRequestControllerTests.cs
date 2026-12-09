using System;
using System.Collections.Generic;
using System.Reflection;
using System.Security.Claims;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using Moq;
using Newtonsoft.Json;
using NUnit.Framework;
using RFE.Auth.API.Controllers;
using RFE.Auth.Core.Interfaces.Services;
using RFE.Auth.Core.Models.License;

namespace RFE.Auth.Tests
{
    [TestFixture]
    public class LicenseRequestControllerTests
    {
        [Test]
        public void ControllerActions_HaveExpectedAuthorizationAndRateLimitingAttributes()
        {
            var controllerType = typeof(LicenseRequestController);

            var submitMethod = controllerType.GetMethod(nameof(LicenseRequestController.SubmitRequest))!;
            Assert.That(submitMethod, Is.Not.Null);
            Assert.That(submitMethod.GetCustomAttribute<AllowAnonymousAttribute>(), Is.Not.Null);
            Assert.That(submitMethod.GetCustomAttribute<AuthorizeAttribute>(), Is.Null);
            var submitRateLimit = submitMethod.GetCustomAttribute<EnableRateLimitingAttribute>();
            Assert.That(submitRateLimit, Is.Not.Null);
            Assert.That(submitRateLimit!.PolicyName, Is.EqualTo("LicenseRequestSubmit"));

            var statusMethod = controllerType.GetMethod(nameof(LicenseRequestController.CheckStatus))!;
            Assert.That(statusMethod, Is.Not.Null);
            Assert.That(statusMethod.GetCustomAttribute<AllowAnonymousAttribute>(), Is.Not.Null);
            Assert.That(statusMethod.GetCustomAttribute<AuthorizeAttribute>(), Is.Null);
            var statusRateLimit = statusMethod.GetCustomAttribute<EnableRateLimitingAttribute>();
            Assert.That(statusRateLimit, Is.Not.Null);
            Assert.That(statusRateLimit!.PolicyName, Is.EqualTo("LicenseRequestStatus"));

            var adminMethods = new[]
            {
                nameof(LicenseRequestController.ListRequests),
                nameof(LicenseRequestController.ApproveRequest),
                nameof(LicenseRequestController.RejectRequest)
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
        }

        [Test]
        public async Task SubmitRequest_And_CheckStatus_MapServiceResultStatusCodes()
        {
            var requestId = Guid.NewGuid();
            var serviceMock = new Mock<ILicenseRequestService>();

            serviceMock.SetupSequence(s => s.SubmitRequestAsync(It.IsAny<SubmitLicenseRequestDto>()))
                .ReturnsAsync(LicenseServiceResult<SubmitLicenseRequestResponse>.Ok(
                    new SubmitLicenseRequestResponse
                    {
                        RequestId = requestId,
                        AppId = "sa-gallery",
                        Status = "Pending",
                        TrackingCode = "rfe_req_abc123",
                        CreatedAt = DateTime.UtcNow
                    },
                    StatusCodes.Status201Created))
                .ReturnsAsync(LicenseServiceResult<SubmitLicenseRequestResponse>.Fail(400, "invalid_request", "Bad payload"))
                .ReturnsAsync(LicenseServiceResult<SubmitLicenseRequestResponse>.Fail(404, "application_not_found", "Unknown app"))
                .ReturnsAsync(LicenseServiceResult<SubmitLicenseRequestResponse>.Fail(409, "duplicate_pending_request", "Duplicate"))
                .ReturnsAsync(LicenseServiceResult<SubmitLicenseRequestResponse>.Fail(429, "pending_request_limit_exceeded", "Cap reached"));

            serviceMock.SetupSequence(s => s.GetStatusAsync(requestId, It.IsAny<string>(), It.IsAny<string>()))
                .ReturnsAsync(LicenseServiceResult<LicenseRequestStatusDto>.Ok(new LicenseRequestStatusDto
                {
                    RequestId = requestId,
                    AppId = "sa-gallery",
                    Status = "Approved",
                    IssuedKeyPrefix = "rfe_lic_12345678"
                }))
                .ReturnsAsync(LicenseServiceResult<LicenseRequestStatusDto>.Fail(404, "request_not_found", "Not found"));

            var controller = new LicenseRequestController(serviceMock.Object)
            {
                ControllerContext = new ControllerContext { HttpContext = new DefaultHttpContext() }
            };

            var created = await controller.SubmitRequest(new SubmitLicenseRequestDto()) as ObjectResult;
            Assert.That(created, Is.Not.Null);
            Assert.That(created!.StatusCode, Is.EqualTo(StatusCodes.Status201Created));

            var bad = await controller.SubmitRequest(new SubmitLicenseRequestDto()) as ObjectResult;
            Assert.That(bad!.StatusCode, Is.EqualTo(StatusCodes.Status400BadRequest));

            var notFoundApp = await controller.SubmitRequest(new SubmitLicenseRequestDto()) as ObjectResult;
            Assert.That(notFoundApp!.StatusCode, Is.EqualTo(StatusCodes.Status404NotFound));

            var conflict = await controller.SubmitRequest(new SubmitLicenseRequestDto()) as ObjectResult;
            Assert.That(conflict!.StatusCode, Is.EqualTo(StatusCodes.Status409Conflict));

            var tooMany = await controller.SubmitRequest(new SubmitLicenseRequestDto()) as ObjectResult;
            Assert.That(tooMany!.StatusCode, Is.EqualTo(StatusCodes.Status429TooManyRequests));

            var statusOk = await controller.CheckStatus(requestId, "jane@studio.com", null) as OkObjectResult;
            Assert.That(statusOk, Is.Not.Null);
            Assert.That(statusOk!.StatusCode, Is.EqualTo(StatusCodes.Status200OK));
            var statusJson = JsonConvert.SerializeObject(statusOk.Value);
            Assert.That(statusJson, Does.Not.Contain("ProductKey"));
            Assert.That(statusJson, Does.Not.Contain("productKey"));

            var statusMissing = await controller.CheckStatus(requestId, "wrong@studio.com", null) as ObjectResult;
            Assert.That(statusMissing!.StatusCode, Is.EqualTo(StatusCodes.Status404NotFound));
        }

        [TestCase(ClaimTypes.NameIdentifier)]
        [TestCase("sub")]
        [TestCase("userId")]
        public async Task ApproveAndRejectRequest_ExtractReviewerUserIdFromSupportedClaims(string claimType)
        {
            var reviewerId = Guid.NewGuid();
            var requestId = Guid.NewGuid();

            var serviceMock = new Mock<ILicenseRequestService>();
            serviceMock.Setup(s => s.ApproveRequestAsync(requestId, It.IsAny<ApproveLicenseRequestDto>(), reviewerId))
                .ReturnsAsync(LicenseServiceResult<ApproveLicenseRequestResponse>.Ok(new ApproveLicenseRequestResponse
                {
                    RequestId = requestId,
                    Status = "Approved",
                    ReviewedAt = DateTime.UtcNow,
                    EmailSent = true
                }));

            serviceMock.Setup(s => s.RejectRequestAsync(requestId, It.IsAny<RejectLicenseRequestDto>(), reviewerId))
                .ReturnsAsync(LicenseServiceResult<RejectLicenseRequestResponse>.Ok(new RejectLicenseRequestResponse
                {
                    RequestId = requestId,
                    Status = "Rejected",
                    ReviewedAt = DateTime.UtcNow,
                    EmailSent = false
                }));

            serviceMock.Setup(s => s.ListRequestsAsync("Pending", "sa-gallery"))
                .ReturnsAsync(LicenseServiceResult<IReadOnlyList<LicenseRequestSummaryDto>>.Ok(new List<LicenseRequestSummaryDto>()));

            var controller = new LicenseRequestController(serviceMock.Object)
            {
                ControllerContext = new ControllerContext
                {
                    HttpContext = new DefaultHttpContext
                    {
                        User = new ClaimsPrincipal(new ClaimsIdentity(new[]
                        {
                            new Claim(claimType, reviewerId.ToString()),
                            new Claim("role", "Admin")
                        }, "TestAuth"))
                    }
                }
            };

            var listResult = await controller.ListRequests("Pending", "sa-gallery") as OkObjectResult;
            Assert.That(listResult, Is.Not.Null);
            Assert.That(listResult!.StatusCode, Is.EqualTo(StatusCodes.Status200OK));

            var approveResult = await controller.ApproveRequest(requestId, new ApproveLicenseRequestDto()) as OkObjectResult;
            Assert.That(approveResult, Is.Not.Null);
            Assert.That(approveResult!.StatusCode, Is.EqualTo(StatusCodes.Status200OK));
            serviceMock.Verify(s => s.ApproveRequestAsync(requestId, It.IsAny<ApproveLicenseRequestDto>(), reviewerId), Times.Once);

            var rejectResult = await controller.RejectRequest(requestId, new RejectLicenseRequestDto { Reason = "Invalid" }) as OkObjectResult;
            Assert.That(rejectResult, Is.Not.Null);
            Assert.That(rejectResult!.StatusCode, Is.EqualTo(StatusCodes.Status200OK));
            serviceMock.Verify(s => s.RejectRequestAsync(requestId, It.IsAny<RejectLicenseRequestDto>(), reviewerId), Times.Once);
        }
    }
}
