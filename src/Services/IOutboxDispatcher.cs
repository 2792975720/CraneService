namespace CraneService.Services
{
    public interface IOutboxDispatcher
    {
        Task<int> DispatchPendingEventsAsync(CancellationToken cancellationToken = default);
    }
}
