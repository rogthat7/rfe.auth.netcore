using System;
using System.Collections.Generic;

namespace RFE.Auth.Core.Models.License
{
    public class SignedLeaseRequest
    {
        public AppLicense License { get; set; }
        public string AppName { get; set; }
        public string InstanceId { get; set; }
        public DateTime? UtcNow { get; set; }
    }

    public class SignedLeaseResult
    {
        public string LeaseToken { get; set; }
        public DateTime ExpiresAt { get; set; }
        public int LeaseTtlSeconds { get; set; }
        public int GraceSeconds { get; set; }
        public string KeyId { get; set; }
    }

    public class VerifyActivationResult
    {
        public bool Success { get; set; }
        public string ErrorCode { get; set; }
        public AppLicense License { get; set; }
        public string AppName { get; set; }
        public AppLicenseActivation Activation { get; set; }
        public int ActiveInstances { get; set; }
    }

    public class LicenseSummaryRecord
    {
        public Guid LicenseId { get; set; }
        public Guid AppId { get; set; }
        public string AppName { get; set; }
        public string KeyPrefix { get; set; }
        public string Label { get; set; }
        public string Status { get; set; }
        public DateTime? ExpiresAt { get; set; }
        public int MaxInstances { get; set; }
        public int ActiveInstances { get; set; }
        public int? LeaseTtlSeconds { get; set; }
        public string AllowedOrigins { get; set; }
        public string MetadataJson { get; set; }
        public DateTime CreatedAt { get; set; }
        public Guid? CreatedByUserId { get; set; }
        public DateTime? RevokedAt { get; set; }
        public string RevocationReason { get; set; }
        public DateTime? LastVerifiedAt { get; set; }
    }

    public class LicenseDetailRecord : LicenseSummaryRecord
    {
        public IReadOnlyList<AppLicenseActivation> Activations { get; set; } = Array.Empty<AppLicenseActivation>();
    }

    public class LicenseUpdateFields
    {
        public bool UpdateLabel { get; set; }
        public string Label { get; set; }

        public bool UpdateExpiresAt { get; set; }
        public DateTime? ExpiresAt { get; set; }

        public int? MaxInstances { get; set; }

        public bool UpdateLeaseTtlSeconds { get; set; }
        public int? LeaseTtlSeconds { get; set; }

        public bool UpdateAllowedOrigins { get; set; }
        public string AllowedOrigins { get; set; }

        public bool UpdateMetadataJson { get; set; }
        public string MetadataJson { get; set; }

        public string Status { get; set; }
    }
}
