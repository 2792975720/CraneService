using CraneService.Application.Storage;
using CraneService.Core.Models;

namespace CraneService.Application.Monitoring
{
    public interface IAlarmService
    {
        Task ProcessTelemetryAsync(DeviceData data, DateTimeOffset receivedAtUtc, IngestionMetadata? metadata, CancellationToken cancellationToken = default);

        Task<IReadOnlyList<AlarmStateRecord>> QueryActiveAsync(string deviceId, CancellationToken cancellationToken = default);

        Task<bool> AcknowledgeAsync(string alarmId, string? operatorName, DateTimeOffset atUtc, CancellationToken cancellationToken = default);

        Task<bool> DisposeAsync(string alarmId, string? operatorName, string? note, DateTimeOffset atUtc, CancellationToken cancellationToken = default);
    }
}

