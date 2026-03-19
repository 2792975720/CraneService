using System.Collections.Concurrent;
using CraneService.Application.Storage;
using CraneService.Core.Models;
using Microsoft.Extensions.Options;

namespace CraneService.Application.Monitoring
{
    public class DeviceDataService : IDeviceDataService
    {
        private readonly ILogger<DeviceDataService> _logger;
        private readonly IDataStore _dataStore;
        private readonly IAlarmService _alarmService;
        private readonly IComplianceService _complianceService;
        private readonly StorageOptions _storageOptions;

        private static readonly ConcurrentDictionary<string, long> LastReceivedUnixMsByDevice = new();

        public DeviceDataService(
            ILogger<DeviceDataService> logger,
            IDataStore dataStore,
            IAlarmService alarmService,
            IComplianceService complianceService,
            IOptions<StorageOptions> storageOptions,
            IOptions<AlarmOptions> alarmOptions)
        {
            _logger = logger;
            _dataStore = dataStore;
            _alarmService = alarmService;
            _complianceService = complianceService;
            _storageOptions = storageOptions.Value;
            _ = alarmOptions.Value; // 保持配置绑定，规则由 AlarmService 使用
        }

        public async Task HandleAsync(DeviceData data, IngestionMetadata? metadata = null, CancellationToken cancellationToken = default)
        {
            var now = DateTimeOffset.UtcNow;
            var nowMs = now.ToUnixTimeMilliseconds();

            _logger.LogInformation(
                "Business handling data for device {DeviceId}: weight={Weight}, height={Height}, windSpeed={WindSpeed}",
                data.DeviceId, data.Weight, data.Height, data.WindSpeed);

            if (!string.IsNullOrWhiteSpace(data.DeviceId))
            {
                if (LastReceivedUnixMsByDevice.TryGetValue(data.DeviceId, out var lastMs))
                {
                    var delta = nowMs - lastMs;
                    if (_storageOptions.SamplingPeriodMsMax > 0 && delta > _storageOptions.SamplingPeriodMsMax)
                    {
                        _logger.LogWarning(
                            "Sampling interval exceeded: deviceId={DeviceId}, intervalMs={IntervalMs}, maxMs={MaxMs}",
                            data.DeviceId, delta, _storageOptions.SamplingPeriodMsMax);

                        await _dataStore.AppendEventAsync(
                            eventType: "sampling_interval_exceeded",
                            message: $"deviceId={data.DeviceId}, intervalMs={delta}, maxMs={_storageOptions.SamplingPeriodMsMax}",
                            occurredAt: now,
                            metadata: null,
                            cancellationToken: cancellationToken);
                    }
                }

                LastReceivedUnixMsByDevice[data.DeviceId] = nowMs;
            }

            if (metadata?.DeviceTimestampUnixMs is { } deviceTs && _storageOptions.DeviceTimestampDriftMsMax > 0)
            {
                var drift = Math.Abs(nowMs - deviceTs);
                if (drift > _storageOptions.DeviceTimestampDriftMsMax)
                {
                    var msg =
                        $"deviceId={data.DeviceId}, driftMs={drift}, maxMs={_storageOptions.DeviceTimestampDriftMsMax}, deviceTs={deviceTs}, receivedTs={nowMs}";
                    _logger.LogWarning("Device timestamp drift exceeded: {Message}", msg);

                    var eventMeta = new IngestionMetadata
                    {
                        DeviceId = data.DeviceId,
                        Seq = metadata.Seq,
                        DeviceTimestampUnixMs = metadata.DeviceTimestampUnixMs,
                        RemoteEndPoint = metadata.RemoteEndPoint,
                        Mode = metadata.Mode,
                        ProtocolVersion = metadata.ProtocolVersion,
                        FrameType = metadata.FrameType,
                        Flags = metadata.Flags,
                        PayloadLength = metadata.PayloadLength,
                        Crc32Expected = metadata.Crc32Expected,
                        Crc32Actual = metadata.Crc32Actual,
                        Crc32Ok = metadata.Crc32Ok,
                        ClientVersion = metadata.ClientVersion,
                        ErrorCode = "device_time_drift_exceeded",
                        ErrorMessage = msg
                    };
                    await _dataStore.AppendEventAsync(
                        eventType: "device_time_drift_exceeded",
                        message: msg,
                        occurredAt: now,
                        metadata: eventMeta,
                        cancellationToken: cancellationToken);
                }
            }

            await _dataStore.AppendDeviceDataAsync(data, now, metadata, cancellationToken);

            // 告警/合规属于衍生结果，允许异步执行；失败会通过各自的落库/日志体现
            _ = _alarmService.ProcessTelemetryAsync(data, now, metadata, cancellationToken);
            _ = _complianceService.CheckAsync(data, metadata, cancellationToken);
        }
    }
}

