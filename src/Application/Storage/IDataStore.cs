using System;
using System.Threading;
using System.Threading.Tasks;
using CraneService.Core.Models;

namespace CraneService.Application.Storage
{
    public interface IDataStore
    {
        Task AppendDeviceDataAsync(
            DeviceData data,
            DateTimeOffset receivedAt,
            IngestionMetadata? metadata = null,
            CancellationToken cancellationToken = default);

        Task AppendEventAsync(
            string eventType,
            string message,
            DateTimeOffset occurredAt,
            IngestionMetadata? metadata = null,
            CancellationToken cancellationToken = default);
    }
}

