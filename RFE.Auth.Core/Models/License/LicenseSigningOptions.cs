namespace RFE.Auth.Core.Models.License
{
    public class LicenseSigningOptions
    {
        public string PrivateKeyPem { get; set; }
        public string PrivateKeyBase64 { get; set; }
        public string KeyId { get; set; }
        public string PreviousPublicKeys { get; set; }
        public string Issuer { get; set; }
        public string KeyPepper { get; set; }
        public int DefaultLeaseTtlSeconds { get; set; } = 86400;
        public int DefaultGraceSeconds { get; set; } = 259200;
        public string DevKeyFilePath { get; set; }
    }
}
