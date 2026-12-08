using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using RFE.Auth.Core.Models.App;
using RFE.Auth.Core.Models.License;

namespace RFE.Auth.Core.Interfaces.Repositories
{
    public interface ILicenseRepository
    {
        Task<Application> GetApplicationBySlugOrIdAsync(string appIdOrSlug);
        Task<AppLicense> CreateLicenseAsync(AppLicense license);
        Task<IReadOnlyList<LicenseSummaryRecord>> ListLicensesAsync(string appId = null, string status = null);
        Task<LicenseDetailRecord> GetLicenseByIdAsync(Guid licenseId);
        Task<AppLicense> UpdateLicenseAsync(Guid licenseId, LicenseUpdateFields update);
        Task<bool> RevokeLicenseAsync(Guid licenseId, string status, string reason, DateTime revokedAt);
        Task<bool> ForceDeactivateActivationAsync(Guid licenseId, Guid activationId);
        Task<VerifyActivationResult> VerifyAndUpsertActivationAsync(
            string keyHash,
            string expectedAppName,
            string instanceId,
            string origin,
            string appVersion,
            string clientIp,
            Func<AppLicense, string, DateTime, (bool Allowed, string ErrorCode)> validatePolicy,
            DateTime utcNow);
        Task<bool> DeactivateByKeyAsync(string keyHash, string expectedAppName, string instanceId, DateTime utcNow);
        Task UpdateActivationLeaseExpiryAsync(Guid activationId, DateTime leaseExpiresAt);
    }
}
