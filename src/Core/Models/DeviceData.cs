namespace CraneService.Core.Models
{
    /// <summary>
    /// 设备上传的测量数据模型（向后兼容的精简版）。
    /// </summary>
    public class DeviceData
    {
        public string DeviceId { get; set; } = string.Empty;

        public CraneType CraneType { get; set; } = CraneType.Unknown;

        public double Weight { get; set; }

        public double Height { get; set; }

        public double WindSpeed { get; set; }

        /// <summary>
        /// 当前操作人标识（可选）。
        /// </summary>
        public string? OperatorId { get; set; }

        /// <summary>
        /// 当前操作流水号（可选）。
        /// </summary>
        public string? OperationId { get; set; }

        /// <summary>
        /// 当前机构名称（可选）。
        /// </summary>
        public string? MechanismName { get; set; }

        public DeviceParameterValue[] Parameters { get; set; } = Array.Empty<DeviceParameterValue>();

        public DeviceStatusValue[] Statuses { get; set; } = Array.Empty<DeviceStatusValue>();

        /// <summary>
        /// 信息采集源（表1）覆盖上报：用于说明“采集源/装置”是否存在/是否接入。
        /// </summary>
        public DeviceSourceValue[] Sources { get; set; } = Array.Empty<DeviceSourceValue>();
    }

    public class DeviceParameterValue
    {
        public MonitoringParameter Parameter { get; set; } = MonitoringParameter.Unknown;

        public double Value { get; set; }

        public string Unit { get; set; } = string.Empty;
    }

    public class DeviceStatusValue
    {
        public MonitoringStatus Status { get; set; } = MonitoringStatus.Unknown;

        public bool Active { get; set; }

        public string? Description { get; set; }
    }

    public class DeviceSourceValue
    {
        public MonitoringSource Source { get; set; } = MonitoringSource.Unknown;

        /// <summary>
        /// 是否存在/已接入（true=已采集或可采集；false=未安装/未接入/不可用）。
        /// </summary>
        public bool Present { get; set; }

        public string? Description { get; set; }
    }
}

