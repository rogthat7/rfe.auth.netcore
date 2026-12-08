using System;
using System.Collections.Generic;
using System.IdentityModel.Tokens.Jwt;
using System.Security.Cryptography;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Options;
using Microsoft.IdentityModel.Tokens;
using Moq;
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
    public class LicenseServiceTests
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
        public async Task IssueLicenseAsync_WhenApplicationNotFound_Returns404()
        {
            var repoMock = new Mock<ILicenseRepository>();
            repoMock.Setup(r => r.GetApplicationBySlugOrIdAsync("unknown-app"))
                .ReturnsAsync((Application)null!);

            using var crypto = CreateRealCryptoService();
            var service = new LicenseService(repoMock.Object, crypto);

            var result = await service.IssueLicenseAsync(new IssueLicenseRequest
            {
                AppId = "unknown-app",
                MaxInstances = 1
            }, Guid.NewGuid());

            Assert.That(result.Success, Is.False);
            Assert.That(result.StatusCode, Is.EqualTo(StatusCodes.Status404NotFound));
            Assert.That(result.ErrorCode, Is.EqualTo("application_not_found"));
            repoMock.Verify(r => r.CreateLicenseAsync(It.IsAny<AppLicense>()), Times.Never);
        }

        [Test]
        public async Task IssueLicenseAsync_CreatesHashedLicense_AndReturnsPlaintextKeyOnce()
        {
            var appId = Guid.NewGuid();
            var createdBy = Guid.NewGuid();
            AppLicense? captured = null;

            var repoMock = new Mock<ILicenseRepository>();
            repoMock.Setup(r => r.GetApplicationBySlugOrIdAsync("sa-gallery"))
                .ReturnsAsync(new Application { AppId = appId, AppName = "sa-gallery", DisplayName = "SA Gallery" });
            repoMock.Setup(r => r.CreateLicenseAsync(It.IsAny<AppLicense>()))
                .Callback<AppLicense>(l => captured = l)
                .ReturnsAsync((AppLicense l) => l);

            using var crypto = CreateRealCryptoService();
            var service = new LicenseService(repoMock.Object, crypto);

            var result = await service.IssueLicenseAsync(new IssueLicenseRequest
            {
                AppId = "sa-gallery",
                Label = "Production Gallery",
                MaxInstances = 2,
                AllowedOrigins = new List<string> { "HTTPS://Gallery.Example.com/", "https://gallery.example.com" },
                Metadata = JObject.Parse("{\"tier\":\"pro\"}")
            }, createdBy);

            Assert.That(result.Success, Is.True);
            Assert.That(result.StatusCode, Is.EqualTo(StatusCodes.Status201Created));
            Assert.That(result.Data.ProductKey, Does.StartWith("rfe_lic_"));
            Assert.That(result.Data.AppId, Is.EqualTo("sa-gallery"));
            Assert.That(result.Data.AllowedOrigins, Is.EqualTo(new[] { "https://gallery.example.com" }));
            Assert.That(captured, Is.Not.Null);
            Assert.That(captured!.KeyHash, Is.EqualTo(crypto.HashProductKey(result.Data.ProductKey)));
            Assert.That(captured.KeyHash, Is.Not.EqualTo(result.Data.ProductKey));
            Assert.That(captured.KeyPrefix, Is.EqualTo(result.Data.KeyPrefix));
            Assert.That(captured.CreatedByUserId, Is.EqualTo(createdBy));
        }

        [Test]
        public async Task VerifyLicenseAsync_ActiveKeyAndMatchingApp_ReturnsSignedLeaseAndUpdatesExpiry()
        {
            using var crypto = CreateRealCryptoService();
            var rawKey = crypto.GenerateProductKey();
            var keyHash = crypto.HashProductKey(rawKey);
            var licenseId = Guid.NewGuid();
            var activationId = Guid.NewGuid();

            var license = new AppLicense
            {
                LicenseId = licenseId,
                AppId = Guid.NewGuid(),
                KeyPrefix = crypto.ExtractKeyPrefix(rawKey),
                KeyHash = keyHash,
                Status = "Active",
                MaxInstances = 2,
                AllowedOrigins = "[\"https://gallery.example.com\"]",
                MetadataJson = "{\"tier\":\"pro\"}"
            };

            var repoMock = new Mock<ILicenseRepository>();
            repoMock.Setup(r => r.VerifyAndUpsertActivationAsync(
                    keyHash,
                    "sa-gallery",
                    "inst-01",
                    "https://gallery.example.com",
                    "1.2.0",
                    "203.0.113.10",
                    It.IsAny<Func<AppLicense, string, DateTime, (bool Allowed, string ErrorCode)>>(),
                    It.IsAny<DateTime>()))
                .ReturnsAsync((string _, string _, string inst, string origin, string ver, string ip,
                    Func<AppLicense, string, DateTime, (bool Allowed, string ErrorCode)> validate, DateTime now) =>
                {
                    var (allowed, err) = validate(license, origin, now);
                    Assert.That(allowed, Is.True, $"Expected policy pass, got {err}");
                    return new VerifyActivationResult
                    {
                        Success = true,
                        License = license,
                        AppName = "sa-gallery",
                        ActiveInstances = 1,
                        Activation = new AppLicenseActivation
                        {
                            ActivationId = activationId,
                            LicenseId = licenseId,
                            InstanceId = inst,
                            Origin = origin,
                            AppVersion = ver,
                            ClientIp = ip,
                            Status = "Active"
                        }
                    };
                });

            repoMock.Setup(r => r.UpdateActivationLeaseExpiryAsync(activationId, It.IsAny<DateTime>()))
                .Returns(Task.CompletedTask);

            var service = new LicenseService(repoMock.Object, crypto);
            var result = await service.VerifyLicenseAsync(new VerifyLicenseRequest
            {
                ProductKey = rawKey,
                AppId = "sa-gallery",
                InstanceId = "inst-01",
                Origin = "HTTPS://GALLERY.EXAMPLE.COM/",
                AppVersion = "1.2.0"
            }, "203.0.113.10");

            Assert.That(result.Success, Is.True);
            Assert.That(result.StatusCode, Is.EqualTo(StatusCodes.Status200OK));
            Assert.That(result.Data.Valid, Is.True);
            Assert.That(result.Data.LeaseToken, Is.Not.Null.And.Not.Empty);
            Assert.That(result.Data.License.AppId, Is.EqualTo("sa-gallery"));
            Assert.That((string?)result.Data.License.Features?["tier"], Is.EqualTo("pro"));

            var jwks = new JsonWebKeySet(service.GetJwksJson());
            new JwtSecurityTokenHandler().ValidateToken(result.Data.LeaseToken, new TokenValidationParameters
            {
                ValidateIssuer = true,
                ValidIssuer = "https://auth.example.com/",
                ValidateAudience = true,
                ValidAudience = "sa-gallery",
                ValidateLifetime = true,
                IssuerSigningKeys = jwks.GetSigningKeys()
            }, out _);

            repoMock.Verify(r => r.UpdateActivationLeaseExpiryAsync(activationId, result.Data.ExpiresAt), Times.Once);
        }

        [Test]
        public async Task VerifyLicenseAsync_WrongAppId_ReturnsGenericInvalidKeyWithoutLeakingOwner()
        {
            using var crypto = CreateRealCryptoService();
            var rawKey = crypto.GenerateProductKey();
            var repoMock = new Mock<ILicenseRepository>();
            repoMock.Setup(r => r.VerifyAndUpsertActivationAsync(
                    It.IsAny<string>(),
                    "other-app",
                    It.IsAny<string>(),
                    It.IsAny<string>(),
                    It.IsAny<string>(),
                    It.IsAny<string>(),
                    It.IsAny<Func<AppLicense, string, DateTime, (bool Allowed, string ErrorCode)>>(),
                    It.IsAny<DateTime>()))
                .ReturnsAsync(new VerifyActivationResult
                {
                    Success = false,
                    ErrorCode = "invalid_key"
                });

            var service = new LicenseService(repoMock.Object, crypto);
            var result = await service.VerifyLicenseAsync(new VerifyLicenseRequest
            {
                ProductKey = rawKey,
                AppId = "other-app",
                InstanceId = "inst-1"
            }, "127.0.0.1");

            Assert.That(result.Success, Is.False);
            Assert.That(result.StatusCode, Is.EqualTo(StatusCodes.Status401Unauthorized));
            Assert.That(result.ErrorCode, Is.EqualTo("invalid_key"));
            Assert.That(result.Message, Does.Not.Contain("sa-gallery"));
        }

        [TestCase("Revoked", "license_revoked")]
        [TestCase("Suspended", "license_suspended")]
        public async Task VerifyLicenseAsync_RevokedOrSuspended_Returns403WithMachineReadableCode(string status, string expectedError)
        {
            using var crypto = CreateRealCryptoService();
            var rawKey = crypto.GenerateProductKey();
            var license = new AppLicense
            {
                LicenseId = Guid.NewGuid(),
                Status = status,
                MaxInstances = 1
            };

            var repoMock = SetupRepositoryWithPolicy(license, "sa-gallery");
            var service = new LicenseService(repoMock.Object, crypto);

            var result = await service.VerifyLicenseAsync(new VerifyLicenseRequest
            {
                ProductKey = rawKey,
                AppId = "sa-gallery",
                InstanceId = "inst-1"
            }, "127.0.0.1");

            Assert.That(result.Success, Is.False);
            Assert.That(result.StatusCode, Is.EqualTo(StatusCodes.Status403Forbidden));
            Assert.That(result.ErrorCode, Is.EqualTo(expectedError));
        }

        [Test]
        public async Task VerifyLicenseAsync_ExpiredLicense_Returns403LicenseExpired()
        {
            using var crypto = CreateRealCryptoService();
            var rawKey = crypto.GenerateProductKey();
            var license = new AppLicense
            {
                LicenseId = Guid.NewGuid(),
                Status = "Active",
                ExpiresAt = DateTime.UtcNow.AddMinutes(-1),
                MaxInstances = 1
            };

            var repoMock = SetupRepositoryWithPolicy(license, "sa-gallery");
            var service = new LicenseService(repoMock.Object, crypto);

            var result = await service.VerifyLicenseAsync(new VerifyLicenseRequest
            {
                ProductKey = rawKey,
                AppId = "sa-gallery",
                InstanceId = "inst-1"
            }, "127.0.0.1");

            Assert.That(result.Success, Is.False);
            Assert.That(result.StatusCode, Is.EqualTo(StatusCodes.Status403Forbidden));
            Assert.That(result.ErrorCode, Is.EqualTo("license_expired"));
        }

        [Test]
        public async Task VerifyLicenseAsync_OriginValidation_RejectsDisallowedAndAllowsNormalizedMatch()
        {
            using var crypto = CreateRealCryptoService();
            var rawKey = crypto.GenerateProductKey();
            var license = new AppLicense
            {
                LicenseId = Guid.NewGuid(),
                Status = "Active",
                MaxInstances = 2,
                AllowedOrigins = "[\"https://gallery.example.com\"]"
            };

            var repoMock = SetupRepositoryWithPolicy(license, "sa-gallery");
            var service = new LicenseService(repoMock.Object, crypto);

            var disallowed = await service.VerifyLicenseAsync(new VerifyLicenseRequest
            {
                ProductKey = rawKey,
                AppId = "sa-gallery",
                InstanceId = "inst-1",
                Origin = "https://evil.example.com"
            }, "127.0.0.1");

            Assert.That(disallowed.Success, Is.False);
            Assert.That(disallowed.StatusCode, Is.EqualTo(StatusCodes.Status403Forbidden));
            Assert.That(disallowed.ErrorCode, Is.EqualTo("origin_not_allowed"));

            var allowed = await service.VerifyLicenseAsync(new VerifyLicenseRequest
            {
                ProductKey = rawKey,
                AppId = "sa-gallery",
                InstanceId = "inst-1",
                Origin = "HTTPS://GALLERY.EXAMPLE.COM:443/"
            }, "127.0.0.1");

            Assert.That(allowed.Success, Is.True);
            Assert.That(allowed.StatusCode, Is.EqualTo(StatusCodes.Status200OK));
        }

        [Test]
        public async Task VerifyLicenseAsync_MaxInstances_AllowsExistingInstanceAndRejectsNewOverCapacity()
        {
            using var crypto = CreateRealCryptoService();
            var rawKey = crypto.GenerateProductKey();
            var license = new AppLicense
            {
                LicenseId = Guid.NewGuid(),
                KeyPrefix = crypto.ExtractKeyPrefix(rawKey),
                Status = "Active",
                MaxInstances = 1
            };
            var activeInstances = new HashSet<string>(StringComparer.Ordinal) { "inst-existing" };

            var repoMock = new Mock<ILicenseRepository>();
            repoMock.Setup(r => r.VerifyAndUpsertActivationAsync(
                    It.IsAny<string>(),
                    "sa-gallery",
                    It.IsAny<string>(),
                    It.IsAny<string>(),
                    It.IsAny<string>(),
                    It.IsAny<string>(),
                    It.IsAny<Func<AppLicense, string, DateTime, (bool Allowed, string ErrorCode)>>(),
                    It.IsAny<DateTime>()))
                .ReturnsAsync((string _, string app, string inst, string origin, string ver, string ip,
                    Func<AppLicense, string, DateTime, (bool Allowed, string ErrorCode)> validate, DateTime now) =>
                {
                    var (allowed, err) = validate(license, origin, now);
                    if (!allowed)
                    {
                        return new VerifyActivationResult { Success = false, ErrorCode = err };
                    }

                    if (!activeInstances.Contains(inst) && activeInstances.Count >= license.MaxInstances)
                    {
                        return new VerifyActivationResult
                        {
                            Success = false,
                            ErrorCode = "instance_limit_exceeded",
                            ActiveInstances = activeInstances.Count
                        };
                    }

                    activeInstances.Add(inst);
                    return new VerifyActivationResult
                    {
                        Success = true,
                        License = license,
                        AppName = app,
                        ActiveInstances = activeInstances.Count,
                        Activation = new AppLicenseActivation
                        {
                            ActivationId = Guid.NewGuid(),
                            LicenseId = license.LicenseId,
                            InstanceId = inst,
                            Status = "Active"
                        }
                    };
                });

            var service = new LicenseService(repoMock.Object, crypto);

            var renewal = await service.VerifyLicenseAsync(new VerifyLicenseRequest
            {
                ProductKey = rawKey,
                AppId = "sa-gallery",
                InstanceId = "inst-existing"
            }, "127.0.0.1");

            Assert.That(renewal.Success, Is.True);

            var newInstance = await service.VerifyLicenseAsync(new VerifyLicenseRequest
            {
                ProductKey = rawKey,
                AppId = "sa-gallery",
                InstanceId = "inst-new"
            }, "127.0.0.1");

            Assert.That(newInstance.Success, Is.False);
            Assert.That(newInstance.StatusCode, Is.EqualTo(StatusCodes.Status403Forbidden));
            Assert.That(newInstance.ErrorCode, Is.EqualTo("instance_limit_exceeded"));
        }

        [Test]
        public async Task ListLicensesAsync_ReturnsMaskedSummariesWithoutKeyHash()
        {
            var licenseId = Guid.NewGuid();
            var repoMock = new Mock<ILicenseRepository>();
            repoMock.Setup(r => r.ListLicensesAsync("sa-gallery", "Active"))
                .ReturnsAsync(new List<LicenseSummaryRecord>
                {
                    new LicenseSummaryRecord
                    {
                        LicenseId = licenseId,
                        AppId = Guid.NewGuid(),
                        AppName = "sa-gallery",
                        KeyPrefix = "rfe_lic_abcd1234",
                        Label = "Prod",
                        Status = "Active",
                        MaxInstances = 3,
                        ActiveInstances = 1,
                        AllowedOrigins = "[\"https://gallery.example.com\"]",
                        MetadataJson = "{\"tier\":\"pro\"}",
                        CreatedAt = DateTime.UtcNow
                    }
                });

            using var crypto = CreateRealCryptoService();
            var service = new LicenseService(repoMock.Object, crypto);

            var result = await service.ListLicensesAsync("sa-gallery", "Active");

            Assert.That(result.Success, Is.True);
            Assert.That(result.Data, Has.Count.EqualTo(1));
            Assert.That(result.Data[0].LicenseId, Is.EqualTo(licenseId));
            Assert.That(result.Data[0].AppId, Is.EqualTo("sa-gallery"));
            Assert.That(result.Data[0].ActiveInstances, Is.EqualTo(1));

            var json = Newtonsoft.Json.JsonConvert.SerializeObject(result.Data);
            Assert.That(json, Does.Not.Contain("KeyHash"));
            Assert.That(json, Does.Not.Contain("keyHash"));
        }

        [Test]
        public async Task GetLicenseByIdAsync_ReturnsDetailWithActivations_Or404WhenMissing()
        {
            var licenseId = Guid.NewGuid();
            var missingId = Guid.NewGuid();
            var repoMock = new Mock<ILicenseRepository>();
            repoMock.Setup(r => r.GetLicenseByIdAsync(licenseId))
                .ReturnsAsync(new LicenseDetailRecord
                {
                    LicenseId = licenseId,
                    AppName = "sa-gallery",
                    KeyPrefix = "rfe_lic_12345678",
                    Status = "Active",
                    MaxInstances = 2,
                    ActiveInstances = 1,
                    Activations = new List<AppLicenseActivation>
                    {
                        new AppLicenseActivation
                        {
                            ActivationId = Guid.NewGuid(),
                            LicenseId = licenseId,
                            InstanceId = "inst-01",
                            Origin = "https://gallery.example.com",
                            Status = "Active",
                            FirstActivatedAt = DateTime.UtcNow.AddDays(-1),
                            LastSeenAt = DateTime.UtcNow
                        }
                    }
                });
            repoMock.Setup(r => r.GetLicenseByIdAsync(missingId))
                .ReturnsAsync((LicenseDetailRecord)null!);

            using var crypto = CreateRealCryptoService();
            var service = new LicenseService(repoMock.Object, crypto);

            var found = await service.GetLicenseByIdAsync(licenseId);
            Assert.That(found.Success, Is.True);
            Assert.That(found.Data.Activations, Has.Count.EqualTo(1));
            Assert.That(found.Data.Activations[0].InstanceId, Is.EqualTo("inst-01"));

            var missing = await service.GetLicenseByIdAsync(missingId);
            Assert.That(missing.Success, Is.False);
            Assert.That(missing.StatusCode, Is.EqualTo(StatusCodes.Status404NotFound));
        }

        [Test]
        public async Task UpdateLicenseAsync_RejectsRevokedStatus_AndUpdatesMutableFields()
        {
            var licenseId = Guid.NewGuid();
            LicenseUpdateFields? capturedUpdate = null;

            var repoMock = new Mock<ILicenseRepository>();
            repoMock.Setup(r => r.UpdateLicenseAsync(licenseId, It.IsAny<LicenseUpdateFields>()))
                .Callback<Guid, LicenseUpdateFields>((_, u) => capturedUpdate = u)
                .ReturnsAsync(new AppLicense
                {
                    LicenseId = licenseId,
                    KeyPrefix = "rfe_lic_12345678",
                    Label = "Updated",
                    Status = "Suspended",
                    MaxInstances = 5
                });
            repoMock.Setup(r => r.GetLicenseByIdAsync(licenseId))
                .ReturnsAsync(new LicenseDetailRecord
                {
                    LicenseId = licenseId,
                    AppName = "sa-gallery",
                    KeyPrefix = "rfe_lic_12345678",
                    Label = "Updated",
                    Status = "Suspended",
                    MaxInstances = 5,
                    ActiveInstances = 0
                });

            using var crypto = CreateRealCryptoService();
            var service = new LicenseService(repoMock.Object, crypto);

            var invalidStatus = await service.UpdateLicenseAsync(licenseId, new UpdateLicenseRequest
            {
                Status = "Revoked"
            });
            Assert.That(invalidStatus.Success, Is.False);
            Assert.That(invalidStatus.StatusCode, Is.EqualTo(StatusCodes.Status400BadRequest));
            Assert.That(invalidStatus.ErrorCode, Is.EqualTo("invalid_status"));

            var updated = await service.UpdateLicenseAsync(licenseId, new UpdateLicenseRequest
            {
                Label = "Updated",
                ClearExpiresAt = true,
                MaxInstances = 5,
                ClearLeaseTtl = true,
                AllowedOrigins = new List<string> { "HTTPS://Gallery.Example.com/" },
                Status = "suspended"
            });

            Assert.That(updated.Success, Is.True);
            Assert.That(updated.Data.Status, Is.EqualTo("Suspended"));
            Assert.That(updated.Data.MaxInstances, Is.EqualTo(5));
            Assert.That(capturedUpdate, Is.Not.Null);
            Assert.That(capturedUpdate!.UpdateExpiresAt, Is.True);
            Assert.That(capturedUpdate.ExpiresAt, Is.Null);
            Assert.That(capturedUpdate.UpdateLeaseTtlSeconds, Is.True);
            Assert.That(capturedUpdate.LeaseTtlSeconds, Is.Null);
            Assert.That(capturedUpdate.UpdateAllowedOrigins, Is.True);
            Assert.That(capturedUpdate.AllowedOrigins, Is.EqualTo("[\"https://gallery.example.com\"]"));
        }

        [Test]
        public async Task RevokeLicenseAsync_ForceDeactivateActivationAsync_AndDeactivateByKeyAsync_WorkAsExpected()
        {
            using var crypto = CreateRealCryptoService();
            var rawKey = crypto.GenerateProductKey();
            var keyHash = crypto.HashProductKey(rawKey);
            var licenseId = Guid.NewGuid();
            var activationId = Guid.NewGuid();

            var repoMock = new Mock<ILicenseRepository>();
            repoMock.Setup(r => r.RevokeLicenseAsync(licenseId, "Revoked", "Customer refunded", It.IsAny<DateTime>()))
                .ReturnsAsync(true);
            repoMock.Setup(r => r.ForceDeactivateActivationAsync(licenseId, activationId))
                .ReturnsAsync(true);
            repoMock.Setup(r => r.DeactivateByKeyAsync(keyHash, "sa-gallery", "inst-01", It.IsAny<DateTime>()))
                .ReturnsAsync(true);
            repoMock.Setup(r => r.DeactivateByKeyAsync(keyHash, "sa-gallery", "inst-missing", It.IsAny<DateTime>()))
                .ReturnsAsync(false);

            var service = new LicenseService(repoMock.Object, crypto);

            var revoked = await service.RevokeLicenseAsync(licenseId, new RevokeLicenseRequest { Reason = "Customer refunded" });
            Assert.That(revoked.Success, Is.True);
            Assert.That(revoked.StatusCode, Is.EqualTo(StatusCodes.Status200OK));

            var forced = await service.ForceDeactivateActivationAsync(licenseId, activationId);
            Assert.That(forced.Success, Is.True);
            Assert.That(forced.StatusCode, Is.EqualTo(StatusCodes.Status200OK));

            var deactivated = await service.DeactivateByKeyAsync(new DeactivateLicenseRequest
            {
                ProductKey = rawKey,
                AppId = "sa-gallery",
                InstanceId = "inst-01"
            });
            Assert.That(deactivated.Success, Is.True);

            var missing = await service.DeactivateByKeyAsync(new DeactivateLicenseRequest
            {
                ProductKey = rawKey,
                AppId = "sa-gallery",
                InstanceId = "inst-missing"
            });
            Assert.That(missing.Success, Is.False);
            Assert.That(missing.StatusCode, Is.EqualTo(StatusCodes.Status404NotFound));
        }

        private static Mock<ILicenseRepository> SetupRepositoryWithPolicy(AppLicense license, string appName)
        {
            var repoMock = new Mock<ILicenseRepository>();
            repoMock.Setup(r => r.VerifyAndUpsertActivationAsync(
                    It.IsAny<string>(),
                    appName,
                    It.IsAny<string>(),
                    It.IsAny<string>(),
                    It.IsAny<string>(),
                    It.IsAny<string>(),
                    It.IsAny<Func<AppLicense, string, DateTime, (bool Allowed, string ErrorCode)>>(),
                    It.IsAny<DateTime>()))
                .ReturnsAsync((string _, string app, string inst, string origin, string ver, string ip,
                    Func<AppLicense, string, DateTime, (bool Allowed, string ErrorCode)> validate, DateTime now) =>
                {
                    var (allowed, err) = validate(license, origin, now);
                    if (!allowed)
                    {
                        return new VerifyActivationResult { Success = false, ErrorCode = err };
                    }

                    return new VerifyActivationResult
                    {
                        Success = true,
                        License = license,
                        AppName = app,
                        ActiveInstances = 1,
                        Activation = new AppLicenseActivation
                        {
                            ActivationId = Guid.NewGuid(),
                            LicenseId = license.LicenseId,
                            InstanceId = inst,
                            Origin = origin,
                            Status = "Active"
                        }
                    };
                });
            return repoMock;
        }
    }
}
