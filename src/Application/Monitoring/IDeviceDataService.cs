using System.Threading;
using System.Threading.Tasks;
using CraneService.Application.Storage;
using CraneService.Core.Models;

namespace CraneService.Application.Monitoring
{
    public interface IDeviceDataService
    {
        Task HandleAsync(DeviceData data, IngestionMetadata? metadata = null, CancellationToken cancellationToken = default);
    }
}

