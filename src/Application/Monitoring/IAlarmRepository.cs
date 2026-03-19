namespace CraneService.Application.Monitoring
{
    public interface IAlarmRepository
    {
        Task UpsertStateAsync(AlarmStateRecord state, CancellationToken cancellationToken = default);
        Task AppendHistoryAsync(AlarmHistoryRecord history, CancellationToken cancellationToken = default);
        Task<IReadOnlyList<AlarmStateRecord>> GetActiveAlarmsAsync(string deviceId, CancellationToken cancellationToken = default);
        Task<AlarmStateRecord?> GetAlarmAsync(string alarmId, CancellationToken cancellationToken = default);
    }
}

