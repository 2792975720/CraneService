using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using CraneService.Application.Storage;
using CraneService.Core.Models;
using Microsoft.Extensions.Options;

namespace CraneService.Infrastructure.Storage
{
    public sealed class FileDataStore : IDataStore
    {
        private static readonly JsonSerializerOptions JsonOptions = new JsonSerializerOptions
        {
            WriteIndented = false,
            Converters =
            {
                new JsonStringEnumConverter()
            }
        };

        private readonly StorageOptions _options;
        private readonly SemaphoreSlim _gate = new SemaphoreSlim(1, 1);

        public FileDataStore(IOptions<StorageOptions> options)
        {
            _options = options.Value;
        }

        public async Task AppendDeviceDataAsync(
            DeviceData data,
            DateTimeOffset receivedAt,
            IngestionMetadata? metadata = null,
            CancellationToken cancellationToken = default)
        {
            var record = new
            {
                receivedAt = receivedAt.ToString("yyyy/MM/dd HH:mm:ss", CultureInfo.InvariantCulture),
                receivedAtUnixMs = receivedAt.ToUnixTimeMilliseconds(),
                seq = metadata?.Seq,
                deviceTimestampUnixMs = metadata?.DeviceTimestampUnixMs,
                remoteEndPoint = metadata?.RemoteEndPoint,
                mode = metadata?.Mode,
                protocolVersion = metadata?.ProtocolVersion,
                frameType = metadata?.FrameType,
                flags = metadata?.Flags,
                payloadLength = metadata?.PayloadLength,
                crc32Expected = metadata?.Crc32Expected,
                crc32Actual = metadata?.Crc32Actual,
                crc32Ok = metadata?.Crc32Ok,
                deviceId = data.DeviceId,
                craneType = data.CraneType,
                weight = data.Weight,
                height = data.Height,
                windSpeed = data.WindSpeed,
                operatorId = data.OperatorId,
                operationId = data.OperationId,
                mechanismName = data.MechanismName,
                parameters = data.Parameters,
                statuses = data.Statuses,
                sources = data.Sources
            };

            var dayPath = GetDayPath(receivedAt);
            Directory.CreateDirectory(dayPath);
            var filePath = Path.Combine(dayPath, "device-data.jsonl");

            var line = JsonSerializer.Serialize(record, JsonOptions) + "\n";
            var bytes = Encoding.UTF8.GetBytes(line);

            await _gate.WaitAsync(cancellationToken);
            try
            {
                await using var fs = new FileStream(filePath, FileMode.Append, FileAccess.Write, FileShare.Read, 4096, useAsync: true);
                await fs.WriteAsync(bytes, 0, bytes.Length, cancellationToken);
            }
            finally
            {
                _gate.Release();
            }

            if (!string.IsNullOrWhiteSpace(data.DeviceId) && metadata?.Seq is not null)
            {
                var stateRecord = new
                {
                    receivedAtUnixMs = receivedAt.ToUnixTimeMilliseconds(),
                    deviceId = data.DeviceId,
                    lastSeq = metadata.Seq
                };
                var stateFile = Path.Combine(_options.BasePath, "device-state.jsonl");
                Directory.CreateDirectory(_options.BasePath);
                var stateLine = JsonSerializer.Serialize(stateRecord, JsonOptions) + "\n";
                var stateBytes = Encoding.UTF8.GetBytes(stateLine);

                await _gate.WaitAsync(cancellationToken);
                try
                {
                    await using var fs = new FileStream(stateFile, FileMode.Append, FileAccess.Write, FileShare.Read, 4096, useAsync: true);
                    await fs.WriteAsync(stateBytes, 0, stateBytes.Length, cancellationToken);
                }
                finally
                {
                    _gate.Release();
                }
            }
        }

        public async Task AppendEventAsync(
            string eventType,
            string message,
            DateTimeOffset occurredAt,
            IngestionMetadata? metadata = null,
            CancellationToken cancellationToken = default)
        {
            var record = new
            {
                occurredAt = occurredAt.ToString("yyyy/MM/dd HH:mm:ss", CultureInfo.InvariantCulture),
                occurredAtUnixMs = occurredAt.ToUnixTimeMilliseconds(),
                type = eventType,
                message,
                deviceId = metadata?.DeviceId,
                seq = metadata?.Seq,
                deviceTimestampUnixMs = metadata?.DeviceTimestampUnixMs,
                remoteEndPoint = metadata?.RemoteEndPoint,
                mode = metadata?.Mode,
                protocolVersion = metadata?.ProtocolVersion,
                frameType = metadata?.FrameType,
                flags = metadata?.Flags,
                payloadLength = metadata?.PayloadLength,
                crc32Expected = metadata?.Crc32Expected,
                crc32Actual = metadata?.Crc32Actual,
                crc32Ok = metadata?.Crc32Ok,
                errorCode = metadata?.ErrorCode,
                errorMessage = metadata?.ErrorMessage,
                clientVersion = metadata?.ClientVersion,
                operatorId = metadata?.OperatorId,
                operationId = metadata?.OperationId,
                mechanismName = metadata?.MechanismName
            };

            var dayPath = GetDayPath(occurredAt);
            Directory.CreateDirectory(dayPath);
            var filePath = Path.Combine(dayPath, "events.jsonl");

            var line = JsonSerializer.Serialize(record, JsonOptions) + "\n";
            var bytes = Encoding.UTF8.GetBytes(line);

            await _gate.WaitAsync(cancellationToken);
            try
            {
                await using var fs = new FileStream(filePath, FileMode.Append, FileAccess.Write, FileShare.Read, 4096, useAsync: true);
                await fs.WriteAsync(bytes, 0, bytes.Length, cancellationToken);
            }
            finally
            {
                _gate.Release();
            }
        }

        private string GetDayPath(DateTimeOffset timestamp)
        {
            var basePath = _options.BasePath;
            var day = timestamp.ToString("yyyyMMdd", CultureInfo.InvariantCulture);
            return Path.Combine(basePath, day);
        }
    }
}

