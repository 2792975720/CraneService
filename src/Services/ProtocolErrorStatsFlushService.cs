using CraneService.Application.Monitoring;
using Microsoft.Extensions.Options;

namespace CraneService.Services
{
    public sealed class ProtocolErrorStatsFlushService : BackgroundService
    {
        private readonly ILogger<ProtocolErrorStatsFlushService> _logger;
        private readonly IProtocolErrorStatsCollector _collector;
        private readonly ProtocolOptions _options;

        public ProtocolErrorStatsFlushService(
            ILogger<ProtocolErrorStatsFlushService> logger,
            IProtocolErrorStatsCollector collector,
            IOptions<ProtocolOptions> options)
        {
            _logger = logger;
            _collector = collector;
            _options = options.Value;
        }

        protected override async Task ExecuteAsync(CancellationToken stoppingToken)
        {
            while (!stoppingToken.IsCancellationRequested)
            {
                var seconds = _options.ErrorStatsFlushSeconds;
                if (seconds <= 0)
                {
                    await Task.Delay(TimeSpan.FromSeconds(5), stoppingToken);
                    continue;
                }

                try
                {
                    await Task.Delay(TimeSpan.FromSeconds(seconds), stoppingToken);
                }
                catch (TaskCanceledException)
                {
                    break;
                }

                try
                {
                    await _collector.FlushAsync(stoppingToken);
                }
                catch (Exception ex)
                {
                    _logger.LogError(ex, "Protocol error stats flush failed.");
                }
            }
        }
    }
}

