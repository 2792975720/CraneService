namespace CraneService
{
    public sealed class TlsOptions
    {
        public bool Enabled { get; set; } = false;

        /// <summary>
        /// PFX 证书路径。
        /// </summary>
        public string CertificatePath { get; set; } = string.Empty;

        /// <summary>
        /// PFX 密码（可为空）。
        /// </summary>
        public string? CertificatePassword { get; set; }
    }
}

