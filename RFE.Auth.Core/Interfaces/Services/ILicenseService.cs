using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using RFE.Auth.Core.Models.License;

namespace RFE.Auth.Core.Interfaces.Services
{
    public interface ILicenseService
    {
        Task<LicenseServiceResult<IssueLicenseResponse>> IssueLicenseAsync(IssueLicenseRequest request, Guid? createdByUserId);
        Task<LicenseServiceResult<IReadOnlyList<LicenseSummaryDto>>> ListLicensesAsync(string appId = null, string status = null);
        Task<LicenseServiceResult<LicenseDetailDto>> GetLicenseByIdAsync(Guid licenseId);
        Task<LicenseServiceResult<LicenseSummaryDto>> UpdateLicenseAsync(Guid licenseId, UpdateLicenseRequest request);
        Task<LicenseServiceResult<bool>> RevokeLicenseAsync(Guid licenseId, RevokeLicenseRequest request);
        Task<LicenseServiceResult<bool>> ForceDeactivateActivationAsync(Guid licenseId, Guid activationId);
        Task<LicenseServiceResult<VerifyLicenseResponse>> VerifyLicenseAsync(VerifyLicenseRequest request, string clientIp);
        Task<LicenseServiceResult<bool>> DeactivateByKeyAsync(DeactivateLicenseRequest request);
        string GetJwksJson();
    }
}
