using System.Collections.Concurrent;
using System.Text.Json;
using CraneService.Application.Storage;

namespace CraneService.Application.Monitoring
{
    public sealed class ProtocolErrorStatsCollector : IProtocolErrorStatsCollector
    {
        private readonly IDataStore _dataStore;
        private readonly ProtocolOptions _options;

        private readonly ConcurrentDictionary<string, Counter> _counters = new();

        public ProtocolErrorStatsCollector(IDataStore dataStore, Microsoft.Extensions.Options.IOptions<ProtocolOptions> options)
        {
            _dataStore = dataStore;
            _options = options.Value;
        }

        public void Increment(string errorCode, string? deviceId, string? remoteEndPoint)
        {
            if (_options.ErrorStatsFlushSeconds <= 0)
            {
                return;
            }

            var key = BuildKey(errorCode, deviceId, remoteEndPoint);
            _counters.AddOrUpdate(
                key,
                _ => new Counter(errorCode, deviceId, remoteEndPoint, 1, DateTimeOffset.UtcNow, DateTimeOffset.UtcNow),
                (_, existing) => existing.Increment());
        }

        public async Task FlushAsync(CancellationToken cancellationToken = default)
        {
            if (_options.ErrorStatsFlushSeconds <= 0)
            {
                return;
            }

            if (_counters.IsEmpty)
            {
                return;
            }

            var snapshot = _counters.ToArray();
            _counters.Clear();

            var payload = new
            {
                windowEndedUtc = DateTimeOffset.UtcNow.ToString("O"),
                items = snapshot.Select(kvp => kvp.Value.ToDto()).ToArray()
            };

            var json = JsonSerializer.Serialize(payload);
            await _dataStore.AppendEventAsync(
                eventType: "protocol_error_stats",
                message: json,
                occurredAt: DateTimeOffset.UtcNow,
                metadata: new IngestionMetadata { Mode = "framed" },
                cancellationToken: cancellationToken);
        }

        private static string BuildKey(string errorCode, string? deviceId, string? remoteEndPoint)
        {
            var dev = string.IsNullOrWhiteSpace(deviceId) ? "-" : deviceId.Trim();
            var ep = string.IsNullOrWhiteSpace(remoteEndPoint) ? "-" : remoteEndPoint.Trim();
            return $"{errorCode}|{dev}|{ep}";
        }

        private sealed record Counter(string ErrorCode, string? DeviceId, string? RemoteEndPoint, long Count, DateTimeOffset FirstUtc, DateTimeOffset LastUtc)
        {
            public Counter Increment()
                => this with { Count = Count + 1, LastUtc = DateTimeOffset.UtcNow };

            public object ToDto() => new
            {
                errorCode = ErrorCode,
                deviceId = DeviceId,
                remoteEndPoint = RemoteEndPoint,
                count = Count,
                firstUtc = FirstUtc.ToString("O"),
                lastUtc = LastUtc.ToString("O")
            };
        }
    }
}

