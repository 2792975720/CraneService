using System.Globalization;
using Microsoft.Extensions.Options;

namespace CraneService.Services
{
    /// <summary>
    /// 简单的保留期清理服务：删除超过 RetentionDays 的日目录（默认保留 30 天）。
    /// </summary>
    public sealed class RetentionCleanupService : BackgroundService
    {
        private readonly ILogger<RetentionCleanupService> _logger;
        private readonly StorageOptions _options;

        public RetentionCleanupService(ILogger<RetentionCleanupService> logger, IOptions<StorageOptions> options)
        {
            _logger = logger;
            _options = options.Value;
        }

        protected override async Task ExecuteAsync(CancellationToken stoppingToken)
        {
            // 启动后先清理一次，之后每 6 小时清理一次。
            while (!stoppingToken.IsCancellationRequested)
            {
                try
                {
                    Cleanup();
                }
                catch (Exception ex)
                {
                    _logger.LogError(ex, "Retention cleanup failed.");
                }

                try
                {
                    await Task.Delay(TimeSpan.FromHours(6), stoppingToken);
                }
                catch (TaskCanceledException)
                {
                    break;
                }
            }
        }

        private void Cleanup()
        {
            if (_options.RetentionDays <= 0)
            {
                return;
            }

            var basePath = _options.BasePath;
            if (string.IsNullOrWhiteSpace(basePath) || !Directory.Exists(basePath))
            {
                return;
            }

            var cutoff = DateTime.UtcNow.Date.AddDays(-_options.RetentionDays);

            foreach (var dir in Directory.GetDirectories(basePath))
            {
                var name = Path.GetFileName(dir);
                // 目录格式 yyyyMMdd
                if (DateTime.TryParseExact(name, "yyyyMMdd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var day))
                {
                    if (day < cutoff)
                    {
                        try
                        {
                            Directory.Delete(dir, recursive: true);
                            _logger.LogInformation("Deleted expired data directory: {Dir}", dir);
                        }
                        catch (Exception ex)
                        {
                            _logger.LogWarning(ex, "Failed to delete expired data directory: {Dir}", dir);
                        }
                    }
                }
            }
        }
    }
}
