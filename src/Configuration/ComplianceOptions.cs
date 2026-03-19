namespace CraneService
{
    /// <summary>
    /// GB/T 28264 表2/表3 的必选项校验配置。
    /// </summary>
    public sealed class ComplianceOptions
    {
        /// <summary>
        /// 覆盖率统计落库周期（秒）。0 表示关闭统计落库。
        /// </summary>
        public int CoverageFlushSeconds { get; set; } = 300;

        /// <summary>
        /// 按 CraneType 配置必选监控参数（MonitoringParameter 枚举名）。
        /// Key 例：Tower / Bridge / Default
        /// </summary>
        public Dictionary<string, string[]> RequiredParametersByCraneType { get; set; } = new();

        /// <summary>
        /// 按 CraneType 配置必选监控状态（MonitoringStatus 枚举名）。
        /// Key 例：Tower / Bridge / Default
        /// </summary>
        public Dictionary<string, string[]> RequiredStatusesByCraneType { get; set; } = new();

        /// <summary>
        /// 按 CraneType 配置必选信息采集源（MonitoringSource 枚举名，表1）。
        /// Key 例：Tower / Bridge / Default
        /// </summary>
        public Dictionary<string, string[]> RequiredSourcesByCraneType { get; set; } = new();
    }
}

