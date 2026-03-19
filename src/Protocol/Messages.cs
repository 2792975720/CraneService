using System;

namespace CraneService.Protocol
{
    public sealed class HelloMessage
    {
        public string DeviceId { get; set; } = string.Empty;
        public string ClientVersion { get; set; } = string.Empty;

        /// <summary>
        /// 客户端随机数（建议每次连接不同）。
        /// </summary>
        public string Nonce { get; set; } = string.Empty;

        /// <summary>
        /// HMAC-SHA256 Base64 签名（可选，受服务端配置控制）。
        /// 计算输入：deviceId + "\\n" + clientVersion + "\\n" + nonce + "\\n" + seq + "\\n" + timestampMs
        /// </summary>
        public string Signature { get; set; } = string.Empty;
    }

    public sealed class HelloAckMessage
    {
        public string Status { get; set; } = "ok";
        public string ServerVersion { get; set; } = "CraneService/1";
    }

    public sealed class AckMessage
    {
        public string Status { get; set; } = "ok";
        public uint Seq { get; set; }
    }

    public sealed class ErrorMessage
    {
        public string Status { get; set; } = "error";
        public string Code { get; set; } = "bad_request";
        public string Message { get; set; } = string.Empty;
    }

    public sealed class StateQueryMessage
    {
        public string DeviceId { get; set; } = string.Empty;
    }

    public sealed class StateReplyMessage
    {
        public string Status { get; set; } = "ok";
        public string DeviceId { get; set; } = string.Empty;
        public uint? LastSeq { get; set; }
    }

    public sealed class AlarmQueryMessage
    {
        public string DeviceId { get; set; } = string.Empty;
    }

    public sealed class AlarmStateDto
    {
        public string AlarmId { get; set; } = string.Empty;
        public string DeviceId { get; set; } = string.Empty;
        public string AlarmType { get; set; } = string.Empty;
        public string Level { get; set; } = string.Empty;
        public string State { get; set; } = string.Empty;
        public long FirstTriggeredUnixMs { get; set; }
        public long LastUpdatedUnixMs { get; set; }
        public long? ClearedUnixMs { get; set; }
        public long? AcknowledgedUnixMs { get; set; }
        public string? AcknowledgedBy { get; set; }
        public long? DisposedUnixMs { get; set; }
        public string? DisposedBy { get; set; }
        public string? LastMessage { get; set; }
    }

    public sealed class AlarmQueryReplyMessage
    {
        public string Status { get; set; } = "ok";
        public string DeviceId { get; set; } = string.Empty;
        public AlarmStateDto[] Alarms { get; set; } = Array.Empty<AlarmStateDto>();
    }

    public sealed class AlarmAcknowledgeMessage
    {
        public string AlarmId { get; set; } = string.Empty;
        public string? Operator { get; set; }
    }

    public sealed class AlarmAcknowledgeReplyMessage
    {
        public string Status { get; set; } = "ok";
        public string AlarmId { get; set; } = string.Empty;
        public bool Updated { get; set; }
    }

    public sealed class AlarmDisposeMessage
    {
        public string AlarmId { get; set; } = string.Empty;
        public string? Operator { get; set; }
        public string? Note { get; set; }
    }

    public sealed class AlarmDisposeReplyMessage
    {
        public string Status { get; set; } = "ok";
        public string AlarmId { get; set; } = string.Empty;
        public bool Updated { get; set; }
    }
}

