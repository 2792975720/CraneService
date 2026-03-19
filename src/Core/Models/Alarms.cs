namespace CraneService.Core.Models
{
    public enum AlarmLevel
    {
        Unknown = 0,
        Info = 1,
        Warning = 2,
        Major = 3,
        Critical = 4
    }

    public enum AlarmLifecycleState
    {
        Unknown = 0,
        Active = 1,
        Cleared = 2,
        Acknowledged = 3,
        Disposed = 4
    }
}

