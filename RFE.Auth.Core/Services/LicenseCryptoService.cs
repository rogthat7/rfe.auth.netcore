using System;
using System.Collections.Generic;
using System.IdentityModel.Tokens.Jwt;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Options;
using Microsoft.IdentityModel.Tokens;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using RFE.Auth.Core.Interfaces.Services;
using RFE.Auth.Core.Models.License;

namespace RFE.Auth.Core.Services
{
    public class LicenseCryptoService : ILicenseCryptoService, IDisposable
    {
        private const string ProductKeyPrefix = "rfe_lic_";
        private const string TokenTypeHeader = "rfe-license+jwt";
        private const string DefaultDevKeyFileName = "license-dev-signing.pem";

        private readonly LicenseSigningOptions _options;
        private readonly string _issuer;
        private readonly ECDsa _signingEcdsa;
        private readonly ECDsaSecurityKey _signingKey;
        private readonly SigningCredentials _signingCredentials;
        private readonly List<object> _jwksEntries = new List<object>();

        public string CurrentKeyId { get; }

        public LicenseCryptoService(
            IOptions<LicenseSigningOptions> options,
            IConfiguration configuration = null,
            IHostEnvironment env = null)
        {
            _options = options?.Value ?? new LicenseSigningOptions();
            _issuer = ResolveIssuer(_options, configuration);

            var isDevelopment = IsDevelopmentEnvironment(configuration, env);
            _signingEcdsa = LoadOrCreateSigningKey(isDevelopment);

            var tempKey = new ECDsaSecurityKey(_signingEcdsa);
            var publicJwk = JsonWebKeyConverter.ConvertFromECDsaSecurityKey(tempKey);
            CurrentKeyId = !string.IsNullOrWhiteSpace(_options.KeyId)
                ? _options.KeyId.Trim()
                : ComputeEcJwkThumbprint(publicJwk);

            _signingKey = new ECDsaSecurityKey(_signingEcdsa) { KeyId = CurrentKeyId };
            _signingCredentials = new SigningCredentials(_signingKey, SecurityAlgorithms.EcdsaSha256);

            var seenKids = new HashSet<string>(StringComparer.Ordinal);
            _jwksEntries.Add(ProjectEcJwk(publicJwk, CurrentKeyId));
            seenKids.Add(CurrentKeyId);

            foreach (var prevKeyMaterial in ResolvePreviousPublicKeys(_options, configuration))
            {
                var prevEntry = ParsePreviousPublicKeyEntry(prevKeyMaterial, out var prevKid);
                if (prevEntry != null && seenKids.Add(prevKid))
                {
                    _jwksEntries.Add(prevEntry);
                }
            }
        }

        public string GenerateProductKey()
        {
            var bytes = RandomNumberGenerator.GetBytes(32);
            return ProductKeyPrefix + Base64UrlEncoder.Encode(bytes);
        }

        public string ExtractKeyPrefix(string productKey)
        {
            if (string.IsNullOrWhiteSpace(productKey))
            {
                return string.Empty;
            }

            var trimmed = productKey.Trim();
            return trimmed.Length <= 16 ? trimmed : trimmed.Substring(0, 16);
        }

        public string HashProductKey(string productKey)
        {
            if (string.IsNullOrWhiteSpace(productKey))
            {
                throw new ArgumentException("Product key cannot be empty.", nameof(productKey));
            }

            var normalizedBytes = Encoding.UTF8.GetBytes(productKey.Trim());
            byte[] hash;
            if (!string.IsNullOrEmpty(_options.KeyPepper))
            {
                var pepperBytes = Encoding.UTF8.GetBytes(_options.KeyPepper);
                using var hmac = new HMACSHA256(pepperBytes);
                hash = hmac.ComputeHash(normalizedBytes);
            }
            else
            {
                hash = SHA256.HashData(normalizedBytes);
            }

            return Convert.ToHexStringLower(hash);
        }

        public SignedLeaseResult SignLease(SignedLeaseRequest request)
        {
            if (request == null) throw new ArgumentNullException(nameof(request));
            if (request.License == null) throw new ArgumentNullException(nameof(request.License));
            if (string.IsNullOrWhiteSpace(request.AppName))
                throw new ArgumentException("AppName is required.", nameof(request));
            if (string.IsNullOrWhiteSpace(request.InstanceId))
                throw new ArgumentException("InstanceId is required.", nameof(request));

            var now = (request.UtcNow ?? DateTime.UtcNow).ToUniversalTime();
            var configuredTtl = request.License.LeaseTtlSeconds ?? _options.DefaultLeaseTtlSeconds;
            if (configuredTtl <= 0)
            {
                configuredTtl = 86400;
            }

            var requestedExp = now.AddSeconds(configuredTtl);
            var effectiveExp = requestedExp;
            if (request.License.ExpiresAt.HasValue)
            {
                var hardExp = request.License.ExpiresAt.Value.ToUniversalTime();
                if (hardExp < effectiveExp)
                {
                    effectiveExp = hardExp;
                }
            }

            if (effectiveExp <= now)
            {
                throw new InvalidOperationException("Cannot sign lease for an expired license.");
            }

            var actualTtlSeconds = (int)Math.Max(1, Math.Floor((effectiveExp - now).TotalSeconds));
            var graceSeconds = _options.DefaultGraceSeconds >= 0 ? _options.DefaultGraceSeconds : 259200;

            var claims = new Dictionary<string, object>
            {
                ["jti"] = Guid.NewGuid().ToString("D"),
                ["sub"] = request.License.LicenseId.ToString("D"),
                ["app"] = request.AppName,
                ["key_prefix"] = request.License.KeyPrefix ?? string.Empty,
                ["instance_id"] = request.InstanceId,
                ["max_instances"] = request.License.MaxInstances,
                ["grace_seconds"] = graceSeconds
            };

            if (request.License.ExpiresAt.HasValue)
            {
                claims["license_expires_at"] = new DateTimeOffset(
                    DateTime.SpecifyKind(request.License.ExpiresAt.Value.ToUniversalTime(), DateTimeKind.Utc))
                    .ToUnixTimeSeconds();
            }

            if (!string.IsNullOrWhiteSpace(request.License.AllowedOrigins))
            {
                var origins = JsonConvert.DeserializeObject<string[]>(request.License.AllowedOrigins);
                if (origins != null && origins.Length > 0)
                {
                    claims["allowed_origins"] = origins;
                }
            }

            if (!string.IsNullOrWhiteSpace(request.License.MetadataJson))
            {
                using var doc = JsonDocument.Parse(request.License.MetadataJson);
                claims["features"] = doc.RootElement.Clone();
            }

            var handler = new JwtSecurityTokenHandler
            {
                SetDefaultTimesOnTokenCreation = false
            };

            var descriptor = new SecurityTokenDescriptor
            {
                Issuer = _issuer,
                Audience = request.AppName,
                IssuedAt = now,
                NotBefore = now,
                Expires = effectiveExp,
                Claims = claims,
                SigningCredentials = _signingCredentials,
                TokenType = TokenTypeHeader
            };

            var token = handler.CreateEncodedJwt(descriptor);

            return new SignedLeaseResult
            {
                LeaseToken = token,
                ExpiresAt = effectiveExp,
                LeaseTtlSeconds = actualTtlSeconds,
                GraceSeconds = graceSeconds,
                KeyId = CurrentKeyId
            };
        }

        public string GetJwksJson()
        {
            return JsonConvert.SerializeObject(new { keys = _jwksEntries });
        }

        public void Dispose()
        {
            _signingEcdsa?.Dispose();
        }

        private ECDsa LoadOrCreateSigningKey(bool isDevelopment)
        {
            if (!string.IsNullOrWhiteSpace(_options.PrivateKeyPem))
            {
                return ImportPrivateKeyFromPem(_options.PrivateKeyPem);
            }

            if (!string.IsNullOrWhiteSpace(_options.PrivateKeyBase64))
            {
                return ImportPrivateKeyFromBase64(_options.PrivateKeyBase64);
            }

            if (isDevelopment)
            {
                return LoadOrPersistDevSigningKey();
            }

            throw new InvalidOperationException(
                "LicenseSigning:PrivateKeyPem or LicenseSigning:PrivateKeyBase64 must be configured in non-Development environments.");
        }

        private ECDsa LoadOrPersistDevSigningKey()
        {
            var devKeyPath = !string.IsNullOrWhiteSpace(_options.DevKeyFilePath)
                ? _options.DevKeyFilePath.Trim()
                : Path.Combine(AppContext.BaseDirectory, DefaultDevKeyFileName);

            try
            {
                if (File.Exists(devKeyPath))
                {
                    var existingPem = File.ReadAllText(devKeyPath);
                    if (!string.IsNullOrWhiteSpace(existingPem))
                    {
                        return ImportPrivateKeyFromPem(existingPem);
                    }
                }

                var generated = ECDsa.Create(ECCurve.NamedCurves.nistP256);
                var pem = generated.ExportPkcs8PrivateKeyPem();
                var dir = Path.GetDirectoryName(devKeyPath);
                if (!string.IsNullOrEmpty(dir))
                {
                    Directory.CreateDirectory(dir);
                }
                File.WriteAllText(devKeyPath, pem);
                return generated;
            }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException)
            {
                // Read-only filesystem fallback for local dev environments
                return ECDsa.Create(ECCurve.NamedCurves.nistP256);
            }
        }

        private static ECDsa ImportPrivateKeyFromPem(string rawPem)
        {
            var pem = UnescapePem(rawPem);
            var ecdsa = ECDsa.Create();
            ecdsa.ImportFromPem(pem);
            return ecdsa;
        }

        private static ECDsa ImportPrivateKeyFromBase64(string rawBase64)
        {
            var rawBytes = Convert.FromBase64String(rawBase64.Trim());
            var asUtf8 = Encoding.UTF8.GetString(rawBytes).Trim();
            if (asUtf8.StartsWith("-----BEGIN", StringComparison.Ordinal))
            {
                return ImportPrivateKeyFromPem(asUtf8);
            }

            var ecdsa = ECDsa.Create();
            ecdsa.ImportPkcs8PrivateKey(rawBytes, out _);
            return ecdsa;
        }

        private static string UnescapePem(string rawPem)
        {
            return rawPem.Replace("\\r\\n", "\n").Replace("\\n", "\n").Trim();
        }

        private static IEnumerable<string> ResolvePreviousPublicKeys(LicenseSigningOptions options, IConfiguration configuration)
        {
            var results = new List<string>();

            var arrayValues = configuration?.GetSection("LicenseSigning:PreviousPublicKeys").Get<string[]>();
            if (arrayValues != null)
            {
                results.AddRange(arrayValues.Where(v => !string.IsNullOrWhiteSpace(v)));
            }

            if (!string.IsNullOrWhiteSpace(options?.PreviousPublicKeys))
            {
                var split = options.PreviousPublicKeys.Split(new[] { ';' }, StringSplitOptions.RemoveEmptyEntries);
                foreach (var entry in split)
                {
                    if (!string.IsNullOrWhiteSpace(entry))
                    {
                        results.Add(entry.Trim());
                    }
                }
            }

            return results;
        }

        private static object ParsePreviousPublicKeyEntry(string rawEntry, out string kid)
        {
            kid = null;
            if (string.IsNullOrWhiteSpace(rawEntry))
            {
                return null;
            }

            var trimmed = rawEntry.Trim();
            if (trimmed.StartsWith("{", StringComparison.Ordinal))
            {
                var jObj = JObject.Parse(trimmed);
                var kty = jObj["kty"]?.Value<string>();
                var crv = jObj["crv"]?.Value<string>();
                var x = jObj["x"]?.Value<string>();
                var y = jObj["y"]?.Value<string>();
                if (string.IsNullOrWhiteSpace(kty) || string.IsNullOrWhiteSpace(x) || string.IsNullOrWhiteSpace(y))
                {
                    return null;
                }

                var jwk = new JsonWebKey
                {
                    Kty = kty,
                    Crv = crv ?? "P-256",
                    X = x,
                    Y = y
                };

                kid = jObj["kid"]?.Value<string>();
                if (string.IsNullOrWhiteSpace(kid))
                {
                    kid = ComputeEcJwkThumbprint(jwk);
                }

                return new
                {
                    kty = jwk.Kty,
                    use = jObj["use"]?.Value<string>() ?? "sig",
                    kid = kid,
                    alg = jObj["alg"]?.Value<string>() ?? SecurityAlgorithms.EcdsaSha256,
                    crv = jwk.Crv,
                    x = jwk.X,
                    y = jwk.Y
                };
            }

            using var ecdsa = ECDsa.Create();
            ecdsa.ImportFromPem(UnescapePem(trimmed));
            var publicJwk = JsonWebKeyConverter.ConvertFromECDsaSecurityKey(new ECDsaSecurityKey(ecdsa));
            kid = ComputeEcJwkThumbprint(publicJwk);
            return ProjectEcJwk(publicJwk, kid);
        }

        private static string ResolveIssuer(LicenseSigningOptions options, IConfiguration configuration)
        {
            if (!string.IsNullOrWhiteSpace(options?.Issuer))
            {
                return options.Issuer.Trim().TrimEnd('/') + "/";
            }

            var raw = configuration?["OpenIddict:Issuer"]
                ?? configuration?["RENDER_EXTERNAL_URL"]
                ?? Environment.GetEnvironmentVariable("RENDER_EXTERNAL_URL")
                ?? "https://localhost:5001/";

            return raw.Trim().TrimEnd('/') + "/";
        }

        private static bool IsDevelopmentEnvironment(IConfiguration configuration, IHostEnvironment env)
        {
            if (env != null)
            {
                return env.IsDevelopment();
            }

            var envName = configuration?["ASPNETCORE_ENVIRONMENT"]
                ?? Environment.GetEnvironmentVariable("ASPNETCORE_ENVIRONMENT");
            return string.Equals(envName, Environments.Development, StringComparison.OrdinalIgnoreCase);
        }

        private static string ComputeEcJwkThumbprint(JsonWebKey jwk)
        {
            var canonical = $"{{\"crv\":\"{jwk.Crv}\",\"kty\":\"{jwk.Kty}\",\"x\":\"{jwk.X}\",\"y\":\"{jwk.Y}\"}}";
            var hash = SHA256.HashData(Encoding.UTF8.GetBytes(canonical));
            return Base64UrlEncoder.Encode(hash);
        }

        private static object ProjectEcJwk(JsonWebKey jwk, string kid)
        {
            return new
            {
                kty = jwk.Kty,
                use = "sig",
                kid = kid,
                alg = SecurityAlgorithms.EcdsaSha256,
                crv = jwk.Crv,
                x = jwk.X,
                y = jwk.Y
            };
        }
    }
}
