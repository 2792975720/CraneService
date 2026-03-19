namespace CraneService
{
    /// <summary>
    /// 通信协议相关配置（用于实现可对外开放、可版本演进的应用层协议）。
    /// </summary>
    public class ProtocolOptions
    {
        /// <summary>
        /// 是否启用帧协议（启用后，支持二进制帧；仍兼容换行 JSON）。
        /// </summary>
        public bool EnableFramedProtocol { get; set; } = true;

        /// <summary>
        /// 是否要求客户端先发送 HELLO 完成身份声明。
        /// </summary>
        public bool RequireHello { get; set; } = true;

        /// <summary>
        /// 连接建立后，允许客户端发送 HELLO 的超时时间（秒）。超时将断开连接。
        /// </summary>
        public int HelloTimeoutSeconds { get; set; } = 10;

        /// <summary>
        /// 心跳超时（秒），超过该时间未收到任何数据则断开连接。
        /// </summary>
        public int HeartbeatTimeoutSeconds { get; set; } = 60;

        /// <summary>
        /// 单帧最大负载字节数，防止恶意/异常大包。
        /// </summary>
        public int MaxPayloadBytes { get; set; } = 64 * 1024;

        /// <summary>
        /// 协议错误统计的落库周期（秒）。0 表示关闭统计落库。
        /// </summary>
        public int ErrorStatsFlushSeconds { get; set; } = 60;
    }
}
