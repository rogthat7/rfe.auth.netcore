using System;
using System.Collections.Generic;
using Newtonsoft.Json.Linq;

namespace RFE.Auth.Core.Models.License
{
    public class SubmitLicenseRequestDto
    {
        public string AppId { get; set; }
        public string RequesterName { get; set; }
        public string RequesterEmail { get; set; }
        public string Organization { get; set; }
        public string InstanceId { get; set; }
        public string Origin { get; set; }
        public int RequestedMaxInstances { get; set; } = 1;
        public string UseCaseNotes { get; set; }
        public string CompanyWebsite { get; set; }
    }

    public class SubmitLicenseRequestResponse
    {
        public Guid RequestId { get; set; }
        public string AppId { get; set; }
        public string Status { get; set; }
        public string TrackingCode { get; set; }
        public DateTime CreatedAt { get; set; }
    }

    public class LicenseRequestStatusDto
    {
        public Guid RequestId { get; set; }
        public string AppId { get; set; }
        public string Organization { get; set; }
        public int RequestedMaxInstances { get; set; }
        public string Status { get; set; }
        public DateTime CreatedAt { get; set; }
        public DateTime? ReviewedAt { get; set; }
        public string ReviewNotes { get; set; }
        public string IssuedKeyPrefix { get; set; }
    }

    public class LicenseRequestSummaryDto
    {
        public Guid RequestId { get; set; }
        public string AppId { get; set; }
        public string AppDisplayName { get; set; }
        public string RequesterName { get; set; }
        public string RequesterEmail { get; set; }
        public string Organization { get; set; }
        public string InstanceId { get; set; }
        public string Origin { get; set; }
        public int RequestedMaxInstances { get; set; }
        public string UseCaseNotes { get; set; }
        public string Status { get; set; }
        public Guid? ReviewedByUserId { get; set; }
        public DateTime? ReviewedAt { get; set; }
        public string ReviewNotes { get; set; }
        public Guid? IssuedLicenseId { get; set; }
        public string IssuedKeyPrefix { get; set; }
        public DateTime CreatedAt { get; set; }
    }

    public class ApproveLicenseRequestDto
    {
        public string Label { get; set; }
        public int? MaxInstances { get; set; }
        public DateTime? ExpiresAt { get; set; }
        public int? LeaseTtlSeconds { get; set; }
        public List<string> AllowedOrigins { get; set; }
        public JObject Metadata { get; set; }
        public string ReviewNotes { get; set; }
        public bool SendEmail { get; set; } = true;
    }

    public class ApproveLicenseRequestResponse
    {
        public Guid RequestId { get; set; }
        public string Status { get; set; }
        public DateTime ReviewedAt { get; set; }
        public bool EmailSent { get; set; }
        public IssueLicenseResponse License { get; set; }
    }

    public class RejectLicenseRequestDto
    {
        public string Reason { get; set; }
        public bool SendEmail { get; set; } = true;
    }

    public class RejectLicenseRequestResponse
    {
        public Guid RequestId { get; set; }
        public string Status { get; set; }
        public DateTime ReviewedAt { get; set; }
        public string ReviewNotes { get; set; }
        public bool EmailSent { get; set; }
    }
}
