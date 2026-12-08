using System;
using System.Collections.Generic;
using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;
using Microsoft.EntityFrameworkCore;
using Newtonsoft.Json;
using RFE.Auth.Core.Models.App;

namespace RFE.Auth.Core.Models.License
{
    [Table("AppLicenses", Schema = "AUTH")]
    [Index(nameof(KeyHash), IsUnique = true)]
    [Index(nameof(AppId))]
    [Index(nameof(KeyPrefix))]
    [Index(nameof(Status))]
    public class AppLicense
    {
        [Key]
        public Guid LicenseId { get; set; }

        [Required]
        public Guid AppId { get; set; }

        [Required]
        [MaxLength(32)]
        public string KeyPrefix { get; set; }

        [Required]
        [MaxLength(128)]
        public string KeyHash { get; set; }

        [MaxLength(200)]
        public string Label { get; set; }

        [Required]
        [MaxLength(32)]
        public string Status { get; set; } = "Active";

        public DateTime? ExpiresAt { get; set; }

        [Required]
        public int MaxInstances { get; set; } = 1;

        public int? LeaseTtlSeconds { get; set; }

        public string AllowedOrigins { get; set; }

        public string MetadataJson { get; set; }

        [Required]
        public DateTime CreatedAt { get; set; } = DateTime.UtcNow;

        public Guid? CreatedByUserId { get; set; }

        public DateTime? RevokedAt { get; set; }

        [MaxLength(500)]
        public string RevocationReason { get; set; }

        public DateTime? LastVerifiedAt { get; set; }

        [JsonIgnore]
        [ForeignKey(nameof(AppId))]
        public Application Application { get; set; }

        [JsonIgnore]
        public ICollection<AppLicenseActivation> Activations { get; set; }
    }
}
