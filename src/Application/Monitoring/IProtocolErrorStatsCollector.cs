
namespace CraneService.Application.Monitoring
{
    public interface IProtocolErrorStatsCollector
    {
        void Increment(string errorCode, string? deviceId, string? remoteEndPoint);

        Task FlushAsync(CancellationToken cancellationToken = default);
    }
}

