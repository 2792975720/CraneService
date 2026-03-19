using Microsoft.Extensions.Options;

namespace CraneService.Services
{
    public sealed class OutboxDispatchService : BackgroundService
    {
        private readonly ILogger<OutboxDispatchService> _logger;
        private readonly IOutboxDispatcher _dispatcher;
        private readonly DatabaseOptions _databaseOptions;

        public OutboxDispatchService(
            ILogger<OutboxDispatchService> logger,
            IOutboxDispatcher dispatcher,
            IOptions<DatabaseOptions> databaseOptions)
        {
            _logger = logger;
            _dispatcher = dispatcher;
            _databaseOptions = databaseOptions.Value;
        }

        protected override async Task ExecuteAsync(CancellationToken stoppingToken)
        {
            if (!_databaseOptions.Enabled || !_databaseOptions.OutboxEnabled)
            {
                return;
            }

            var intervalMs = Math.Clamp(_databaseOptions.OutboxDispatchIntervalMs, 100, 10_000);
            while (!stoppingToken.IsCancellationRequested)
            {
                try
                {
                    await _dispatcher.DispatchPendingEventsAsync(stoppingToken);
                }
                catch (Exception ex)
                {
                    _logger.LogError(ex, "Outbox dispatch tick failed.");
                }

                try
                {
                    await Task.Delay(intervalMs, stoppingToken);
                }
                catch (TaskCanceledException)
                {
                    break;
                }
            }
        }
    }
}
