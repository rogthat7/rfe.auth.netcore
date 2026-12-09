using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using RFE.Auth.Core.Models.App;
using RFE.Auth.Core.Models.License;

namespace RFE.Auth.Core.Interfaces.Repositories
{
    public interface ILicenseRequestRepository
    {
        Task<Application> GetApplicationBySlugOrIdAsync(string appIdOrSlug);
        Task<CreateLicenseRequestResult> CreateRequestAsync(AppLicenseRequest request, int maxPendingPerEmail = 5);
        Task<LicenseRequestRecord> GetRequestByIdAsync(Guid requestId);
        Task<IReadOnlyList<LicenseRequestRecord>> ListRequestsAsync(string status = null, string appId = null);
        Task<ApproveLicenseRequestRepoResult> ApproveRequestAsync(
            Guid requestId,
            Func<LicenseRequestRecord, AppLicense> buildLicense,
            Guid? reviewedByUserId,
            string reviewNotes,
            DateTime utcNow);
        Task<RejectLicenseRequestRepoResult> RejectRequestAsync(
            Guid requestId,
            Guid? reviewedByUserId,
            string reviewNotes,
            DateTime utcNow);
    }
}
