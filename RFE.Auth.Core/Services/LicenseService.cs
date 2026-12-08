using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Http;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using RFE.Auth.Core.Interfaces.Repositories;
using RFE.Auth.Core.Interfaces.Services;
using RFE.Auth.Core.Models.License;

namespace RFE.Auth.Core.Services
{
    public class LicenseService : ILicenseService
    {
        private readonly ILicenseRepository _repository;
        private readonly ILicenseCryptoService _cryptoService;

        public LicenseService(ILicenseRepository repository, ILicenseCryptoService cryptoService)
        {
            _repository = repository ?? throw new ArgumentNullException(nameof(repository));
            _cryptoService = cryptoService ?? throw new ArgumentNullException(nameof(cryptoService));
        }

        public async Task<LicenseServiceResult<IssueLicenseResponse>> IssueLicenseAsync(IssueLicenseRequest request, Guid? createdByUserId)
        {
            if (request == null || string.IsNullOrWhiteSpace(request.AppId))
            {
                return LicenseServiceResult<IssueLicenseResponse>.Fail(
                    StatusCodes.Status400BadRequest,
                    "invalid_request",
                    "AppId is required.");
            }

            if (request.MaxInstances < 1)
            {
                return LicenseServiceResult<IssueLicenseResponse>.Fail(
                    StatusCodes.Status400BadRequest,
                    "invalid_request",
                    "MaxInstances must be at least 1.");
            }

            if (request.LeaseTtlSeconds.HasValue && request.LeaseTtlSeconds.Value <= 0)
            {
                return LicenseServiceResult<IssueLicenseResponse>.Fail(
                    StatusCodes.Status400BadRequest,
                    "invalid_request",
                    "LeaseTtlSeconds must be greater than 0.");
            }

            var app = await _repository.GetApplicationBySlugOrIdAsync(request.AppId.Trim());
            if (app == null)
            {
                return LicenseServiceResult<IssueLicenseResponse>.Fail(
                    StatusCodes.Status404NotFound,
                    "application_not_found",
                    $"Application '{request.AppId.Trim()}' was not found.");
            }

            var normalizedOrigins = NormalizeOrigins(request.AllowedOrigins);
            var allowedOriginsJson = normalizedOrigins.Count > 0
                ? JsonConvert.SerializeObject(normalizedOrigins)
                : null;

            var metadataJson = request.Metadata != null && request.Metadata.HasValues
                ? request.Metadata.ToString(Formatting.None)
                : null;

            var plaintextKey = _cryptoService.GenerateProductKey();
            var keyPrefix = _cryptoService.ExtractKeyPrefix(plaintextKey);
            var keyHash = _cryptoService.HashProductKey(plaintextKey);
            var now = DateTime.UtcNow;

            var entity = new AppLicense
            {
                LicenseId = Guid.NewGuid(),
                AppId = app.AppId,
                KeyPrefix = keyPrefix,
                KeyHash = keyHash,
                Label = string.IsNullOrWhiteSpace(request.Label) ? null : request.Label.Trim(),
                Status = "Active",
                ExpiresAt = request.ExpiresAt?.ToUniversalTime(),
                MaxInstances = request.MaxInstances,
                LeaseTtlSeconds = request.LeaseTtlSeconds,
                AllowedOrigins = allowedOriginsJson,
                MetadataJson = metadataJson,
                CreatedAt = now,
                CreatedByUserId = createdByUserId
            };

            var created = await _repository.CreateLicenseAsync(entity);

            return LicenseServiceResult<IssueLicenseResponse>.Ok(
                new IssueLicenseResponse
                {
                    LicenseId = created.LicenseId,
                    AppId = app.AppName,
                    ProductKey = plaintextKey,
                    KeyPrefix = created.KeyPrefix,
                    Label = created.Label,
                    Status = created.Status,
                    MaxInstances = created.MaxInstances,
                    LeaseTtlSeconds = created.LeaseTtlSeconds,
                    ExpiresAt = created.ExpiresAt,
                    AllowedOrigins = normalizedOrigins,
                    Metadata = ParseJObject(created.MetadataJson),
                    CreatedAt = created.CreatedAt
                },
                StatusCodes.Status201Created);
        }

        public async Task<LicenseServiceResult<IReadOnlyList<LicenseSummaryDto>>> ListLicensesAsync(string appId = null, string status = null)
        {
            var records = await _repository.ListLicensesAsync(appId, status);
            var dtos = records.Select(MapSummary).ToList();
            return LicenseServiceResult<IReadOnlyList<LicenseSummaryDto>>.Ok(dtos);
        }

        public async Task<LicenseServiceResult<LicenseDetailDto>> GetLicenseByIdAsync(Guid licenseId)
        {
            if (licenseId == Guid.Empty)
            {
                return LicenseServiceResult<LicenseDetailDto>.Fail(
                    StatusCodes.Status400BadRequest,
                    "invalid_request",
                    "LicenseId is required.");
            }

            var detail = await _repository.GetLicenseByIdAsync(licenseId);
            if (detail == null)
            {
                return LicenseServiceResult<LicenseDetailDto>.Fail(
                    StatusCodes.Status404NotFound,
                    "license_not_found",
                    "License not found.");
            }

            return LicenseServiceResult<LicenseDetailDto>.Ok(MapDetail(detail));
        }

        public async Task<LicenseServiceResult<LicenseSummaryDto>> UpdateLicenseAsync(Guid licenseId, UpdateLicenseRequest request)
        {
            if (licenseId == Guid.Empty || request == null)
            {
                return LicenseServiceResult<LicenseSummaryDto>.Fail(
                    StatusCodes.Status400BadRequest,
                    "invalid_request",
                    "Valid licenseId and update payload are required.");
            }

            if (request.MaxInstances.HasValue && request.MaxInstances.Value < 1)
            {
                return LicenseServiceResult<LicenseSummaryDto>.Fail(
                    StatusCodes.Status400BadRequest,
                    "invalid_request",
                    "MaxInstances must be at least 1.");
            }

            if (request.LeaseTtlSeconds.HasValue && request.LeaseTtlSeconds.Value <= 0)
            {
                return LicenseServiceResult<LicenseSummaryDto>.Fail(
                    StatusCodes.Status400BadRequest,
                    "invalid_request",
                    "LeaseTtlSeconds must be greater than 0.");
            }

            string normalizedStatus = null;
            if (!string.IsNullOrWhiteSpace(request.Status))
            {
                var trimmedStatus = request.Status.Trim();
                if (string.Equals(trimmedStatus, "Active", StringComparison.OrdinalIgnoreCase))
                {
                    normalizedStatus = "Active";
                }
                else if (string.Equals(trimmedStatus, "Suspended", StringComparison.OrdinalIgnoreCase))
                {
                    normalizedStatus = "Suspended";
                }
                else
                {
                    return LicenseServiceResult<LicenseSummaryDto>.Fail(
                        StatusCodes.Status400BadRequest,
                        "invalid_status",
                        "Status must be 'Active' or 'Suspended'. Use POST /api/licenses/{licenseId}/revoke to revoke a license.");
                }
            }

            var updateFields = new LicenseUpdateFields
            {
                UpdateLabel = request.Label != null,
                Label = string.IsNullOrWhiteSpace(request.Label) ? null : request.Label.Trim(),
                UpdateExpiresAt = request.ClearExpiresAt || request.ExpiresAt.HasValue,
                ExpiresAt = request.ClearExpiresAt ? null : request.ExpiresAt?.ToUniversalTime(),
                MaxInstances = request.MaxInstances,
                UpdateLeaseTtlSeconds = request.ClearLeaseTtl || request.LeaseTtlSeconds.HasValue,
                LeaseTtlSeconds = request.ClearLeaseTtl ? null : request.LeaseTtlSeconds,
                Status = normalizedStatus
            };

            if (request.AllowedOrigins != null)
            {
                var normalizedOrigins = NormalizeOrigins(request.AllowedOrigins);
                updateFields.UpdateAllowedOrigins = true;
                updateFields.AllowedOrigins = normalizedOrigins.Count > 0
                    ? JsonConvert.SerializeObject(normalizedOrigins)
                    : null;
            }

            if (request.Metadata != null)
            {
                updateFields.UpdateMetadataJson = true;
                updateFields.MetadataJson = request.Metadata.HasValues
                    ? request.Metadata.ToString(Formatting.None)
                    : null;
            }

            var updated = await _repository.UpdateLicenseAsync(licenseId, updateFields);
            if (updated == null)
            {
                return LicenseServiceResult<LicenseSummaryDto>.Fail(
                    StatusCodes.Status404NotFound,
                    "license_not_found",
                    "License not found.");
            }

            var detail = await _repository.GetLicenseByIdAsync(licenseId);
            if (detail != null)
            {
                return LicenseServiceResult<LicenseSummaryDto>.Ok(MapSummary(detail));
            }

            return LicenseServiceResult<LicenseSummaryDto>.Ok(new LicenseSummaryDto
            {
                LicenseId = updated.LicenseId,
                KeyPrefix = updated.KeyPrefix,
                Label = updated.Label,
                Status = updated.Status,
                ExpiresAt = updated.ExpiresAt,
                MaxInstances = updated.MaxInstances,
                LeaseTtlSeconds = updated.LeaseTtlSeconds,
                AllowedOrigins = DeserializeOrigins(updated.AllowedOrigins),
                Metadata = ParseJObject(updated.MetadataJson),
                CreatedAt = updated.CreatedAt,
                RevokedAt = updated.RevokedAt,
                RevocationReason = updated.RevocationReason,
                LastVerifiedAt = updated.LastVerifiedAt
            });
        }

        public async Task<LicenseServiceResult<bool>> RevokeLicenseAsync(Guid licenseId, RevokeLicenseRequest request)
        {
            if (licenseId == Guid.Empty)
            {
                return LicenseServiceResult<bool>.Fail(
                    StatusCodes.Status400BadRequest,
                    "invalid_request",
                    "LicenseId is required.");
            }

            var targetStatus = "Revoked";
            if (!string.IsNullOrWhiteSpace(request?.Status))
            {
                var trimmed = request.Status.Trim();
                if (string.Equals(trimmed, "Revoked", StringComparison.OrdinalIgnoreCase))
                {
                    targetStatus = "Revoked";
                }
                else if (string.Equals(trimmed, "Suspended", StringComparison.OrdinalIgnoreCase))
                {
                    targetStatus = "Suspended";
                }
                else
                {
                    return LicenseServiceResult<bool>.Fail(
                        StatusCodes.Status400BadRequest,
                        "invalid_status",
                        "Revocation status must be 'Revoked' or 'Suspended'.");
                }
            }

            var updated = await _repository.RevokeLicenseAsync(
                licenseId,
                targetStatus,
                string.IsNullOrWhiteSpace(request?.Reason) ? null : request.Reason.Trim(),
                DateTime.UtcNow);

            if (!updated)
            {
                return LicenseServiceResult<bool>.Fail(
                    StatusCodes.Status404NotFound,
                    "license_not_found",
                    "License not found.");
            }

            return LicenseServiceResult<bool>.Ok(true, StatusCodes.Status200OK, $"License {targetStatus.ToLowerInvariant()} successfully.");
        }

        public async Task<LicenseServiceResult<bool>> ForceDeactivateActivationAsync(Guid licenseId, Guid activationId)
        {
            if (licenseId == Guid.Empty || activationId == Guid.Empty)
            {
                return LicenseServiceResult<bool>.Fail(
                    StatusCodes.Status400BadRequest,
                    "invalid_request",
                    "LicenseId and ActivationId are required.");
            }

            var deactivated = await _repository.ForceDeactivateActivationAsync(licenseId, activationId);
            if (!deactivated)
            {
                return LicenseServiceResult<bool>.Fail(
                    StatusCodes.Status404NotFound,
                    "activation_not_found",
                    "Activation not found for this license.");
            }

            return LicenseServiceResult<bool>.Ok(true, StatusCodes.Status200OK, "Activation deactivated successfully.");
        }

        public async Task<LicenseServiceResult<VerifyLicenseResponse>> VerifyLicenseAsync(VerifyLicenseRequest request, string clientIp)
        {
            if (request == null ||
                string.IsNullOrWhiteSpace(request.ProductKey) ||
                string.IsNullOrWhiteSpace(request.AppId) ||
                string.IsNullOrWhiteSpace(request.InstanceId))
            {
                return LicenseServiceResult<VerifyLicenseResponse>.Fail(
                    StatusCodes.Status400BadRequest,
                    "invalid_request",
                    "productKey, appId, and instanceId are required.");
            }

            var keyHash = _cryptoService.HashProductKey(request.ProductKey);
            var normalizedOrigin = string.IsNullOrWhiteSpace(request.Origin)
                ? null
                : NormalizeOrigin(request.Origin);
            var now = DateTime.UtcNow;

            var activationResult = await _repository.VerifyAndUpsertActivationAsync(
                keyHash,
                request.AppId.Trim(),
                request.InstanceId.Trim(),
                normalizedOrigin,
                string.IsNullOrWhiteSpace(request.AppVersion) ? null : request.AppVersion.Trim(),
                string.IsNullOrWhiteSpace(clientIp) ? null : clientIp.Trim(),
                ValidatePolicy,
                now);

            if (!activationResult.Success)
            {
                return MapVerificationFailure(activationResult.ErrorCode);
            }

            var lease = _cryptoService.SignLease(new SignedLeaseRequest
            {
                License = activationResult.License,
                AppName = activationResult.AppName,
                InstanceId = activationResult.Activation.InstanceId,
                UtcNow = now
            });

            await _repository.UpdateActivationLeaseExpiryAsync(activationResult.Activation.ActivationId, lease.ExpiresAt);

            return LicenseServiceResult<VerifyLicenseResponse>.Ok(
                new VerifyLicenseResponse
                {
                    Valid = true,
                    LeaseToken = lease.LeaseToken,
                    ExpiresAt = lease.ExpiresAt,
                    LeaseTtlSeconds = lease.LeaseTtlSeconds,
                    GraceSeconds = lease.GraceSeconds,
                    License = new VerifyLicenseInfoDto
                    {
                        LicenseId = activationResult.License.LicenseId,
                        AppId = activationResult.AppName,
                        KeyPrefix = activationResult.License.KeyPrefix,
                        Status = activationResult.License.Status,
                        ExpiresAt = activationResult.License.ExpiresAt,
                        MaxInstances = activationResult.License.MaxInstances,
                        ActiveInstances = activationResult.ActiveInstances,
                        AllowedOrigins = DeserializeOrigins(activationResult.License.AllowedOrigins),
                        Features = ParseJObject(activationResult.License.MetadataJson)
                    }
                });
        }

        public async Task<LicenseServiceResult<bool>> DeactivateByKeyAsync(DeactivateLicenseRequest request)
        {
            if (request == null ||
                string.IsNullOrWhiteSpace(request.ProductKey) ||
                string.IsNullOrWhiteSpace(request.AppId) ||
                string.IsNullOrWhiteSpace(request.InstanceId))
            {
                return LicenseServiceResult<bool>.Fail(
                    StatusCodes.Status400BadRequest,
                    "invalid_request",
                    "productKey, appId, and instanceId are required.");
            }

            var keyHash = _cryptoService.HashProductKey(request.ProductKey);
            var deactivated = await _repository.DeactivateByKeyAsync(
                keyHash,
                request.AppId.Trim(),
                request.InstanceId.Trim(),
                DateTime.UtcNow);

            if (!deactivated)
            {
                return LicenseServiceResult<bool>.Fail(
                    StatusCodes.Status404NotFound,
                    "activation_not_found",
                    "No matching active license instance was found.");
            }

            return LicenseServiceResult<bool>.Ok(true, StatusCodes.Status200OK, "Instance deactivated successfully.");
        }

        public string GetJwksJson()
        {
            return _cryptoService.GetJwksJson();
        }

        internal static (bool Allowed, string ErrorCode) ValidatePolicy(AppLicense license, string origin, DateTime utcNow)
        {
            if (license == null)
            {
                return (false, "invalid_key");
            }

            if (string.Equals(license.Status, "Revoked", StringComparison.OrdinalIgnoreCase))
            {
                return (false, "license_revoked");
            }

            if (string.Equals(license.Status, "Suspended", StringComparison.OrdinalIgnoreCase))
            {
                return (false, "license_suspended");
            }

            if (!string.Equals(license.Status, "Active", StringComparison.OrdinalIgnoreCase))
            {
                return (false, "license_revoked");
            }

            if (license.ExpiresAt.HasValue && license.ExpiresAt.Value.ToUniversalTime() <= utcNow.ToUniversalTime())
            {
                return (false, "license_expired");
            }

            var allowedOrigins = DeserializeOrigins(license.AllowedOrigins);
            if (allowedOrigins.Count > 0)
            {
                var normalizedOrigin = NormalizeOrigin(origin);
                if (string.IsNullOrEmpty(normalizedOrigin) ||
                    !allowedOrigins.Any(a => string.Equals(a, normalizedOrigin, StringComparison.OrdinalIgnoreCase)))
                {
                    return (false, "origin_not_allowed");
                }
            }

            return (true, null);
        }

        internal static string NormalizeOrigin(string rawOrigin)
        {
            if (string.IsNullOrWhiteSpace(rawOrigin))
            {
                return null;
            }

            var trimmed = rawOrigin.Trim();
            if (Uri.TryCreate(trimmed, UriKind.Absolute, out var uri) && !string.IsNullOrEmpty(uri.Host))
            {
                var scheme = uri.Scheme.ToLowerInvariant();
                var host = uri.Host.ToLowerInvariant();
                return uri.IsDefaultPort
                    ? $"{scheme}://{host}"
                    : $"{scheme}://{host}:{uri.Port}";
            }

            return trimmed.TrimEnd('/').ToLowerInvariant();
        }

        internal static List<string> NormalizeOrigins(IEnumerable<string> origins)
        {
            if (origins == null)
            {
                return new List<string>();
            }

            return origins
                .Select(NormalizeOrigin)
                .Where(o => !string.IsNullOrWhiteSpace(o))
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .ToList();
        }

        internal static List<string> DeserializeOrigins(string allowedOriginsJson)
        {
            if (string.IsNullOrWhiteSpace(allowedOriginsJson))
            {
                return new List<string>();
            }

            var raw = JsonConvert.DeserializeObject<List<string>>(allowedOriginsJson);
            return NormalizeOrigins(raw);
        }

        internal static JObject ParseJObject(string json)
        {
            if (string.IsNullOrWhiteSpace(json))
            {
                return null;
            }

            return JObject.Parse(json);
        }

        private static LicenseSummaryDto MapSummary(LicenseSummaryRecord record)
        {
            return new LicenseSummaryDto
            {
                LicenseId = record.LicenseId,
                AppId = record.AppName,
                KeyPrefix = record.KeyPrefix,
                Label = record.Label,
                Status = record.Status,
                ExpiresAt = record.ExpiresAt,
                MaxInstances = record.MaxInstances,
                ActiveInstances = record.ActiveInstances,
                LeaseTtlSeconds = record.LeaseTtlSeconds,
                AllowedOrigins = DeserializeOrigins(record.AllowedOrigins),
                Metadata = ParseJObject(record.MetadataJson),
                CreatedAt = record.CreatedAt,
                RevokedAt = record.RevokedAt,
                RevocationReason = record.RevocationReason,
                LastVerifiedAt = record.LastVerifiedAt
            };
        }

        private static LicenseDetailDto MapDetail(LicenseDetailRecord record)
        {
            return new LicenseDetailDto
            {
                LicenseId = record.LicenseId,
                AppId = record.AppName,
                KeyPrefix = record.KeyPrefix,
                Label = record.Label,
                Status = record.Status,
                ExpiresAt = record.ExpiresAt,
                MaxInstances = record.MaxInstances,
                ActiveInstances = record.ActiveInstances,
                LeaseTtlSeconds = record.LeaseTtlSeconds,
                AllowedOrigins = DeserializeOrigins(record.AllowedOrigins),
                Metadata = ParseJObject(record.MetadataJson),
                CreatedAt = record.CreatedAt,
                RevokedAt = record.RevokedAt,
                RevocationReason = record.RevocationReason,
                LastVerifiedAt = record.LastVerifiedAt,
                Activations = (record.Activations ?? Array.Empty<AppLicenseActivation>())
                    .Select(a => new LicenseActivationDto
                    {
                        ActivationId = a.ActivationId,
                        LicenseId = a.LicenseId,
                        InstanceId = a.InstanceId,
                        Origin = a.Origin,
                        AppVersion = a.AppVersion,
                        Status = a.Status,
                        FirstActivatedAt = a.FirstActivatedAt,
                        LastSeenAt = a.LastSeenAt,
                        LeaseExpiresAt = a.LeaseExpiresAt,
                        ClientIp = a.ClientIp
                    })
                    .ToList()
            };
        }

        private static LicenseServiceResult<VerifyLicenseResponse> MapVerificationFailure(string errorCode)
        {
            return errorCode switch
            {
                "invalid_key" => LicenseServiceResult<VerifyLicenseResponse>.Fail(
                    StatusCodes.Status401Unauthorized,
                    "invalid_key",
                    "The product key is invalid for this application."),
                "license_revoked" => LicenseServiceResult<VerifyLicenseResponse>.Fail(
                    StatusCodes.Status403Forbidden,
                    "license_revoked",
                    "This license has been revoked."),
                "license_suspended" => LicenseServiceResult<VerifyLicenseResponse>.Fail(
                    StatusCodes.Status403Forbidden,
                    "license_suspended",
                    "This license is currently suspended."),
                "license_expired" => LicenseServiceResult<VerifyLicenseResponse>.Fail(
                    StatusCodes.Status403Forbidden,
                    "license_expired",
                    "This license has expired."),
                "origin_not_allowed" => LicenseServiceResult<VerifyLicenseResponse>.Fail(
                    StatusCodes.Status403Forbidden,
                    "origin_not_allowed",
                    "The requesting origin is not authorized for this license."),
                "instance_limit_exceeded" => LicenseServiceResult<VerifyLicenseResponse>.Fail(
                    StatusCodes.Status403Forbidden,
                    "instance_limit_exceeded",
                    "The maximum number of active instances for this license has been reached."),
                _ => LicenseServiceResult<VerifyLicenseResponse>.Fail(
                    StatusCodes.Status403Forbidden,
                    errorCode ?? "license_invalid",
                    "License verification failed.")
            };
        }
    }
}
