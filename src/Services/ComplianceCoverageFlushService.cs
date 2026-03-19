using CraneService.Application.Monitoring;
using Microsoft.Extensions.Options;

namespace CraneService.Services
{
    public sealed class ComplianceCoverageFlushService : BackgroundService
    {
        private readonly ILogger<ComplianceCoverageFlushService> _logger;
        private readonly IComplianceService _service;
        private readonly ComplianceOptions _options;

        public ComplianceCoverageFlushService(
            ILogger<ComplianceCoverageFlushService> logger,
            IComplianceService service,
            IOptions<ComplianceOptions> options)
        {
            _logger = logger;
            _service = service;
            _options = options.Value;
        }

        protected override async Task ExecuteAsync(CancellationToken stoppingToken)
        {
            while (!stoppingToken.IsCancellationRequested)
            {
                var seconds = _options.CoverageFlushSeconds;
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
                    await _service.FlushCoverageAsync(stoppingToken);
                }
                catch (Exception ex)
                {
                    _logger.LogError(ex, "Compliance coverage flush failed.");
                }
            }
        }
    }
}

