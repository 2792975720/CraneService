namespace CraneService
{
    /// <summary>
    /// TCP 服务器配置，从 appsettings 中读取。
    /// </summary>
    public class TcpServerOptions
    {
        /// <summary>
        /// 监听端口，默认 9000。
        /// </summary>
        public int Port { get; set; } = 9000;
    }
}
