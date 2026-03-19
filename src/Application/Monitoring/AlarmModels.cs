using CraneService.Core.Models;

namespace CraneService.Application.Monitoring
{
    public sealed class AlarmStateRecord
    {
        public string AlarmId { get; set; } = string.Empty;
        public string DeviceId { get; set; } = string.Empty;
        public string AlarmType { get; set; } = string.Empty;
        public AlarmLevel Level { get; set; } = AlarmLevel.Unknown;
        public AlarmLifecycleState State { get; set; } = AlarmLifecycleState.Unknown;
        public DateTimeOffset FirstTriggeredUtc { get; set; }
        public DateTimeOffset LastUpdatedUtc { get; set; }
        public DateTimeOffset? ClearedUtc { get; set; }
        public DateTimeOffset? AcknowledgedUtc { get; set; }
        public string? AcknowledgedBy { get; set; }
        public DateTimeOffset? DisposedUtc { get; set; }
        public string? DisposedBy { get; set; }
        public string? LastMessage { get; set; }
    }

    public sealed class AlarmHistoryRecord
    {
        public string AlarmId { get; set; } = string.Empty;
        public string DeviceId { get; set; } = string.Empty;
        public string AlarmType { get; set; } = string.Empty;
        public AlarmLevel Level { get; set; } = AlarmLevel.Unknown;
        public AlarmLifecycleState FromState { get; set; } = AlarmLifecycleState.Unknown;
        public AlarmLifecycleState ToState { get; set; } = AlarmLifecycleState.Unknown;
        public DateTimeOffset OccurredUtc { get; set; }
        public string? Message { get; set; }
        public string? Operator { get; set; }
    }
}

