namespace CraneService.Application.Storage
{
    public sealed class IngestionMetadata
    {
        /// <summary>
        /// 事件/会话关联的设备标识（不一定等同于 Data payload 中的 DeviceId）。
        /// </summary>
        public string? DeviceId { get; init; }

        /// <summary>
        /// 协议帧序列号（若无则为空）。
        /// </summary>
        public uint? Seq { get; init; }

        /// <summary>
        /// 设备/发送方声明的 UTC Unix 毫秒时间戳（若无则为空）。
        /// </summary>
        public long? DeviceTimestampUnixMs { get; init; }

        /// <summary>
        /// 服务器接入看到的来源端点（例如 "192.168.1.10:12345"）。
        /// </summary>
        public string? RemoteEndPoint { get; init; }

        /// <summary>
        /// 应用层模式：framed / text（便于审计）。
        /// </summary>
        public string? Mode { get; init; }

        /// <summary>
        /// 协议版本（例如 1），若无则为空。
        /// </summary>
        public byte? ProtocolVersion { get; init; }

        /// <summary>
        /// 帧类型（Data/Hello/...），若无则为空。
        /// </summary>
        public string? FrameType { get; init; }

        /// <summary>
        /// 帧 flags（若无则为空）。
        /// </summary>
        public ushort? Flags { get; init; }

        /// <summary>
        /// 负载长度（若无则为空）。
        /// </summary>
        public int? PayloadLength { get; init; }

        /// <summary>
        /// CRC32 期望值（若无则为空）。
        /// </summary>
        public uint? Crc32Expected { get; init; }

        /// <summary>
        /// CRC32 实际计算值（若无则为空）。
        /// </summary>
        public uint? Crc32Actual { get; init; }

        /// <summary>
        /// CRC32 是否通过（若无则为空）。
        /// </summary>
        public bool? Crc32Ok { get; init; }

        /// <summary>
        /// 结构化错误码（例如 bad_magic / unsupported_version / invalid_payload_length / crc32_mismatch / json_parse_failed）。
        /// </summary>
        public string? ErrorCode { get; init; }

        /// <summary>
        /// 错误详情（便于取证）。
        /// </summary>
        public string? ErrorMessage { get; init; }

        /// <summary>
        /// HELLO 的 clientVersion（若无则为空）。
        /// </summary>
        public string? ClientVersion { get; init; }

        /// <summary>
        /// 操作人标识（若无则为空）。
        /// </summary>
        public string? OperatorId { get; init; }

        /// <summary>
        /// 操作流水号（若无则为空）。
        /// </summary>
        public string? OperationId { get; init; }

        /// <summary>
        /// 机构名称（若无则为空）。
        /// </summary>
        public string? MechanismName { get; init; }
    }
}

