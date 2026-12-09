using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using RFE.Auth.Core.Models.License;

namespace RFE.Auth.Core.Interfaces.Services
{
    public interface ILicenseRequestService
    {
        Task<LicenseServiceResult<SubmitLicenseRequestResponse>> SubmitRequestAsync(SubmitLicenseRequestDto request);
        Task<LicenseServiceResult<LicenseRequestStatusDto>> GetStatusAsync(Guid requestId, string email, string trackingCode);
        Task<LicenseServiceResult<IReadOnlyList<LicenseRequestSummaryDto>>> ListRequestsAsync(string status = null, string appId = null);
        Task<LicenseServiceResult<ApproveLicenseRequestResponse>> ApproveRequestAsync(Guid requestId, ApproveLicenseRequestDto request, Guid? reviewedByUserId);
        Task<LicenseServiceResult<RejectLicenseRequestResponse>> RejectRequestAsync(Guid requestId, RejectLicenseRequestDto request, Guid? reviewedByUserId);
    }
}
