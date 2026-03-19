namespace CraneService.Core.Models
{
    /// <summary>
    /// 起重机类型（对应 GB/T 28264 表 1~表 4 中的不同机种）。
    /// </summary>
    public enum CraneType
    {
        Unknown = 0,
        Bridge,
        Gantry,
        Mobile,
        Tower,
        Portal,
        Cable,
        Derrick,
        Jib,
        Hoist
    }

    /// <summary>
    /// 监控参数（对应国标表 2“起重机械监控参数”中的项目，做了适度汇总）。
    /// </summary>
    public enum MonitoringParameter
    {
        Unknown = 0,
        RatedLoad,
        ActualLoad,
        /// <summary>
        /// 起重力矩（表2：起重力矩）。
        /// </summary>
        LiftingMoment,
        LiftingHeight,
        /// <summary>
        /// 下降深度（表2：起升高度/下降深度）。
        /// </summary>
        LoweringDepth,
        WorkingRadius,
        TrolleyTravel,
        CraneTravel,
        /// <summary>
        /// 运行行程（通用项；可用于无法区分大小车/多轴时的汇总上报）。
        /// </summary>
        TravelDistance,
        WindSpeed,
        SlewingAngle,
        /// <summary>
        /// 大车运行偏斜（表2：大车运行偏斜）。
        /// </summary>
        TravelSkew,
        /// <summary>
        /// 水平度（表2：水平度）。
        /// </summary>
        Levelness,
        /// <summary>
        /// 支腿垂直度（表2：支腿垂直度）。
        /// </summary>
        OutriggerVerticality,
        /// <summary>
        /// 操作指令（表2：操作指令）。建议用数值编码或在 Unit/扩展字段中标注语义。
        /// </summary>
        OperationCommand,
        WorkCycleIndex,
        WorkingTime,
        CumulativeWorkingTime
    }

    /// <summary>
    /// 监控状态（对应国标表 3“起重机械监控状态”的主要项目）。
    /// </summary>
    public enum MonitoringStatus
    {
        Unknown = 0,
        LimitPosition,
        OverloadProtection,
        AntiSlip,
        Interlock,
        PowerSupply,
        OverspeedProtection,
        DoorInterlock,
        EmergencyStop,
        SystemFault,
        /// <summary>
        /// 起升机构制动器开闭（表3：起升机构制动器的开闭）。
        /// </summary>
        HoistBrake,
        /// <summary>
        /// 同一/不同轨道运行机构安全信号（表3：轨道运行安全信号/防碰撞等）。
        /// </summary>
        RailTravelSafetySignal,
        /// <summary>
        /// 工况设置（表3：工况设置）。
        /// </summary>
        WorkingConditionSet,
        /// <summary>
        /// 供电电缆卷筒（表3：供电电缆卷筒）。
        /// </summary>
        CableReel,
        /// <summary>
        /// 过孔（表3：过孔）。
        /// </summary>
        OverHole,
        /// <summary>
        /// 防后倾（表3：防后倾）。
        /// </summary>
        AntiBackTilt
    }

    /// <summary>
    /// 信息采集源（对应表1“起重机械信息采集源”）。
    /// 用于表1的“应采集/宜采集”覆盖与审计。
    /// </summary>
    public enum MonitoringSource
    {
        Unknown = 0,
        RatedLoadLimiter,
        LoadMomentLimiter,
        HoistHeightOrLoweringDepthLimiter,
        TravelLimitSwitch,
        WorkingRadiusLimiterOrIndicator,
        SkewLimitSwitch,
        DoorLimitSwitch,
        MechanismInterlock,
        LevelSensor,
        AntiSlipDevice,
        WindSpeedSensor,
        SlewingLimiter,
        AntiCollisionDevice,
        OverspeedProtectionDevice,
        CableReelSafetyLimit,
        HoistBrakeController,
        OverHoleDevice,
        AntiBackTiltDevice
    }
}

