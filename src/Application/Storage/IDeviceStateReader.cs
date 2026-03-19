namespace CraneService.Application.Storage
{
    public interface IDeviceStateReader
    {
        Task<uint?> GetLastSeqAsync(string deviceId, CancellationToken cancellationToken = default);
    }
}

