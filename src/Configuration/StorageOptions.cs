namespace CraneService
{
    /// <summary>
    /// 数据存储相关配置（用于满足数据存储与追溯要求）。
    /// </summary>
    public class StorageOptions
    {
        /// <summary>
        /// 数据落地目录（相对当前工作目录或绝对路径）。
        /// </summary>
        public string BasePath { get; set; } = "data";

        /// <summary>
        /// 数据保留天数（默认 30 天）。
        /// </summary>
        public int RetentionDays { get; set; } = 30;

        /// <summary>
        /// 采样周期上限（毫秒）。服务端用于校验并记录超限情况（默认 100ms）。
        /// </summary>
        public int SamplingPeriodMsMax { get; set; } = 100;

        /// <summary>
        /// 设备上报时间戳与服务器接收时间的最大允许偏差（毫秒）。
        /// 仅在帧协议提供 deviceTimestampUnixMs 时生效；超过阈值会记录事件。
        /// 默认 5000ms。
        /// </summary>
        public long DeviceTimestampDriftMsMax { get; set; } = 5000;
    }
}
