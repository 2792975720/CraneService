namespace CraneService.Services
{
    public interface IDeviceSecretProvider
    {
        IReadOnlyList<string> GetActiveSecrets(string deviceId, DateTimeOffset nowUtc);
    }
}
