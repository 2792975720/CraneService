using System;
using System.Buffers.Binary;
using System.Text;

namespace CraneService.Protocol
{
    /// <summary>
    /// CraneService 帧协议（对外开放、可版本演进）。
    ///
    /// 帧格式（小端）：
    /// - Magic[4]        : ASCII "CSMS"
    /// - Version[1]      : 当前为 1
    /// - MessageType[1]  : 见 <see cref="CraneMessageType"/>
    /// - Flags[2]        : 预留
    /// - PayloadLength[4]: 负载长度（字节）
    /// - Seq[4]          : 序号（由发送方递增）
    /// - TimestampMs[8]  : 发送方 UTC Unix 毫秒时间戳
    /// - Payload[n]      : UTF-8 JSON（长度为 PayloadLength）
    /// - Crc32[4]        : 对 [Version..Payload] 做 CRC32（不含 Magic，不含自身）
    /// </summary>
    public static class CraneProtocol
    {
        public const byte Version = 1;

        public static ReadOnlySpan<byte> Magic => "CSMS"u8;

        public const int HeaderLength = 4 + 1 + 1 + 2 + 4 + 4 + 8; // Magic + Version + Type + Flags + Len + Seq + Ts
        public const int TrailerLength = 4; // CRC32

        public static bool LooksLikeFrame(ReadOnlySpan<byte> data)
        {
            return data.Length >= 4 && data[0] == Magic[0] && data[1] == Magic[1] && data[2] == Magic[2] && data[3] == Magic[3];
        }

        public static byte[] BuildFrame(CraneMessageType type, uint seq, long timestampMs, string jsonPayload, ushort flags = 0)
        {
            var payloadBytes = Encoding.UTF8.GetBytes(jsonPayload);
            var len = payloadBytes.Length;
            var buffer = new byte[HeaderLength + len + TrailerLength];

            Magic.CopyTo(buffer.AsSpan(0, 4));
            buffer[4] = Version;
            buffer[5] = (byte)type;
            BinaryPrimitives.WriteUInt16LittleEndian(buffer.AsSpan(6, 2), flags);
            BinaryPrimitives.WriteInt32LittleEndian(buffer.AsSpan(8, 4), len);
            BinaryPrimitives.WriteUInt32LittleEndian(buffer.AsSpan(12, 4), seq);
            BinaryPrimitives.WriteInt64LittleEndian(buffer.AsSpan(16, 8), timestampMs);
            payloadBytes.CopyTo(buffer.AsSpan(HeaderLength, len));

            var crc = Crc32.Compute(buffer.AsSpan(4, (HeaderLength - 4) + len)); // Version..Payload
            BinaryPrimitives.WriteUInt32LittleEndian(buffer.AsSpan(HeaderLength + len, 4), crc);

            return buffer;
        }

        public static bool TryParseFrame(
            ReadOnlySpan<byte> buffer,
            int maxPayloadBytes,
            out CraneFrame frame,
            out CraneFrameParseInfo info,
            out int consumed,
            out string? errorCode,
            out string? errorMessage)
        {
            frame = default;
            info = default;
            consumed = 0;
            errorCode = null;
            errorMessage = null;

            if (buffer.Length < HeaderLength + TrailerLength)
            {
                return false;
            }

            if (!LooksLikeFrame(buffer))
            {
                info = new CraneFrameParseInfo(
                    Version: null,
                    Type: null,
                    Flags: null,
                    PayloadLength: null,
                    Seq: null,
                    TimestampMs: null,
                    Crc32Expected: null,
                    Crc32Actual: null);
                errorCode = "bad_magic";
                errorMessage = "Bad magic";
                consumed = 1; // 尝试向前滑动找下一帧
                return true;
            }

            var version = buffer[4];
            var type = (CraneMessageType)buffer[5];
            var flags = BinaryPrimitives.ReadUInt16LittleEndian(buffer.Slice(6, 2));
            var payloadLen = BinaryPrimitives.ReadInt32LittleEndian(buffer.Slice(8, 4));

            if (version != Version)
            {
                info = new CraneFrameParseInfo(
                    Version: version,
                    Type: type,
                    Flags: flags,
                    PayloadLength: payloadLen,
                    Seq: null,
                    TimestampMs: null,
                    Crc32Expected: null,
                    Crc32Actual: null);
                errorCode = "unsupported_version";
                errorMessage = $"Unsupported version: {version}";
                consumed = 4; // 跳过 magic
                return true;
            }

            if (payloadLen < 0 || payloadLen > maxPayloadBytes)
            {
                info = new CraneFrameParseInfo(
                    Version: version,
                    Type: type,
                    Flags: flags,
                    PayloadLength: payloadLen,
                    Seq: null,
                    TimestampMs: null,
                    Crc32Expected: null,
                    Crc32Actual: null);
                errorCode = "invalid_payload_length";
                errorMessage = $"Invalid payload length: {payloadLen}";
                consumed = 4;
                return true;
            }

            var totalLen = HeaderLength + payloadLen + TrailerLength;
            if (buffer.Length < totalLen)
            {
                return false;
            }

            var seq = BinaryPrimitives.ReadUInt32LittleEndian(buffer.Slice(12, 4));
            var ts = BinaryPrimitives.ReadInt64LittleEndian(buffer.Slice(16, 8));
            var payload = buffer.Slice(HeaderLength, payloadLen);
            var crcExpected = BinaryPrimitives.ReadUInt32LittleEndian(buffer.Slice(HeaderLength + payloadLen, 4));
            var crcActual = Crc32.Compute(buffer.Slice(4, (HeaderLength - 4) + payloadLen));
            if (crcActual != crcExpected)
            {
                info = new CraneFrameParseInfo(
                    Version: version,
                    Type: type,
                    Flags: flags,
                    PayloadLength: payloadLen,
                    Seq: seq,
                    TimestampMs: ts,
                    Crc32Expected: crcExpected,
                    Crc32Actual: crcActual);
                errorCode = "crc32_mismatch";
                errorMessage = "CRC32 mismatch";
                consumed = totalLen;
                return true;
            }

            frame = new CraneFrame(version, type, flags, payloadLen, seq, ts, payload.ToArray());
            info = new CraneFrameParseInfo(
                Version: version,
                Type: type,
                Flags: flags,
                PayloadLength: payloadLen,
                Seq: seq,
                TimestampMs: ts,
                Crc32Expected: crcExpected,
                Crc32Actual: crcActual);
            consumed = totalLen;
            return true;
        }
    }

    public readonly record struct CraneFrame(
        byte Version,
        CraneMessageType Type,
        ushort Flags,
        int PayloadLength,
        uint Seq,
        long TimestampMs,
        byte[] PayloadUtf8);

    public readonly record struct CraneFrameParseInfo(
        byte? Version,
        CraneMessageType? Type,
        ushort? Flags,
        int? PayloadLength,
        uint? Seq,
        long? TimestampMs,
        uint? Crc32Expected,
        uint? Crc32Actual);

    public enum CraneMessageType : byte
    {
        Hello = 1,
        HelloAck = 2,
        Data = 3,
        Ack = 4,
        Heartbeat = 5,
        HeartbeatAck = 6,
        Error = 7,
        StateQuery = 8,
        StateReply = 9,
        AlarmQuery = 10,
        AlarmQueryReply = 11,
        AlarmAcknowledge = 12,
        AlarmAcknowledgeReply = 13,
        AlarmDispose = 14,
        AlarmDisposeReply = 15
    }

    internal static class Crc32
    {
        private static readonly uint[] Table = CreateTable();

        public static uint Compute(ReadOnlySpan<byte> data)
        {
            uint crc = 0xFFFFFFFFu;
            foreach (var b in data)
            {
                crc = Table[(crc ^ b) & 0xFF] ^ (crc >> 8);
            }
            return ~crc;
        }

        private static uint[] CreateTable()
        {
            const uint poly = 0xEDB88320u;
            var table = new uint[256];
            for (uint i = 0; i < table.Length; i++)
            {
                uint c = i;
                for (int k = 0; k < 8; k++)
                {
                    c = (c & 1) != 0 ? (poly ^ (c >> 1)) : (c >> 1);
                }
                table[i] = c;
            }
            return table;
        }
    }
}

