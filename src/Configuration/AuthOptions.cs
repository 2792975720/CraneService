namespace CraneService
{
    public sealed class AuthOptions
    {
        /// <summary>
        /// 是否启用设备接入鉴权。
        /// </summary>
        public bool Enabled { get; set; } = false;

        /// <summary>
        /// 是否要求 HELLO 必须带签名（HMAC）。
        /// </summary>
        public bool RequireSignedHello { get; set; } = false;

        /// <summary>
        /// 设备白名单与共享密钥（HMAC key）。
        /// Key: deviceId, Value: sharedSecret
        /// </summary>
        public Dictionary<string, string> DeviceSecrets { get; set; } = new();

        /// <summary>
        /// 设备密钥版本列表（用于平滑轮换）。
        /// Key: deviceId, Value: 可并存的多版本密钥。
        /// </summary>
        public Dictionary<string, List<DeviceSecretVersion>> DeviceSecretVersions { get; set; } = new();

        /// <summary>
        /// 从数据库刷新设备密钥缓存的间隔秒数。
        /// </summary>
        public int DatabaseRefreshSeconds { get; set; } = 15;

        /// <summary>
        /// DeviceSecretHistory.SecretValue 的 AES 密钥（Base64 或 16/24/32 字节明文）。
        /// </summary>
        public string SecretValueEncryptionKey { get; set; } = string.Empty;
    }

    public sealed class DeviceSecretVersion
    {
        /// <summary>
        /// 密钥版本标识（如 v1 / v2）。
        /// </summary>
        public string Version { get; set; } = string.Empty;

        /// <summary>
        /// 设备共享密钥明文（用于 HMAC）。
        /// </summary>
        public string Secret { get; set; } = string.Empty;

        /// <summary>
        /// 生效起始时间（UTC，ISO8601）。为空表示立即生效。
        /// </summary>
        public string? ValidFromUtc { get; set; }

        /// <summary>
        /// 生效截止时间（UTC，ISO8601）。为空表示长期有效。
        /// </summary>
        public string? ValidToUtc { get; set; }
    }
}

