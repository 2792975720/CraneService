using System.Collections.Concurrent;
using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.Options;

namespace CraneService.Services
{
    public sealed class DeviceSecretProvider : BackgroundService, IDeviceSecretProvider
    {
        private readonly ILogger<DeviceSecretProvider> _logger;
        private readonly DatabaseOptions _databaseOptions;
        private readonly AuthOptions _authOptions;
        private readonly ConcurrentDictionary<string, List<DbSecretRow>> _dbSecrets = new(StringComparer.Ordinal);

        public DeviceSecretProvider(
            ILogger<DeviceSecretProvider> logger,
            IOptions<DatabaseOptions> databaseOptions,
            IOptions<AuthOptions> authOptions)
        {
            _logger = logger;
            _databaseOptions = databaseOptions.Value;
            _authOptions = authOptions.Value;
        }

        public IReadOnlyList<string> GetActiveSecrets(string deviceId, DateTimeOffset nowUtc)
        {
            var secrets = new List<string>();

            if (_dbSecrets.TryGetValue(deviceId, out var rows))
            {
                foreach (var row in rows)
                {
                    if (string.IsNullOrWhiteSpace(row.SecretValue))
                    {
                        continue;
                    }

                    if (row.ValidFromUtc.HasValue && nowUtc < row.ValidFromUtc.Value)
                    {
                        continue;
                    }

                    if (row.ValidToUtc.HasValue && nowUtc >= row.ValidToUtc.Value)
                    {
                        continue;
                    }

                    secrets.Add(row.SecretValue);
                }
            }

            // DB 优先，若 DB 无可用密钥再回退 appsettings。
            if (secrets.Count == 0)
            {
                if (_authOptions.DeviceSecrets.TryGetValue(deviceId, out var legacySecret) &&
                    !string.IsNullOrWhiteSpace(legacySecret))
                {
                    secrets.Add(legacySecret);
                }

                if (_authOptions.DeviceSecretVersions.TryGetValue(deviceId, out var versions))
                {
                    foreach (var version in versions)
                    {
                        if (string.IsNullOrWhiteSpace(version.Secret))
                        {
                            continue;
                        }

                        if (TryParseUtc(version.ValidFromUtc, out var from) && nowUtc < from)
                        {
                            continue;
                        }

                        if (TryParseUtc(version.ValidToUtc, out var to) && nowUtc >= to)
                        {
                            continue;
                        }

                        secrets.Add(version.Secret);
                    }
                }
            }

            return secrets.Distinct(StringComparer.Ordinal).ToList();
        }

        protected override async Task ExecuteAsync(CancellationToken stoppingToken)
        {
            if (!_databaseOptions.Enabled)
            {
                return;
            }

            await RefreshFromDatabaseAsync(stoppingToken);

            var intervalSeconds = Math.Clamp(_authOptions.DatabaseRefreshSeconds, 5, 3600);
            using var timer = new PeriodicTimer(TimeSpan.FromSeconds(intervalSeconds));
            while (!stoppingToken.IsCancellationRequested && await timer.WaitForNextTickAsync(stoppingToken))
            {
                await RefreshFromDatabaseAsync(stoppingToken);
            }
        }

        private async Task RefreshFromDatabaseAsync(CancellationToken ct)
        {
            try
            {
                await using var db = new SqliteConnection(_databaseOptions.ConnectionString);
                await db.OpenAsync(ct);

                if (!await TableExistsAsync(db, "DeviceSecretHistory", ct))
                {
                    return;
                }

                await using var cmd = db.CreateCommand();
                cmd.CommandText = @"
SELECT DeviceId, SecretValue, ValidFromUtc, ValidToUtc, Status
FROM DeviceSecretHistory
WHERE Status = 'active';";

                var map = new Dictionary<string, List<DbSecretRow>>(StringComparer.Ordinal);
                await using var reader = await cmd.ExecuteReaderAsync(ct);
                while (await reader.ReadAsync(ct))
                {
                    var deviceId = reader.GetString(0);
                    var secretValueRaw = reader.IsDBNull(1) ? null : reader.GetString(1);
                    var secretValue = DecryptSecretValue(secretValueRaw);
                    if (string.IsNullOrWhiteSpace(deviceId) || string.IsNullOrWhiteSpace(secretValue))
                    {
                        continue;
                    }

                    DateTimeOffset? from = null;
                    DateTimeOffset? to = null;
                    if (!reader.IsDBNull(2) && DateTimeOffset.TryParse(reader.GetString(2), out var parsedFrom))
                    {
                        from = parsedFrom;
                    }
                    if (!reader.IsDBNull(3) && DateTimeOffset.TryParse(reader.GetString(3), out var parsedTo))
                    {
                        to = parsedTo;
                    }

                    if (!map.TryGetValue(deviceId, out var list))
                    {
                        list = new List<DbSecretRow>();
                        map[deviceId] = list;
                    }

                    list.Add(new DbSecretRow(secretValue, from, to));
                }

                _dbSecrets.Clear();
                foreach (var kv in map)
                {
                    _dbSecrets[kv.Key] = kv.Value;
                }
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "Refresh device secrets from database failed.");
            }
        }

        private static async Task<bool> TableExistsAsync(SqliteConnection db, string tableName, CancellationToken ct)
        {
            await using var cmd = db.CreateCommand();
            cmd.CommandText = "SELECT COUNT(*) FROM sqlite_master WHERE type = 'table' AND name = $name;";
            cmd.Parameters.AddWithValue("$name", tableName);
            var scalar = await cmd.ExecuteScalarAsync(ct);
            return Convert.ToInt32(scalar ?? 0, CultureInfo.InvariantCulture) > 0;
        }

        private static bool TryParseUtc(string? value, out DateTimeOffset result)
        {
            if (string.IsNullOrWhiteSpace(value))
            {
                result = default;
                return false;
            }

            return DateTimeOffset.TryParse(
                value,
                System.Globalization.CultureInfo.InvariantCulture,
                System.Globalization.DateTimeStyles.AssumeUniversal | System.Globalization.DateTimeStyles.AdjustToUniversal,
                out result);
        }

        private string? DecryptSecretValue(string? rawValue)
        {
            if (string.IsNullOrWhiteSpace(rawValue))
            {
                return null;
            }

            const string prefix = "enc:v1:";
            if (!rawValue.StartsWith(prefix, StringComparison.Ordinal))
            {
                // 兼容历史明文
                return rawValue;
            }

            var key = ParseAesKey(_authOptions.SecretValueEncryptionKey);
            if (key is null)
            {
                _logger.LogWarning("SecretValue is encrypted but Auth:SecretValueEncryptionKey is missing/invalid.");
                return null;
            }

            try
            {
                var payload = Convert.FromBase64String(rawValue[prefix.Length..]);
                if (payload.Length < 17)
                {
                    return null;
                }

                var iv = payload[..16];
                var cipher = payload[16..];
                using var aes = Aes.Create();
                aes.Key = key;
                aes.IV = iv;
                aes.Mode = CipherMode.CBC;
                aes.Padding = PaddingMode.PKCS7;

                using var decryptor = aes.CreateDecryptor();
                var plainBytes = decryptor.TransformFinalBlock(cipher, 0, cipher.Length);
                return Encoding.UTF8.GetString(plainBytes);
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "Decrypt DeviceSecretHistory.SecretValue failed.");
                return null;
            }
        }

        private static byte[]? ParseAesKey(string? keyValue)
        {
            if (string.IsNullOrWhiteSpace(keyValue))
            {
                return null;
            }

            try
            {
                var bytes = Convert.FromBase64String(keyValue);
                if (bytes.Length is 16 or 24 or 32)
                {
                    return bytes;
                }
            }
            catch
            {
                // ignore and fallback to UTF8 bytes
            }

            var utf8 = Encoding.UTF8.GetBytes(keyValue);
            return utf8.Length is 16 or 24 or 32 ? utf8 : null;
        }

        private sealed record DbSecretRow(string SecretValue, DateTimeOffset? ValidFromUtc, DateTimeOffset? ValidToUtc);
    }
}
