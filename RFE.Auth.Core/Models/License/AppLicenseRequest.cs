using System;
using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;
using Microsoft.EntityFrameworkCore;
using Newtonsoft.Json;
using RFE.Auth.Core.Models.App;

namespace RFE.Auth.Core.Models.License
{
    [Table("AppLicenseRequests", Schema = "AUTH")]
    [Index(nameof(AppId))]
    [Index(nameof(Status))]
    [Index(nameof(RequesterEmail))]
    [Index(nameof(CreatedAt))]
    [Index(nameof(IssuedLicenseId))]
    public class AppLicenseRequest
    {
        [Key]
        public Guid RequestId { get; set; }

        [Required]
        public Guid AppId { get; set; }

        [Required]
        [MaxLength(150)]
        public string RequesterName { get; set; }

        [Required]
        [MaxLength(256)]
        public string RequesterEmail { get; set; }

        [MaxLength(200)]
        public string Organization { get; set; }

        [MaxLength(128)]
        public string InstanceId { get; set; }

        [MaxLength(512)]
        public string Origin { get; set; }

        [Required]
        public int RequestedMaxInstances { get; set; } = 1;

        [MaxLength(2000)]
        public string UseCaseNotes { get; set; }

        [Required]
        [MaxLength(128)]
        public string TrackingCodeHash { get; set; }

        [Required]
        [MaxLength(32)]
        public string Status { get; set; } = "Pending";

        public Guid? ReviewedByUserId { get; set; }

        public DateTime? ReviewedAt { get; set; }

        [MaxLength(1000)]
        public string ReviewNotes { get; set; }

        public Guid? IssuedLicenseId { get; set; }

        [Required]
        public DateTime CreatedAt { get; set; } = DateTime.UtcNow;

        [JsonIgnore]
        [ForeignKey(nameof(AppId))]
        public Application Application { get; set; }

        [JsonIgnore]
        [ForeignKey(nameof(IssuedLicenseId))]
        public AppLicense IssuedLicense { get; set; }
    }
}
