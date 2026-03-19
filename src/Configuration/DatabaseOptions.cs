namespace CraneService
{
    /// <summary>
    /// 数据库相关配置（SQLite）。
    /// </summary>
    public class DatabaseOptions
    {
        /// <summary>
        /// 是否启用数据库存储（关闭时仅写文件）。
        /// </summary>
        public bool Enabled { get; set; } = false;

        /// <summary>
        /// 连接字符串，默认使用本地 crane.db。
        /// </summary>
        public string ConnectionString { get; set; } = "Data Source=crane.db";

        /// <summary>
        /// 是否启用 Outbox（事件异步落库）机制。
        /// </summary>
        public bool OutboxEnabled { get; set; } = true;

        /// <summary>
        /// Outbox 分发轮询间隔（毫秒）。
        /// </summary>
        public int OutboxDispatchIntervalMs { get; set; } = 500;

        /// <summary>
        /// Outbox 单次分发批次大小。
        /// </summary>
        public int OutboxBatchSize { get; set; } = 200;

        /// <summary>
        /// Outbox 最大重试次数，超限后进入死信。
        /// </summary>
        public int OutboxMaxAttempts { get; set; } = 10;
    }
}
