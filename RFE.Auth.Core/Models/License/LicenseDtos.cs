using System;
using System.Collections.Generic;
using Newtonsoft.Json.Linq;

namespace RFE.Auth.Core.Models.License
{
    public class IssueLicenseRequest
    {
        public string AppId { get; set; }
        public string Label { get; set; }
        public DateTime? ExpiresAt { get; set; }
        public int MaxInstances { get; set; } = 1;
        public int? LeaseTtlSeconds { get; set; }
        public List<string> AllowedOrigins { get; set; }
        public JObject Metadata { get; set; }
    }

    public class VerifyLicenseRequest
    {
        public string ProductKey { get; set; }
        public string AppId { get; set; }
        public string InstanceId { get; set; }
        public string Origin { get; set; }
        public string AppVersion { get; set; }
    }

    public class UpdateLicenseRequest
    {
        public string Label { get; set; }
        public DateTime? ExpiresAt { get; set; }
        public bool ClearExpiresAt { get; set; }
        public int? MaxInstances { get; set; }
        public int? LeaseTtlSeconds { get; set; }
        public bool ClearLeaseTtl { get; set; }
        public List<string> AllowedOrigins { get; set; }
        public JObject Metadata { get; set; }
        public string Status { get; set; }
    }

    public class RevokeLicenseRequest
    {
        public string Reason { get; set; }
        public string Status { get; set; } = "Revoked";
    }

    public class DeactivateLicenseRequest
    {
        public string ProductKey { get; set; }
        public string AppId { get; set; }
        public string InstanceId { get; set; }
    }

    public class IssueLicenseResponse
    {
        public Guid LicenseId { get; set; }
        public string AppId { get; set; }
        public string ProductKey { get; set; }
        public string KeyPrefix { get; set; }
        public string Label { get; set; }
        public string Status { get; set; }
        public int MaxInstances { get; set; }
        public int? LeaseTtlSeconds { get; set; }
        public DateTime? ExpiresAt { get; set; }
        public List<string> AllowedOrigins { get; set; } = new List<string>();
        public JObject Metadata { get; set; }
        public DateTime CreatedAt { get; set; }
    }

    public class LicenseSummaryDto
    {
        public Guid LicenseId { get; set; }
        public string AppId { get; set; }
        public string KeyPrefix { get; set; }
        public string Label { get; set; }
        public string Status { get; set; }
        public DateTime? ExpiresAt { get; set; }
        public int MaxInstances { get; set; }
        public int ActiveInstances { get; set; }
        public int? LeaseTtlSeconds { get; set; }
        public List<string> AllowedOrigins { get; set; } = new List<string>();
        public JObject Metadata { get; set; }
        public DateTime CreatedAt { get; set; }
        public DateTime? RevokedAt { get; set; }
        public string RevocationReason { get; set; }
        public DateTime? LastVerifiedAt { get; set; }
    }

    public class LicenseDetailDto : LicenseSummaryDto
    {
        public IReadOnlyList<LicenseActivationDto> Activations { get; set; } = Array.Empty<LicenseActivationDto>();
    }

    public class LicenseActivationDto
    {
        public Guid ActivationId { get; set; }
        public Guid LicenseId { get; set; }
        public string InstanceId { get; set; }
        public string Origin { get; set; }
        public string AppVersion { get; set; }
        public string Status { get; set; }
        public DateTime FirstActivatedAt { get; set; }
        public DateTime LastSeenAt { get; set; }
        public DateTime? LeaseExpiresAt { get; set; }
        public string ClientIp { get; set; }
    }

    public class VerifyLicenseResponse
    {
        public bool Valid { get; set; }
        public string LeaseToken { get; set; }
        public DateTime ExpiresAt { get; set; }
        public int LeaseTtlSeconds { get; set; }
        public int GraceSeconds { get; set; }
        public VerifyLicenseInfoDto License { get; set; }
    }

    public class VerifyLicenseInfoDto
    {
        public Guid LicenseId { get; set; }
        public string AppId { get; set; }
        public string KeyPrefix { get; set; }
        public string Status { get; set; }
        public DateTime? ExpiresAt { get; set; }
        public int MaxInstances { get; set; }
        public int ActiveInstances { get; set; }
        public List<string> AllowedOrigins { get; set; } = new List<string>();
        public JObject Features { get; set; }
    }

    public class LicenseServiceResult<T>
    {
        public bool Success { get; set; }
        public int StatusCode { get; set; }
        public string ErrorCode { get; set; }
        public string Message { get; set; }
        public T Data { get; set; }

        public static LicenseServiceResult<T> Ok(T data, int statusCode = 200, string message = null) =>
            new LicenseServiceResult<T>
            {
                Success = true,
                StatusCode = statusCode,
                Message = message,
                Data = data
            };

        public static LicenseServiceResult<T> Fail(int statusCode, string errorCode, string message) =>
            new LicenseServiceResult<T>
            {
                Success = false,
                StatusCode = statusCode,
                ErrorCode = errorCode,
                Message = message
            };
    }
}
