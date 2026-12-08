using System;
using System.Collections.Generic;
using System.IdentityModel.Tokens.Jwt;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Options;
using Microsoft.IdentityModel.Tokens;
using Moq;
using Newtonsoft.Json.Linq;
using NUnit.Framework;
using RFE.Auth.Core.Models.License;
using RFE.Auth.Core.Services;

namespace RFE.Auth.Tests
{
    [TestFixture]
    public class LicenseCryptoServiceTests
    {
        private static (string PrivatePem, string PublicPem, byte[] Pkcs8Der) GenerateEcP256KeyPair()
        {
            using var ecdsa = ECDsa.Create(ECCurve.NamedCurves.nistP256);
            return (
                ecdsa.ExportPkcs8PrivateKeyPem(),
                ecdsa.ExportSubjectPublicKeyInfoPem(),
                ecdsa.ExportPkcs8PrivateKey());
        }

        private static IHostEnvironment MockEnv(string environmentName)
        {
            var mock = new Mock<IHostEnvironment>();
            mock.SetupGet(e => e.EnvironmentName).Returns(environmentName);
            return mock.Object;
        }

        private static IConfiguration EmptyConfig() =>
            new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>()).Build();

        private static AppLicense CreateSampleLicense(DateTime? expiresAt = null, int? leaseTtlSeconds = null) =>
            new AppLicense
            {
                LicenseId = Guid.NewGuid(),
                AppId = Guid.NewGuid(),
                KeyPrefix = "rfe_lic_test1234",
                KeyHash = new string('a', 64),
                Status = "Active",
                MaxInstances = 3,
                ExpiresAt = expiresAt,
                LeaseTtlSeconds = leaseTtlSeconds,
                AllowedOrigins = "[\"https://gallery.example.com\"]",
                MetadataJson = "{\"tier\":\"pro\",\"maxGalleries\":10}"
            };

        [Test]
        public void SignLease_AndGetJwksJson_ValidatesWithJwtSecurityTokenHandler()
        {
            var (privatePem, _, _) = GenerateEcP256KeyPair();
            var options = Options.Create(new LicenseSigningOptions
            {
                PrivateKeyPem = privatePem,
                Issuer = "https://auth.example.com",
                DefaultLeaseTtlSeconds = 3600,
                DefaultGraceSeconds = 259200
            });
            using var service = new LicenseCryptoService(options, EmptyConfig(), MockEnv(Environments.Production));

            var now = DateTime.UtcNow;
            var license = CreateSampleLicense();
            var lease = service.SignLease(new SignedLeaseRequest
            {
                License = license,
                AppName = "sa-gallery",
                InstanceId = "inst-01",
                UtcNow = now
            });

            var jwksJson = service.GetJwksJson();
            var jwksObj = JObject.Parse(jwksJson);
            var firstKey = jwksObj["keys"]![0]!;
            Assert.That((string?)firstKey["kty"], Is.EqualTo("EC"));
            Assert.That((string?)firstKey["use"], Is.EqualTo("sig"));
            Assert.That((string?)firstKey["alg"], Is.EqualTo("ES256"));
            Assert.That((string?)firstKey["crv"], Is.EqualTo("P-256"));
            Assert.That((string?)firstKey["kid"], Is.EqualTo(service.CurrentKeyId));
            Assert.That((string?)firstKey["x"], Is.Not.Null.And.Not.Empty);
            Assert.That((string?)firstKey["y"], Is.Not.Null.And.Not.Empty);

            var jwks = new JsonWebKeySet(jwksJson);
            var handler = new JwtSecurityTokenHandler();
            var validationParams = new TokenValidationParameters
            {
                ValidateIssuer = true,
                ValidIssuer = "https://auth.example.com/",
                ValidateAudience = true,
                ValidAudience = "sa-gallery",
                ValidateLifetime = true,
                IssuerSigningKeys = jwks.GetSigningKeys(),
                ClockSkew = TimeSpan.FromMinutes(1)
            };

            var principal = handler.ValidateToken(lease.LeaseToken, validationParams, out var validatedToken);
            var jwt = (JwtSecurityToken)validatedToken;

            Assert.That(jwt.Header.Typ, Is.EqualTo("rfe-license+jwt"));
            Assert.That(jwt.Header.Alg, Is.EqualTo("ES256"));
            Assert.That(jwt.Header.Kid, Is.EqualTo(service.CurrentKeyId));
            Assert.That(principal.FindFirst("sub")?.Value ?? jwt.Subject, Is.EqualTo(license.LicenseId.ToString("D")));
            Assert.That(jwt.Payload["app"]?.ToString(), Is.EqualTo("sa-gallery"));
            Assert.That(jwt.Payload["key_prefix"]?.ToString(), Is.EqualTo("rfe_lic_test1234"));
            Assert.That(jwt.Payload["instance_id"]?.ToString(), Is.EqualTo("inst-01"));
            Assert.That(Convert.ToInt32(jwt.Payload["max_instances"]), Is.EqualTo(3));
            Assert.That(Convert.ToInt32(jwt.Payload["grace_seconds"]), Is.EqualTo(259200));

            var payloadJson = JObject.Parse(jwt.Payload.SerializeToJson());
            Assert.That(payloadJson["allowed_origins"]?.ToObject<string[]>(), Is.EqualTo(new[] { "https://gallery.example.com" }));
            Assert.That((string?)payloadJson["features"]?["tier"], Is.EqualTo("pro"));
            Assert.That((int?)payloadJson["features"]?["maxGalleries"], Is.EqualTo(10));
        }

        [Test]
        public void Constructor_InProductionWithoutKey_ThrowsInvalidOperationException()
        {
            var options = Options.Create(new LicenseSigningOptions());
            Assert.Throws<InvalidOperationException>(() =>
                new LicenseCryptoService(options, EmptyConfig(), MockEnv(Environments.Production)));
        }

        [Test]
        public void Constructor_LoadsEscapedNewlinePem_AndProducesDeterministicKid()
        {
            var (privatePem, _, _) = GenerateEcP256KeyPair();
            var escapedPem = privatePem.Replace("\r\n", "\\n").Replace("\n", "\\n");

            using var s1 = new LicenseCryptoService(
                Options.Create(new LicenseSigningOptions { PrivateKeyPem = privatePem }),
                EmptyConfig(),
                MockEnv(Environments.Production));
            using var s2 = new LicenseCryptoService(
                Options.Create(new LicenseSigningOptions { PrivateKeyPem = escapedPem }),
                EmptyConfig(),
                MockEnv(Environments.Production));

            Assert.That(s2.CurrentKeyId, Is.EqualTo(s1.CurrentKeyId));
            Assert.That(s2.GetJwksJson(), Is.EqualTo(s1.GetJwksJson()));
        }

        [Test]
        public void Constructor_LoadsBase64Pkcs8Der_AndBase64Pem()
        {
            var (privatePem, _, pkcs8Der) = GenerateEcP256KeyPair();

            using var derService = new LicenseCryptoService(
                Options.Create(new LicenseSigningOptions { PrivateKeyBase64 = Convert.ToBase64String(pkcs8Der) }),
                EmptyConfig(),
                MockEnv(Environments.Production));

            using var pemB64Service = new LicenseCryptoService(
                Options.Create(new LicenseSigningOptions
                {
                    PrivateKeyBase64 = Convert.ToBase64String(Encoding.UTF8.GetBytes(privatePem))
                }),
                EmptyConfig(),
                MockEnv(Environments.Production));

            Assert.That(pemB64Service.CurrentKeyId, Is.EqualTo(derService.CurrentKeyId));
            Assert.That(pemB64Service.GetJwksJson(), Is.EqualTo(derService.GetJwksJson()));
        }

        [Test]
        public void Constructor_InDevelopment_PersistsAndReusesDevSigningKeyFile()
        {
            var tempDir = Path.Combine(Path.GetTempPath(), "rfe-auth-devkey-" + Guid.NewGuid().ToString("N"));
            var keyFile = Path.Combine(tempDir, "license-dev-signing.pem");

            try
            {
                using var first = new LicenseCryptoService(
                    Options.Create(new LicenseSigningOptions { DevKeyFilePath = keyFile }),
                    EmptyConfig(),
                    MockEnv(Environments.Development));

                Assert.That(File.Exists(keyFile), Is.True);

                using var second = new LicenseCryptoService(
                    Options.Create(new LicenseSigningOptions { DevKeyFilePath = keyFile }),
                    EmptyConfig(),
                    MockEnv(Environments.Development));

                Assert.That(second.CurrentKeyId, Is.EqualTo(first.CurrentKeyId));
                Assert.That(second.GetJwksJson(), Is.EqualTo(first.GetJwksJson()));
            }
            finally
            {
                if (Directory.Exists(tempDir))
                {
                    Directory.Delete(tempDir, recursive: true);
                }
            }
        }

        [Test]
        public void SignLease_ClampsExpToLicenseExpiresAt_WhenSoonerThanLeaseTtl()
        {
            var (privatePem, _, _) = GenerateEcP256KeyPair();
            using var service = new LicenseCryptoService(
                Options.Create(new LicenseSigningOptions
                {
                    PrivateKeyPem = privatePem,
                    Issuer = "https://auth.example.com",
                    DefaultLeaseTtlSeconds = 86400
                }),
                EmptyConfig(),
                MockEnv(Environments.Production));

            var now = new DateTime(2026, 12, 8, 12, 0, 0, DateTimeKind.Utc);
            var hardExpiry = now.AddMinutes(15);
            var license = CreateSampleLicense(expiresAt: hardExpiry, leaseTtlSeconds: 86400);

            var lease = service.SignLease(new SignedLeaseRequest
            {
                License = license,
                AppName = "sa-gallery",
                InstanceId = "inst-clamp",
                UtcNow = now
            });

            Assert.That(lease.ExpiresAt, Is.EqualTo(hardExpiry));
            Assert.That(lease.LeaseTtlSeconds, Is.EqualTo(900));

            var jwt = new JwtSecurityTokenHandler().ReadJwtToken(lease.LeaseToken);
            Assert.That(jwt.ValidTo, Is.EqualTo(hardExpiry));
            var expectedUnix = new DateTimeOffset(hardExpiry).ToUnixTimeSeconds();
            Assert.That(Convert.ToInt64(jwt.Payload["license_expires_at"]), Is.EqualTo(expectedUnix));
        }

        [Test]
        public void SignLease_ExpiredLicense_ThrowsInvalidOperationException()
        {
            var (privatePem, _, _) = GenerateEcP256KeyPair();
            using var service = new LicenseCryptoService(
                Options.Create(new LicenseSigningOptions { PrivateKeyPem = privatePem }),
                EmptyConfig(),
                MockEnv(Environments.Production));

            var now = DateTime.UtcNow;
            var license = CreateSampleLicense(expiresAt: now.AddMinutes(-5));

            Assert.Throws<InvalidOperationException>(() => service.SignLease(new SignedLeaseRequest
            {
                License = license,
                AppName = "sa-gallery",
                InstanceId = "inst-expired",
                UtcNow = now
            }));
        }

        [Test]
        public void GetJwksJson_WithPreviousPublicKeys_ValidatesOlderRotatedLease()
        {
            var (keyAPrivatePem, keyAPublicPem, _) = GenerateEcP256KeyPair();
            var (keyBPrivatePem, _, _) = GenerateEcP256KeyPair();
            var (_, keyCPublicPem, _) = GenerateEcP256KeyPair();

            using var keyAService = new LicenseCryptoService(
                Options.Create(new LicenseSigningOptions
                {
                    PrivateKeyPem = keyAPrivatePem,
                    Issuer = "https://auth.example.com"
                }),
                EmptyConfig(),
                MockEnv(Environments.Production));

            var keyAJwkJson = JObject.Parse(keyAService.GetJwksJson())["keys"]![0]!.ToString();

            var oldLease = keyAService.SignLease(new SignedLeaseRequest
            {
                License = CreateSampleLicense(),
                AppName = "sa-gallery",
                InstanceId = "inst-rot",
                UtcNow = DateTime.UtcNow
            });

            // Rotate to Key B, carrying Key A via semicolon-delimited public PEM AND Key C via semicolon string + JWK in config array
            var escapedKeyAPublicPem = keyAPublicPem.Replace("\r\n", "\\n").Replace("\n", "\\n");

            var configWithArray = new ConfigurationBuilder()
                .AddInMemoryCollection(new Dictionary<string, string?>
                {
                    ["LicenseSigning:PreviousPublicKeys:0"] = keyAJwkJson
                })
                .Build();

            using var rotatedService = new LicenseCryptoService(
                Options.Create(new LicenseSigningOptions
                {
                    PrivateKeyPem = keyBPrivatePem,
                    Issuer = "https://auth.example.com",
                    PreviousPublicKeys = escapedKeyAPublicPem + ";" + keyCPublicPem
                }),
                configWithArray,
                MockEnv(Environments.Production));

            var jwksJson = rotatedService.GetJwksJson();
            var jwksObj = JObject.Parse(jwksJson);
            // Key B (current) + Key A (deduplicated between array & string) + Key C = 3 unique keys
            Assert.That(jwksObj["keys"]!.Count(), Is.EqualTo(3));

            var jwks = new JsonWebKeySet(jwksJson);
            var handler = new JwtSecurityTokenHandler();
            handler.ValidateToken(oldLease.LeaseToken, new TokenValidationParameters
            {
                ValidateIssuer = true,
                ValidIssuer = "https://auth.example.com/",
                ValidateAudience = true,
                ValidAudience = "sa-gallery",
                ValidateLifetime = true,
                IssuerSigningKeys = jwks.GetSigningKeys()
            }, out var validated);

            Assert.That(((JwtSecurityToken)validated).Header.Kid, Is.EqualTo(keyAService.CurrentKeyId));
        }

        [Test]
        public void GenerateProductKey_AndHashProductKey_AreUniqueAndDeterministic()
        {
            var (privatePem, _, _) = GenerateEcP256KeyPair();
            using var unpeppered = new LicenseCryptoService(
                Options.Create(new LicenseSigningOptions { PrivateKeyPem = privatePem }),
                EmptyConfig(),
                MockEnv(Environments.Production));
            using var peppered = new LicenseCryptoService(
                Options.Create(new LicenseSigningOptions
                {
                    PrivateKeyPem = privatePem,
                    KeyPepper = "super-secret-pepper"
                }),
                EmptyConfig(),
                MockEnv(Environments.Production));

            var key1 = unpeppered.GenerateProductKey();
            var key2 = unpeppered.GenerateProductKey();

            Assert.That(key1, Does.StartWith("rfe_lic_"));
            Assert.That(key2, Does.StartWith("rfe_lic_"));
            Assert.That(key1, Is.Not.EqualTo(key2));
            Assert.That(unpeppered.ExtractKeyPrefix(key1), Is.EqualTo(key1.Substring(0, 16)));

            var hash1a = unpeppered.HashProductKey(key1);
            var hash1b = unpeppered.HashProductKey("  " + key1 + "  ");
            Assert.That(hash1a, Has.Length.EqualTo(64));
            Assert.That(hash1a, Is.EqualTo(hash1b));
            Assert.That(hash1a, Is.EqualTo(hash1a.ToLowerInvariant()));

            var pepperedHash = peppered.HashProductKey(key1);
            Assert.That(pepperedHash, Has.Length.EqualTo(64));
            Assert.That(pepperedHash, Is.Not.EqualTo(hash1a));
            Assert.That(pepperedHash, Is.EqualTo(peppered.HashProductKey(key1)));
        }
    }
}
