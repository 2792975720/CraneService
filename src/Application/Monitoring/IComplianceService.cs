using CraneService.Application.Storage;
using CraneService.Core.Models;

namespace CraneService.Application.Monitoring
{
    public interface IComplianceService
    {
        Task CheckAsync(DeviceData data, IngestionMetadata? metadata, CancellationToken cancellationToken = default);

        Task FlushCoverageAsync(CancellationToken cancellationToken = default);
    }
}

