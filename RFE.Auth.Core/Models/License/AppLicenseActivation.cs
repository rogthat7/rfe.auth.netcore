using System;
using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;
using Microsoft.EntityFrameworkCore;
using Newtonsoft.Json;

namespace RFE.Auth.Core.Models.License
{
    [Table("AppLicenseActivations", Schema = "AUTH")]
    [Index(nameof(LicenseId), nameof(InstanceId), IsUnique = true)]
    [Index(nameof(LicenseId))]
    [Index(nameof(Status))]
    public class AppLicenseActivation
    {
        [Key]
        public Guid ActivationId { get; set; }

        [Required]
        public Guid LicenseId { get; set; }

        [Required]
        [MaxLength(128)]
        public string InstanceId { get; set; }

        [MaxLength(512)]
        public string Origin { get; set; }

        [MaxLength(64)]
        public string AppVersion { get; set; }

        [Required]
        [MaxLength(32)]
        public string Status { get; set; } = "Active";

        [Required]
        public DateTime FirstActivatedAt { get; set; } = DateTime.UtcNow;

        [Required]
        public DateTime LastSeenAt { get; set; } = DateTime.UtcNow;

        public DateTime? LeaseExpiresAt { get; set; }

        [MaxLength(64)]
        public string ClientIp { get; set; }

        [JsonIgnore]
        [ForeignKey(nameof(LicenseId))]
        public AppLicense License { get; set; }
    }
}
