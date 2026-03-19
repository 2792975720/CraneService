namespace CraneService
{
    /// <summary>
    /// 简单报警阈值配置（可根据不同机种/项目进一步扩展）。
    /// </summary>
    public class AlarmOptions
    {
        /// <summary>
        /// 载荷上限（与设备上传的 Weight 保持同一工程单位），为 0 表示不启用该规则。
        /// </summary>
        public double MaxWeight { get; set; }

        /// <summary>
        /// 载荷连续超限触发窗口（秒）。0 或负数表示“超过阈值立即触发”。
        /// </summary>
        public int MaxWeightSustainSeconds { get; set; }

        /// <summary>
        /// 风速上限（m/s），为 0 表示不启用该规则。
        /// </summary>
        public double MaxWindSpeed { get; set; }

        /// <summary>
        /// 风速连续超限触发窗口（秒）。0 或负数表示“超过阈值立即触发”。
        /// </summary>
        public int MaxWindSpeedSustainSeconds { get; set; }

        /// <summary>
        /// 可配置规则列表（P1 v1）：支持 Weight/WindSpeed/Parameter 阈值告警。
        /// </summary>
        public AlarmRuleDefinition[] Rules { get; set; } = Array.Empty<AlarmRuleDefinition>();

        /// <summary>
        /// 是否优先使用数据库规则（AlarmRuleConfig）。
        /// </summary>
        public bool PreferDatabaseRules { get; set; } = true;

        /// <summary>
        /// 数据库规则刷新间隔（秒）。
        /// </summary>
        public int DatabaseRulesRefreshSeconds { get; set; } = 5;
    }

    public class AlarmRuleDefinition
    {
        /// <summary>
        /// 规则唯一标识（建议只含字母数字与下划线）。
        /// </summary>
        public string RuleId { get; set; } = string.Empty;

        /// <summary>
        /// 告警类型；为空则使用 rule_{RuleId}。
        /// </summary>
        public string? AlarmType { get; set; }

        /// <summary>
        /// 数据来源：Weight / WindSpeed / Parameter。
        /// </summary>
        public string Source { get; set; } = "Parameter";

        /// <summary>
        /// 当 Source=Parameter 时，参数名（MonitoringParameter 枚举名）。
        /// </summary>
        public string? Parameter { get; set; }

        /// <summary>
        /// 比较符：&gt; / &gt;= / &lt; / &lt;=。
        /// </summary>
        public string Comparator { get; set; } = ">";

        /// <summary>
        /// 触发阈值。
        /// </summary>
        public double Threshold { get; set; }

        /// <summary>
        /// 持续秒数；&lt;=0 表示立即触发。
        /// </summary>
        public int SustainSeconds { get; set; }

        /// <summary>
        /// 告警级别字符串：Critical / Major / Warning / Info。
        /// </summary>
        public string Level { get; set; } = "Warning";

        /// <summary>
        /// 是否启用。
        /// </summary>
        public bool Enabled { get; set; } = true;

        /// <summary>
        /// 规则类型：Threshold / Jump / Composite / Expression。
        /// </summary>
        public string RuleType { get; set; } = "Threshold";

        /// <summary>
        /// 次条件来源（Composite）。
        /// </summary>
        public string? SecondarySource { get; set; }

        /// <summary>
        /// 次条件参数名（当 SecondarySource=Parameter 时使用）。
        /// </summary>
        public string? SecondaryParameter { get; set; }

        /// <summary>
        /// 次条件比较符（Composite）：&gt; / &gt;= / &lt; / &lt;=。
        /// </summary>
        public string? SecondaryComparator { get; set; }

        /// <summary>
        /// 次条件阈值（Composite）。
        /// </summary>
        public double? SecondaryThreshold { get; set; }

        /// <summary>
        /// 组合逻辑（Composite）：AND / OR。
        /// </summary>
        public string? CombineLogic { get; set; }

        /// <summary>
        /// 表达式规则 JSON（RuleType=Expression 时使用）。
        /// 示例：{"logic":"AND","conditions":[{"source":"Parameter","parameter":"ActualLoad","comparator":">","threshold":80}]}
        /// </summary>
        public string? RuleExpressionJson { get; set; }
    }
}
