using RFE.Auth.Core.Models.License;

namespace RFE.Auth.Core.Interfaces.Services
{
    public interface ILicenseCryptoService
    {
        string CurrentKeyId { get; }
        string GenerateProductKey();
        string ExtractKeyPrefix(string productKey);
        string HashProductKey(string productKey);
        SignedLeaseResult SignLease(SignedLeaseRequest request);
        string GetJwksJson();
    }
}
