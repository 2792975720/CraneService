using System.Collections.Concurrent;
using System.Text.Json;
using CraneService.Application.Storage;
using CraneService.Core.Models;
using Microsoft.Extensions.Options;

namespace CraneService.Application.Monitoring
{
    public sealed class ComplianceService : IComplianceService
    {
        private readonly ILogger<ComplianceService> _logger;
        private readonly IDataStore _dataStore;
        private readonly ComplianceOptions _options;
        private readonly ConcurrentDictionary<string, CoverageCounter> _coverage = new();

        public ComplianceService(
            ILogger<ComplianceService> logger,
            IDataStore dataStore,
            IOptions<ComplianceOptions> options)
        {
            _logger = logger;
            _dataStore = dataStore;
            _options = options.Value;
        }

        public async Task CheckAsync(DeviceData data, IngestionMetadata? metadata, CancellationToken cancellationToken = default)
        {
            if (string.IsNullOrWhiteSpace(data.DeviceId))
            {
                return;
            }

            var craneTypeKey = data.CraneType.ToString();
            var requiredParams = ResolveRequiredParameters(_options.RequiredParametersByCraneType, craneTypeKey);
            var requiredStatuses = ResolveRequiredStatuses(_options.RequiredStatusesByCraneType, craneTypeKey);
            var requiredSources = ResolveRequiredSources(_options.RequiredSourcesByCraneType, craneTypeKey);

            var presentParams = new HashSet<MonitoringParameter>(
                (data.Parameters)
                .Select(p => p.Parameter)
                .Where(p => p != MonitoringParameter.Unknown));

            var presentStatuses = new HashSet<MonitoringStatus>(
                (data.Statuses)
                .Select(s => s.Status)
                .Where(s => s != MonitoringStatus.Unknown));

            var presentSources = new HashSet<MonitoringSource>(
                (data.Sources)
                .Where(s => s.Present)
                .Select(s => s.Source)
                .Where(s => s != MonitoringSource.Unknown));

            var missingParams = requiredParams
                .Where(p => p != MonitoringParameter.Unknown && !presentParams.Contains(p))
                .Select(p => p.ToString())
                .ToArray();

            var missingStatuses = requiredStatuses
                .Where(s => s != MonitoringStatus.Unknown && !presentStatuses.Contains(s))
                .Select(s => s.ToString())
                .ToArray();

            var missingSources = requiredSources
                .Where(s => s != MonitoringSource.Unknown && !presentSources.Contains(s))
                .Select(s => s.ToString())
                .ToArray();

            UpdateCoverage(data.DeviceId, craneTypeKey, requiredParams, requiredStatuses, requiredSources, presentParams, presentStatuses, presentSources);

            if (missingParams.Length > 0)
            {
                var msg = JsonSerializer.Serialize(new
                {
                    deviceId = data.DeviceId,
                    craneType = craneTypeKey,
                    missingParameters = missingParams
                });

                _logger.LogWarning("Compliance missing parameters: {Message}", msg);
                await _dataStore.AppendEventAsync(
                    eventType: "compliance_missing_parameters",
                    message: msg,
                    occurredAt: DateTimeOffset.UtcNow,
                    metadata: metadata is null ? new IngestionMetadata { DeviceId = data.DeviceId } : new IngestionMetadata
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
                        Crc32Ok = metadata.Crc32Ok,
                        ClientVersion = metadata.ClientVersion
                    },
                    cancellationToken: cancellationToken);
            }

            if (missingStatuses.Length > 0)
            {
                var msg = JsonSerializer.Serialize(new
                {
                    deviceId = data.DeviceId,
                    craneType = craneTypeKey,
                    missingStatuses
                });

                _logger.LogWarning("Compliance missing statuses: {Message}", msg);
                await _dataStore.AppendEventAsync(
                    eventType: "compliance_missing_statuses",
                    message: msg,
                    occurredAt: DateTimeOffset.UtcNow,
                    metadata: metadata is null ? new IngestionMetadata { DeviceId = data.DeviceId } : new IngestionMetadata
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
                        Crc32Ok = metadata.Crc32Ok,
                        ClientVersion = metadata.ClientVersion
                    },
                    cancellationToken: cancellationToken);
            }

            if (missingSources.Length > 0)
            {
                var msg = JsonSerializer.Serialize(new
                {
                    deviceId = data.DeviceId,
                    craneType = craneTypeKey,
                    missingSources
                });

                _logger.LogWarning("Compliance missing sources: {Message}", msg);
                await _dataStore.AppendEventAsync(
                    eventType: "compliance_missing_sources",
                    message: msg,
                    occurredAt: DateTimeOffset.UtcNow,
                    metadata: metadata is null ? new IngestionMetadata { DeviceId = data.DeviceId } : new IngestionMetadata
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
                        Crc32Ok = metadata.Crc32Ok,
                        ClientVersion = metadata.ClientVersion
                    },
                    cancellationToken: cancellationToken);
            }
        }

        public async Task FlushCoverageAsync(CancellationToken cancellationToken = default)
        {
            if (_options.CoverageFlushSeconds <= 0 || _coverage.IsEmpty)
            {
                return;
            }

            var snapshot = _coverage.ToArray();
            _coverage.Clear();

            var payload = new
            {
                windowEndedUtc = DateTimeOffset.UtcNow.ToString("O"),
                items = snapshot.Select(kvp => kvp.Value.ToDto()).ToArray()
            };

            var json = JsonSerializer.Serialize(payload);
            await _dataStore.AppendEventAsync(
                eventType: "compliance_coverage_stats",
                message: json,
                occurredAt: DateTimeOffset.UtcNow,
                metadata: new IngestionMetadata { Mode = "framed" },
                cancellationToken: cancellationToken);
        }

        private void UpdateCoverage(
            string deviceId,
            string craneType,
            MonitoringParameter[] requiredParams,
            MonitoringStatus[] requiredStatuses,
            MonitoringSource[] requiredSources,
            HashSet<MonitoringParameter> presentParams,
            HashSet<MonitoringStatus> presentStatuses,
            HashSet<MonitoringSource> presentSources)
        {
            if (_options.CoverageFlushSeconds <= 0)
            {
                return;
            }

            var key = $"{deviceId}|{craneType}";
            _coverage.AddOrUpdate(
                key,
                _ => CoverageCounter.Create(deviceId, craneType, requiredParams, requiredStatuses, requiredSources, presentParams, presentStatuses, presentSources),
                (_, existing) => existing.Update(requiredParams, requiredStatuses, requiredSources, presentParams, presentStatuses, presentSources));
        }

        private static MonitoringParameter[] ResolveRequiredParameters(Dictionary<string, string[]> map, string craneTypeKey)
        {
            if (map.TryGetValue(craneTypeKey, out var list) || map.TryGetValue("Default", out list))
            {
                return list
                    .Select(s => Enum.TryParse<MonitoringParameter>(s, ignoreCase: true, out var p) ? p : MonitoringParameter.Unknown)
                    .Where(p => p != MonitoringParameter.Unknown)
                    .Distinct()
                    .ToArray();
            }
            return Array.Empty<MonitoringParameter>();
        }

        private static MonitoringStatus[] ResolveRequiredStatuses(Dictionary<string, string[]> map, string craneTypeKey)
        {
            if (map.TryGetValue(craneTypeKey, out var list) || map.TryGetValue("Default", out list))
            {
                return list
                    .Select(s => Enum.TryParse<MonitoringStatus>(s, ignoreCase: true, out var st) ? st : MonitoringStatus.Unknown)
                    .Where(s => s != MonitoringStatus.Unknown)
                    .Distinct()
                    .ToArray();
            }
            return Array.Empty<MonitoringStatus>();
        }

        private static MonitoringSource[] ResolveRequiredSources(Dictionary<string, string[]> map, string craneTypeKey)
        {
            if (map.TryGetValue(craneTypeKey, out var list) || map.TryGetValue("Default", out list))
            {
                return list
                    .Select(s => Enum.TryParse<MonitoringSource>(s, ignoreCase: true, out var src) ? src : MonitoringSource.Unknown)
                    .Where(s => s != MonitoringSource.Unknown)
                    .Distinct()
                    .ToArray();
            }
            return Array.Empty<MonitoringSource>();
        }

        private sealed record CoverageCounter(
            string DeviceId,
            string CraneType,
            long Samples,
            int RequiredParamCount,
            int RequiredStatusCount,
            int RequiredSourceCount,
            long PresentParamHits,
            long PresentStatusHits,
            long PresentSourceHits)
        {
            public static CoverageCounter Create(
                string deviceId,
                string craneType,
                MonitoringParameter[] requiredParams,
                MonitoringStatus[] requiredStatuses,
                MonitoringSource[] requiredSources,
                HashSet<MonitoringParameter> presentParams,
                HashSet<MonitoringStatus> presentStatuses,
                HashSet<MonitoringSource> presentSources)
            {
                return new CoverageCounter(
                    deviceId,
                    craneType,
                    Samples: 1,
                    RequiredParamCount: requiredParams.Length,
                    RequiredStatusCount: requiredStatuses.Length,
                    RequiredSourceCount: requiredSources.Length,
                    PresentParamHits: requiredParams.Count(p => presentParams.Contains(p)),
                    PresentStatusHits: requiredStatuses.Count(s => presentStatuses.Contains(s)),
                    PresentSourceHits: requiredSources.Count(s => presentSources.Contains(s)));
            }

            public CoverageCounter Update(
                MonitoringParameter[] requiredParams,
                MonitoringStatus[] requiredStatuses,
                MonitoringSource[] requiredSources,
                HashSet<MonitoringParameter> presentParams,
                HashSet<MonitoringStatus> presentStatuses,
                HashSet<MonitoringSource> presentSources)
            {
                return this with
                {
                    Samples = Samples + 1,
                    RequiredParamCount = requiredParams.Length,
                    RequiredStatusCount = requiredStatuses.Length,
                    RequiredSourceCount = requiredSources.Length,
                    PresentParamHits = PresentParamHits + requiredParams.Count(p => presentParams.Contains(p)),
                    PresentStatusHits = PresentStatusHits + requiredStatuses.Count(s => presentStatuses.Contains(s)),
                    PresentSourceHits = PresentSourceHits + requiredSources.Count(s => presentSources.Contains(s))
                };
            }

            public object ToDto()
            {
                var paramCoverage = RequiredParamCount <= 0 || Samples <= 0 ? 1.0 : (double)PresentParamHits / (Samples * RequiredParamCount);
                var statusCoverage = RequiredStatusCount <= 0 || Samples <= 0 ? 1.0 : (double)PresentStatusHits / (Samples * RequiredStatusCount);
                var sourceCoverage = RequiredSourceCount <= 0 || Samples <= 0 ? 1.0 : (double)PresentSourceHits / (Samples * RequiredSourceCount);
                return new
                {
                    deviceId = DeviceId,
                    craneType = CraneType,
                    samples = Samples,
                    requiredParamCount = RequiredParamCount,
                    requiredStatusCount = RequiredStatusCount,
                    paramCoverage,
                    statusCoverage,
                    requiredSourceCount = RequiredSourceCount,
                    sourceCoverage
                };
            }
        }
    }
}

