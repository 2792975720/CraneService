namespace CraneService
{
    /// <summary>
    /// Worker 是后台入口，负责启动和停止 TcpServer。
    /// </summary>
    public class Worker : BackgroundService
    {
        private readonly ILogger<Worker> _logger;
        private readonly TcpServer _tcpServer;

        public Worker(ILogger<Worker> logger, TcpServer tcpServer)
        {
            _logger = logger;
            _tcpServer = tcpServer;
        }

        protected override async Task ExecuteAsync(CancellationToken stoppingToken)
        {
            _logger.LogInformation("Worker starting...");

            // 启动 TCP 服务器
            await _tcpServer.StartAsync(stoppingToken);

            _logger.LogInformation("TcpServer started, worker is now waiting for stop signal.");

            try
            {
                await Task.Delay(Timeout.Infinite, stoppingToken);
            }
            catch (TaskCanceledException)
            {
                // 正常停止
            }

            _logger.LogInformation("Worker stopping, stopping TcpServer...");

            await _tcpServer.StopAsync();

            _logger.LogInformation("Worker stopped.");
        }
    }
}
