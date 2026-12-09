using System;
using System.Collections.Generic;
using System.Security.Cryptography;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Options;
using Moq;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using NUnit.Framework;
using RFE.Auth.Core.Interfaces.Repositories;
using RFE.Auth.Core.Interfaces.Services;
using RFE.Auth.Core.Models.App;
using RFE.Auth.Core.Models.License;
using RFE.Auth.Core.Services;

namespace RFE.Auth.Tests
{
    [TestFixture]
    public class LicenseRequestServiceTests
    {
        private static LicenseCryptoService CreateRealCryptoService()
        {
            using var ecdsa = ECDsa.Create(ECCurve.NamedCurves.nistP256);
            var options = Options.Create(new LicenseSigningOptions
            {
                PrivateKeyPem = ecdsa.ExportPkcs8PrivateKeyPem(),
                Issuer = "https://auth.example.com",
                DefaultLeaseTtlSeconds = 86400,
                DefaultGraceSeconds = 259200
            });
            var env = new Mock<IHostEnvironment>();
            env.SetupGet(e => e.EnvironmentName).Returns(Environments.Production);
            var config = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>()).Build();
            return new LicenseCryptoService(options, config, env.Object);
        }

        [Test]
        public async Task SubmitRequestAsync_ValidPayload_GeneratesTrackingCodeHashWithoutIssuingProductKey()
        {
            var appGuid = Guid.NewGuid();
            AppLicenseRequest? captured = null;

            var repoMock = new Mock<ILicenseRequestRepository>();
            repoMock.Setup(r => r.GetApplicationBySlugOrIdAsync("sa-gallery"))
                .ReturnsAsync(new Application { AppId = appGuid, AppName = "sa-gallery", DisplayName = "SA Gallery" });
            repoMock.Setup(r => r.CreateRequestAsync(It.IsAny<AppLicenseRequest>(), 5))
                .Callback<AppLicenseRequest, int>((req, _) => captured = req)
                .ReturnsAsync((AppLicenseRequest req, int _) => new CreateLicenseRequestResult
                {
                    Success = true,
                    Request = req
                });

            using var crypto = CreateRealCryptoService();
            var service = new LicenseRequestService(repoMock.Object, crypto);

            var result = await service.SubmitRequestAsync(new SubmitLicenseRequestDto
            {
                AppId = "sa-gallery",
                RequesterName = "Jane Doe",
                RequesterEmail = "Jane@Studio.COM ",
                Organization = "Studio Alpha",
                InstanceId = "sa-gallery-prod-01",
                Origin = "HTTPS://Gallery.Studio.com:443/",
                RequestedMaxInstances = 2,
                UseCaseNotes = "Production client proofing."
            });

            Assert.That(result.Success, Is.True);
            Assert.That(result.StatusCode, Is.EqualTo(StatusCodes.Status201Created));
            Assert.That(result.Data.Status, Is.EqualTo("Pending"));
            Assert.That(result.Data.AppId, Is.EqualTo("sa-gallery"));
            Assert.That(result.Data.TrackingCode, Does.StartWith("rfe_req_"));
            Assert.That(captured, Is.Not.Null);
            Assert.That(captured!.RequesterEmail, Is.EqualTo("jane@studio.com"));
            Assert.That(captured.Origin, Is.EqualTo("https://gallery.studio.com"));
            Assert.That(captured.TrackingCodeHash, Is.EqualTo(crypto.HashProductKey(result.Data.TrackingCode)));
            Assert.That(captured.TrackingCodeHash, Is.Not.EqualTo(result.Data.TrackingCode));
            Assert.That(captured.IssuedLicenseId, Is.Null);
        }

        [Test]
        public async Task SubmitRequestAsync_ValidationErrorsAndUnknownApp_ReturnExpectedStatusCodes()
        {
            var repoMock = new Mock<ILicenseRequestRepository>();
            repoMock.Setup(r => r.GetApplicationBySlugOrIdAsync("missing-app"))
                .ReturnsAsync((Application)null!);

            using var crypto = CreateRealCryptoService();
            var service = new LicenseRequestService(repoMock.Object, crypto);

            var honeypot = await service.SubmitRequestAsync(new SubmitLicenseRequestDto
            {
                AppId = "sa-gallery",
                RequesterName = "Bot User",
                RequesterEmail = "bot@spam.example",
                CompanyWebsite = "https://spam.example"
            });
            Assert.That(honeypot.Success, Is.False);
            Assert.That(honeypot.StatusCode, Is.EqualTo(StatusCodes.Status400BadRequest));

            var badEmail = await service.SubmitRequestAsync(new SubmitLicenseRequestDto
            {
                AppId = "sa-gallery",
                RequesterName = "Jane Doe",
                RequesterEmail = "not-an-email"
            });
            Assert.That(badEmail.Success, Is.False);
            Assert.That(badEmail.StatusCode, Is.EqualTo(StatusCodes.Status400BadRequest));

            var noTldEmail = await service.SubmitRequestAsync(new SubmitLicenseRequestDto
            {
                AppId = "sa-gallery",
                RequesterName = "Jane Doe",
                RequesterEmail = "foo@bar"
            });
            Assert.That(noTldEmail.Success, Is.False);
            Assert.That(noTldEmail.StatusCode, Is.EqualTo(StatusCodes.Status400BadRequest));

            var zeroInstances = await service.SubmitRequestAsync(new SubmitLicenseRequestDto
            {
                AppId = "sa-gallery",
                RequesterName = "Jane Doe",
                RequesterEmail = "jane@studio.com",
                RequestedMaxInstances = 0
            });
            Assert.That(zeroInstances.Success, Is.False);
            Assert.That(zeroInstances.StatusCode, Is.EqualTo(StatusCodes.Status400BadRequest));

            var tooManyInstances = await service.SubmitRequestAsync(new SubmitLicenseRequestDto
            {
                AppId = "sa-gallery",
                RequesterName = "Jane Doe",
                RequesterEmail = "jane@studio.com",
                RequestedMaxInstances = 51
            });
            Assert.That(tooManyInstances.Success, Is.False);
            Assert.That(tooManyInstances.StatusCode, Is.EqualTo(StatusCodes.Status400BadRequest));

            var ftpOrigin = await service.SubmitRequestAsync(new SubmitLicenseRequestDto
            {
                AppId = "sa-gallery",
                RequesterName = "Jane Doe",
                RequesterEmail = "jane@studio.com",
                Origin = "ftp://gallery.studio.com"
            });
            Assert.That(ftpOrigin.Success, Is.False);
            Assert.That(ftpOrigin.StatusCode, Is.EqualTo(StatusCodes.Status400BadRequest));

            var relativeOrigin = await service.SubmitRequestAsync(new SubmitLicenseRequestDto
            {
                AppId = "sa-gallery",
                RequesterName = "Jane Doe",
                RequesterEmail = "jane@studio.com",
                Origin = "/gallery"
            });
            Assert.That(relativeOrigin.Success, Is.False);
            Assert.That(relativeOrigin.StatusCode, Is.EqualTo(StatusCodes.Status400BadRequest));

            var unknownApp = await service.SubmitRequestAsync(new SubmitLicenseRequestDto
            {
                AppId = "missing-app",
                RequesterName = "Jane Doe",
                RequesterEmail = "jane@studio.com",
                RequestedMaxInstances = 1
            });
            Assert.That(unknownApp.Success, Is.False);
            Assert.That(unknownApp.StatusCode, Is.EqualTo(StatusCodes.Status404NotFound));
            Assert.That(unknownApp.ErrorCode, Is.EqualTo("application_not_found"));
            repoMock.Verify(r => r.CreateRequestAsync(It.IsAny<AppLicenseRequest>(), It.IsAny<int>()), Times.Never);
        }

        [Test]
        public async Task SubmitRequestAsync_DuplicatePendingAndPendingCap_Return409And429()
        {
            var appGuid = Guid.NewGuid();
            var repoMock = new Mock<ILicenseRequestRepository>();
            repoMock.Setup(r => r.GetApplicationBySlugOrIdAsync("sa-gallery"))
                .ReturnsAsync(new Application { AppId = appGuid, AppName = "sa-gallery", DisplayName = "SA Gallery" });

            repoMock.SetupSequence(r => r.CreateRequestAsync(It.IsAny<AppLicenseRequest>(), 5))
                .ReturnsAsync(new CreateLicenseRequestResult { Success = false, ErrorCode = "duplicate_pending_request" })
                .ReturnsAsync(new CreateLicenseRequestResult { Success = false, ErrorCode = "pending_request_limit_exceeded" });

            using var crypto = CreateRealCryptoService();
            var service = new LicenseRequestService(repoMock.Object, crypto);

            var dup = await service.SubmitRequestAsync(new SubmitLicenseRequestDto
            {
                AppId = "sa-gallery",
                RequesterName = "Jane Doe",
                RequesterEmail = "jane@studio.com",
                InstanceId = "inst-1"
            });
            Assert.That(dup.Success, Is.False);
            Assert.That(dup.StatusCode, Is.EqualTo(StatusCodes.Status409Conflict));
            Assert.That(dup.ErrorCode, Is.EqualTo("duplicate_pending_request"));

            var cap = await service.SubmitRequestAsync(new SubmitLicenseRequestDto
            {
                AppId = "sa-gallery",
                RequesterName = "Jane Doe",
                RequesterEmail = "jane@studio.com",
                InstanceId = "inst-6"
            });
            Assert.That(cap.Success, Is.False);
            Assert.That(cap.StatusCode, Is.EqualTo(StatusCodes.Status429TooManyRequests));
            Assert.That(cap.ErrorCode, Is.EqualTo("pending_request_limit_exceeded"));
        }

        [Test]
        public async Task GetStatusAsync_EnforcesEmailOrTrackingCodeWithoutCrossTenantLeakageOrPlaintextKey()
        {
            using var crypto = CreateRealCryptoService();
            var trackingCode = "rfe_req_testtrackingcode123";
            var trackingHash = crypto.HashProductKey(trackingCode);
            var requestId = Guid.NewGuid();

            var repoMock = new Mock<ILicenseRequestRepository>();
            repoMock.Setup(r => r.GetRequestByIdAsync(requestId))
                .ReturnsAsync(new LicenseRequestRecord
                {
                    RequestId = requestId,
                    AppId = Guid.NewGuid(),
                    AppName = "sa-gallery",
                    RequesterName = "Jane Doe",
                    RequesterEmail = "jane@studio.com",
                    Organization = "Studio Alpha",
                    RequestedMaxInstances = 2,
                    TrackingCodeHash = trackingHash,
                    Status = "Approved",
                    CreatedAt = DateTime.UtcNow.AddHours(-1),
                    ReviewedAt = DateTime.UtcNow,
                    ReviewNotes = "Approved for 2 seats.",
                    IssuedLicenseId = Guid.NewGuid(),
                    IssuedKeyPrefix = "rfe_lic_aB3x9K1m"
                });

            var service = new LicenseRequestService(repoMock.Object, crypto);

            var byEmail = await service.GetStatusAsync(requestId, "JANE@studio.com", null);
            Assert.That(byEmail.Success, Is.True);
            Assert.That(byEmail.StatusCode, Is.EqualTo(StatusCodes.Status200OK));
            Assert.That(byEmail.Data.IssuedKeyPrefix, Is.EqualTo("rfe_lic_aB3x9K1m"));

            var serialized = JsonConvert.SerializeObject(byEmail.Data);
            Assert.That(serialized, Does.Not.Contain("ProductKey"));
            Assert.That(serialized, Does.Not.Contain("productKey"));
            Assert.That(serialized, Does.Not.Contain(trackingHash));

            var byCode = await service.GetStatusAsync(requestId, null, trackingCode);
            Assert.That(byCode.Success, Is.True);
            Assert.That(byCode.Data.Status, Is.EqualTo("Approved"));

            var wrongEmail = await service.GetStatusAsync(requestId, "attacker@evil.com", null);
            Assert.That(wrongEmail.Success, Is.False);
            Assert.That(wrongEmail.StatusCode, Is.EqualTo(StatusCodes.Status404NotFound));
            Assert.That(wrongEmail.ErrorCode, Is.EqualTo("request_not_found"));

            var wrongCode = await service.GetStatusAsync(requestId, null, "rfe_req_wrong");
            Assert.That(wrongCode.Success, Is.False);
            Assert.That(wrongCode.StatusCode, Is.EqualTo(StatusCodes.Status404NotFound));
            Assert.That(wrongCode.ErrorCode, Is.EqualTo("request_not_found"));

            var missingRequest = await service.GetStatusAsync(Guid.NewGuid(), "jane@studio.com", null);
            Assert.That(missingRequest.Success, Is.False);
            Assert.That(missingRequest.StatusCode, Is.EqualTo(StatusCodes.Status404NotFound));
            Assert.That(missingRequest.ErrorCode, Is.EqualTo("request_not_found"));
        }

        [Test]
        public async Task ApproveRequestAsync_IssuesKeyAtomically_AllowsEmptyOriginOverride_AndHandlesEmailFailures()
        {
            using var crypto = CreateRealCryptoService();
            var requestId = Guid.NewGuid();
            var appGuid = Guid.NewGuid();
            var reviewerId = Guid.NewGuid();

            var pendingRecord = new LicenseRequestRecord
            {
                RequestId = requestId,
                AppId = appGuid,
                AppName = "sa-gallery",
                AppDisplayName = "SA Gallery",
                RequesterName = "Jane Doe",
                RequesterEmail = "jane@studio.com",
                Organization = "Studio Alpha",
                Origin = "https://gallery.studio.com",
                RequestedMaxInstances = 2,
                Status = "Pending",
                CreatedAt = DateTime.UtcNow.AddMinutes(-10)
            };

            var repoMock = new Mock<ILicenseRequestRepository>();
            repoMock.Setup(r => r.ApproveRequestAsync(
                    requestId,
                    It.IsAny<Func<LicenseRequestRecord, AppLicense>>(),
                    reviewerId,
                    It.IsAny<string>(),
                    It.IsAny<DateTime>()))
                .ReturnsAsync((Guid _, Func<LicenseRequestRecord, AppLicense> buildLicense, Guid? revBy, string notes, DateTime now) =>
                {
                    var built = buildLicense(pendingRecord);
                    pendingRecord.Status = "Approved";
                    pendingRecord.ReviewedByUserId = revBy;
                    pendingRecord.ReviewedAt = now;
                    pendingRecord.ReviewNotes = notes;
                    pendingRecord.IssuedLicenseId = built.LicenseId;
                    pendingRecord.IssuedKeyPrefix = built.KeyPrefix;

                    return new ApproveLicenseRequestRepoResult
                    {
                        Success = true,
                        Request = pendingRecord,
                        IssuedLicense = built,
                        AppName = "sa-gallery"
                    };
                });

            var emailMock = new Mock<IEmailSender>();
            emailMock.SetupSequence(e => e.SendGeneralEmail("jane@studio.com", It.IsAny<string>(), It.IsAny<string>()))
                .ReturnsAsync(false)
                .ThrowsAsync(new InvalidOperationException("SMTP offline"));

            var service = new LicenseRequestService(repoMock.Object, crypto, emailMock.Object);

            // Case 1: Default origins from request.Origin, email returns false -> approval still succeeds
            var first = await service.ApproveRequestAsync(requestId, new ApproveLicenseRequestDto
            {
                ReviewNotes = "Approved for prod",
                Metadata = JObject.Parse("{\"tier\":\"pro\"}"),
                SendEmail = true
            }, reviewerId);

            Assert.That(first.Success, Is.True);
            Assert.That(first.StatusCode, Is.EqualTo(StatusCodes.Status200OK));
            Assert.That(first.Data.Status, Is.EqualTo("Approved"));
            Assert.That(first.Data.EmailSent, Is.False);
            Assert.That(first.Data.License.ProductKey, Does.StartWith("rfe_lic_"));
            Assert.That(first.Data.License.MaxInstances, Is.EqualTo(2));
            Assert.That(first.Data.License.Label, Is.EqualTo("Studio Alpha (jane@studio.com)"));
            Assert.That(first.Data.License.AllowedOrigins, Is.EqualTo(new[] { "https://gallery.studio.com" }));

            // Case 2: Explicit empty AllowedOrigins [] overrides request.Origin, email throws -> approval still succeeds
            pendingRecord.Status = "Pending";
            var second = await service.ApproveRequestAsync(requestId, new ApproveLicenseRequestDto
            {
                MaxInstances = 5,
                AllowedOrigins = new List<string>(),
                SendEmail = true
            }, reviewerId);

            Assert.That(second.Success, Is.True);
            Assert.That(second.Data.EmailSent, Is.False);
            Assert.That(second.Data.License.MaxInstances, Is.EqualTo(5));
            Assert.That(second.Data.License.AllowedOrigins, Is.Empty);
        }

        [Test]
        public async Task ApproveAndRejectRequestAsync_AlreadyReviewed_Return409Conflict()
        {
            using var crypto = CreateRealCryptoService();
            var requestId = Guid.NewGuid();
            var reviewerId = Guid.NewGuid();

            var repoMock = new Mock<ILicenseRequestRepository>();
            repoMock.Setup(r => r.ApproveRequestAsync(
                    requestId,
                    It.IsAny<Func<LicenseRequestRecord, AppLicense>>(),
                    reviewerId,
                    It.IsAny<string>(),
                    It.IsAny<DateTime>()))
                .ReturnsAsync(new ApproveLicenseRequestRepoResult
                {
                    Success = false,
                    ErrorCode = "request_already_reviewed"
                });

            repoMock.Setup(r => r.RejectRequestAsync(
                    requestId,
                    reviewerId,
                    It.IsAny<string>(),
                    It.IsAny<DateTime>()))
                .ReturnsAsync(new RejectLicenseRequestRepoResult
                {
                    Success = false,
                    ErrorCode = "request_already_reviewed"
                });

            var service = new LicenseRequestService(repoMock.Object, crypto);

            var approveResult = await service.ApproveRequestAsync(requestId, new ApproveLicenseRequestDto(), reviewerId);
            Assert.That(approveResult.Success, Is.False);
            Assert.That(approveResult.StatusCode, Is.EqualTo(StatusCodes.Status409Conflict));
            Assert.That(approveResult.ErrorCode, Is.EqualTo("request_already_reviewed"));

            var rejectResult = await service.RejectRequestAsync(requestId, new RejectLicenseRequestDto { Reason = "Duplicate" }, reviewerId);
            Assert.That(rejectResult.Success, Is.False);
            Assert.That(rejectResult.StatusCode, Is.EqualTo(StatusCodes.Status409Conflict));
            Assert.That(rejectResult.ErrorCode, Is.EqualTo("request_already_reviewed"));
        }

        [Test]
        public async Task RejectRequestAsync_ValidPending_UpdatesStatusAndSendsOptionalEmail()
        {
            using var crypto = CreateRealCryptoService();
            var requestId = Guid.NewGuid();
            var reviewerId = Guid.NewGuid();
            var now = DateTime.UtcNow;

            var repoMock = new Mock<ILicenseRequestRepository>();
            repoMock.Setup(r => r.RejectRequestAsync(requestId, reviewerId, "Insufficient details", It.IsAny<DateTime>()))
                .ReturnsAsync(new RejectLicenseRequestRepoResult
                {
                    Success = true,
                    AppName = "sa-gallery",
                    Request = new LicenseRequestRecord
                    {
                        RequestId = requestId,
                        AppName = "sa-gallery",
                        RequesterName = "Jane Doe",
                        RequesterEmail = "jane@studio.com",
                        Status = "Rejected",
                        ReviewedByUserId = reviewerId,
                        ReviewedAt = now,
                        ReviewNotes = "Insufficient details"
                    }
                });

            var emailMock = new Mock<IEmailSender>();
            emailMock.Setup(e => e.SendGeneralEmail("jane@studio.com", It.IsAny<string>(), It.IsAny<string>()))
                .ReturnsAsync(true);

            var service = new LicenseRequestService(repoMock.Object, crypto, emailMock.Object);
            var result = await service.RejectRequestAsync(requestId, new RejectLicenseRequestDto
            {
                Reason = "Insufficient details",
                SendEmail = true
            }, reviewerId);

            Assert.That(result.Success, Is.True);
            Assert.That(result.StatusCode, Is.EqualTo(StatusCodes.Status200OK));
            Assert.That(result.Data.Status, Is.EqualTo("Rejected"));
            Assert.That(result.Data.ReviewNotes, Is.EqualTo("Insufficient details"));
            Assert.That(result.Data.EmailSent, Is.True);
            emailMock.Verify(e => e.SendGeneralEmail("jane@studio.com", It.IsAny<string>(), It.IsAny<string>()), Times.Once);
        }

        [Test]
        public async Task ListRequestsAsync_ReturnsMappedSummariesWithoutTrackingCodeHash()
        {
            using var crypto = CreateRealCryptoService();
            var requestId = Guid.NewGuid();
            var licenseId = Guid.NewGuid();

            var repoMock = new Mock<ILicenseRequestRepository>();
            repoMock.Setup(r => r.ListRequestsAsync("Pending", "sa-gallery"))
                .ReturnsAsync(new List<LicenseRequestRecord>
                {
                    new LicenseRequestRecord
                    {
                        RequestId = requestId,
                        AppId = Guid.NewGuid(),
                        AppName = "sa-gallery",
                        AppDisplayName = "SA Gallery",
                        RequesterName = "Jane Doe",
                        RequesterEmail = "jane@studio.com",
                        Organization = "Studio Alpha",
                        InstanceId = "inst-1",
                        Origin = "https://gallery.studio.com",
                        RequestedMaxInstances = 2,
                        TrackingCodeHash = "secret_hash_should_not_leak",
                        Status = "Pending",
                        IssuedLicenseId = licenseId,
                        IssuedKeyPrefix = "rfe_lic_12345678",
                        CreatedAt = DateTime.UtcNow
                    }
                });

            var service = new LicenseRequestService(repoMock.Object, crypto);
            var result = await service.ListRequestsAsync("Pending", "sa-gallery");

            Assert.That(result.Success, Is.True);
            Assert.That(result.StatusCode, Is.EqualTo(StatusCodes.Status200OK));
            Assert.That(result.Data, Has.Count.EqualTo(1));
            Assert.That(result.Data[0].RequestId, Is.EqualTo(requestId));
            Assert.That(result.Data[0].AppId, Is.EqualTo("sa-gallery"));
            Assert.That(result.Data[0].AppDisplayName, Is.EqualTo("SA Gallery"));
            Assert.That(result.Data[0].IssuedKeyPrefix, Is.EqualTo("rfe_lic_12345678"));

            var json = JsonConvert.SerializeObject(result.Data);
            Assert.That(json, Does.Not.Contain("TrackingCodeHash"));
            Assert.That(json, Does.Not.Contain("secret_hash_should_not_leak"));
        }
    }
}
