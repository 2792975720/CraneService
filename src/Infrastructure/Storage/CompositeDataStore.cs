using System;
using System.Threading;
using System.Threading.Tasks;
using CraneService.Application.Storage;
using CraneService.Core.Models;
using Microsoft.Extensions.Logging;

namespace CraneService.Infrastructure.Storage
{
    public sealed class CompositeDataStore : IDataStore
    {
        private readonly ILogger<CompositeDataStore> _logger;
        private readonly IDataStore[] _stores;

        public CompositeDataStore(ILogger<CompositeDataStore> logger, params IDataStore[] stores)
        {
            _logger = logger;
            _stores = stores ?? Array.Empty<IDataStore>();
        }

        public Task AppendDeviceDataAsync(
            DeviceData data,
            DateTimeOffset receivedAt,
            IngestionMetadata? metadata = null,
            CancellationToken cancellationToken = default)
        {
            return FanOutAsync(store => store.AppendDeviceDataAsync(data, receivedAt, metadata, cancellationToken));
        }

        public Task AppendEventAsync(
            string eventType,
            string message,
            DateTimeOffset occurredAt,
            IngestionMetadata? metadata = null,
            CancellationToken cancellationToken = default)
        {
            return FanOutAsync(store => store.AppendEventAsync(eventType, message, occurredAt, metadata, cancellationToken));
        }

        private async Task FanOutAsync(Func<IDataStore, Task> action)
        {
            var success = 0;
            Exception? last = null;
            foreach (var store in _stores)
            {
                try
                {
                    await action(store).ConfigureAwait(false);
                    success++;
                }
                catch (Exception ex)
                {
                    last = ex;
                    _logger.LogError(ex, "Data store fan-out failed for {StoreType}.", store.GetType().Name);
                }
            }

            if (success <= 0)
            {
                throw new InvalidOperationException("All data stores failed.", last);
            }
        }
    }
}

