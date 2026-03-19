using System.Buffers.Binary;
using System.Net.Security;
using System.Net.Sockets;
using System.Security.Authentication;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Text;
using System.Text.Json;

namespace CsmsClientDemo;

static class Crc32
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

static class Csms
{
    public const byte Version = 1;
    public static ReadOnlySpan<byte> Magic => "CSMS"u8;
    public const int HeaderLength = 4 + 1 + 1 + 2 + 4 + 4 + 8;
    public const int TrailerLength = 4;

    public enum Type : byte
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

    public static byte[] BuildFrame(Type type, uint seq, long timestampMs, string jsonPayload, ushort flags = 0)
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

        var crc = Crc32.Compute(buffer.AsSpan(4, (HeaderLength - 4) + len));
        BinaryPrimitives.WriteUInt32LittleEndian(buffer.AsSpan(HeaderLength + len, 4), crc);
        return buffer;
    }
}

static class Helpers
{
    public sealed record ParsedFrame(
        byte Version,
        byte MessageType,
        ushort Flags,
        int PayloadLength,
        uint Seq,
        long TimestampMs,
        string PayloadJson);

    public static bool TryParseFrame(ReadOnlySpan<byte> buffer, out ParsedFrame? frame)
    {
        frame = null;
        if (buffer.Length < Csms.HeaderLength + Csms.TrailerLength)
        {
            return false;
        }
        if (!(buffer[0] == Csms.Magic[0] && buffer[1] == Csms.Magic[1] && buffer[2] == Csms.Magic[2] && buffer[3] == Csms.Magic[3]))
        {
            return false;
        }

        var version = buffer[4];
        var type = buffer[5];
        var flags = BinaryPrimitives.ReadUInt16LittleEndian(buffer.Slice(6, 2));
        var payloadLen = BinaryPrimitives.ReadInt32LittleEndian(buffer.Slice(8, 4));
        if (payloadLen < 0 || buffer.Length < Csms.HeaderLength + payloadLen + Csms.TrailerLength)
        {
            return false;
        }
        var seq = BinaryPrimitives.ReadUInt32LittleEndian(buffer.Slice(12, 4));
        var ts = BinaryPrimitives.ReadInt64LittleEndian(buffer.Slice(16, 8));
        var payload = buffer.Slice(Csms.HeaderLength, payloadLen);
        var crcExpected = BinaryPrimitives.ReadUInt32LittleEndian(buffer.Slice(Csms.HeaderLength + payloadLen, 4));
        var crcActual = Crc32.Compute(buffer.Slice(4, (Csms.HeaderLength - 4) + payloadLen));
        if (crcExpected != crcActual)
        {
            return false;
        }

        frame = new ParsedFrame(
            Version: version,
            MessageType: type,
            Flags: flags,
            PayloadLength: payloadLen,
            Seq: seq,
            TimestampMs: ts,
            PayloadJson: Encoding.UTF8.GetString(payload));
        return true;
    }

    public static string HmacHello(string deviceId, string clientVersion, string nonce, uint seq, long timestampMs, string secret)
    {
        var input = $"{deviceId}\n{clientVersion}\n{nonce}\n{seq}\n{timestampMs}";
        using var hmac = new HMACSHA256(Encoding.UTF8.GetBytes(secret));
        var bytes = hmac.ComputeHash(Encoding.UTF8.GetBytes(input));
        return Convert.ToBase64String(bytes);
    }

    public static async Task<Stream> ConnectAsync(string host, int port, bool tls)
    {
        var client = new TcpClient();
        await client.ConnectAsync(host, port);
        var net = client.GetStream();
        if (!tls)
        {
            return net;
        }

        var ssl = new SslStream(net, leaveInnerStreamOpen: false, (sender, cert, chain, errors) => true);
        await ssl.AuthenticateAsClientAsync(new SslClientAuthenticationOptions
        {
            TargetHost = host,
            EnabledSslProtocols = SslProtocols.Tls12 | SslProtocols.Tls13,
            CertificateRevocationCheckMode = X509RevocationMode.NoCheck
        });
        return ssl;
    }

    public static async Task SendAsync(Stream s, byte[] frame, CancellationToken ct)
    {
        await s.WriteAsync(frame, ct);
        await s.FlushAsync(ct);
    }

    public static async Task<byte[]> ReadSomeAsync(Stream s, CancellationToken ct)
    {
        var buf = new byte[4096];
        var n = await s.ReadAsync(buf, ct);
        if (n <= 0) return Array.Empty<byte>();
        return buf.AsSpan(0, n).ToArray();
    }

    public static void PrintBytes(string title, byte[] bytes)
    {
        Console.WriteLine($"--- {title} ({bytes.Length} bytes) ---");
        Console.WriteLine(BitConverter.ToString(bytes).Replace("-", ""));
    }

    public static void Usage()
    {
        Console.WriteLine("""
Usage:
  dotnet run --project tools/CsmsClientDemo -- --host 127.0.0.1 --port 9000 [--tls]
    --deviceId demo-device-1 --secret change-me
    [--print hex|json]

Commands (set --cmd):
  hello
  data
  state
  alarm-query
  alarm-ack --alarmId <id> [--op <name>]
  alarm-dispose --alarmId <id> [--op <name>] [--note <text>]

Examples:
  dotnet run --project tools/CsmsClientDemo -- --host 127.0.0.1 --port 9000 --deviceId demo-device-1 --secret change-me --cmd hello
  dotnet run --project tools/CsmsClientDemo -- --host 127.0.0.1 --port 9000 --deviceId demo-device-1 --secret change-me --cmd data
  dotnet run --project tools/CsmsClientDemo -- --host 127.0.0.1 --port 9000 --deviceId demo-device-1 --secret change-me --cmd state
""");
    }
}

internal static class Program
{
    public static async Task Main(string[] args)
    {
        var argsList = args.ToList();
        string Get(string name, string def = "")
        {
            var idx = argsList.IndexOf(name);
            if (idx < 0 || idx + 1 >= argsList.Count) return def;
            return argsList[idx + 1];
        }
        bool Has(string name) => argsList.Contains(name);

        var host = Get("--host", "127.0.0.1");
        var port = int.TryParse(Get("--port", "9000"), out var p) ? p : 9000;
        var tls = Has("--tls");
        var deviceId = Get("--deviceId", "");
        var secret = Get("--secret", "");
        var cmd = Get("--cmd", "hello");
        var alarmId = Get("--alarmId", "");
        var op = Get("--op", "");
        var note = Get("--note", "");
        var print = Get("--print", "hex");

        if (string.IsNullOrWhiteSpace(deviceId) || string.IsNullOrWhiteSpace(secret))
        {
            Helpers.Usage();
            return;
        }

        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        await using var stream = await Helpers.ConnectAsync(host, port, tls);

        uint seq = 1;
        long ts = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();

        if (cmd is "hello")
        {
            var nonce = Guid.NewGuid().ToString("N");
            var clientVersion = "CsmsClientDemo/1";
            var sig = Helpers.HmacHello(deviceId, clientVersion, nonce, seq, ts, secret);
            var payload = JsonSerializer.Serialize(new { deviceId, clientVersion, nonce, signature = sig });
            await Helpers.SendAsync(stream, Csms.BuildFrame(Csms.Type.Hello, seq, ts, payload), cts.Token);
            var resp = await Helpers.ReadSomeAsync(stream, cts.Token);
            Print("HelloAck/Resp", resp, print);
            return;
        }

        // For other commands, do HELLO first (basic demo).
        {
            var nonce = Guid.NewGuid().ToString("N");
            var clientVersion = "CsmsClientDemo/1";
            var sig = Helpers.HmacHello(deviceId, clientVersion, nonce, seq, ts, secret);
            var payload = JsonSerializer.Serialize(new { deviceId, clientVersion, nonce, signature = sig });
            await Helpers.SendAsync(stream, Csms.BuildFrame(Csms.Type.Hello, seq, ts, payload), cts.Token);
            _ = await Helpers.ReadSomeAsync(stream, cts.Token);
            seq++;
            ts = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
        }

        switch (cmd)
        {
            case "data":
            {
                var payload = JsonSerializer.Serialize(new
                {
                    deviceId,
                    craneType = "Tower",
                    weight = 1.23,
                    height = 4.56,
                    windSpeed = 2.5,
                    operatorId = "op-demo-001",
                    operationId = "ACT260319-MT-0001",
                    mechanismName = "MainTrolley",
                    sources = new[]
                    {
                        new { source = "RatedLoadLimiter", present = true, description = "demo" },
                        new { source = "WindSpeedSensor", present = true, description = "demo" },
                        new { source = "HoistBrakeController", present = false, description = "demo" }
                    },
                    parameters = new[]
                    {
                        new { parameter = "ActualLoad", value = 1.23, unit = "t" },
                        new { parameter = "LiftingHeight", value = 4.56, unit = "m" },
                        new { parameter = "WindSpeed", value = 2.5, unit = "m/s" }
                    },
                    statuses = new[]
                    {
                        new { status = "EmergencyStop", active = false, description = "demo" },
                        new { status = "SystemFault", active = false, description = "demo" },
                        new { status = "HoistBrake", active = false, description = "demo" }
                    }
                });
                await Helpers.SendAsync(stream, Csms.BuildFrame(Csms.Type.Data, seq, ts, payload), cts.Token);
                var resp = await Helpers.ReadSomeAsync(stream, cts.Token);
                Print("Ack/Resp", resp, print);
                break;
            }
            case "state":
            {
                var payload = JsonSerializer.Serialize(new { deviceId });
                await Helpers.SendAsync(stream, Csms.BuildFrame(Csms.Type.StateQuery, seq, ts, payload), cts.Token);
                var resp = await Helpers.ReadSomeAsync(stream, cts.Token);
                Print("StateReply/Resp", resp, print);
                break;
            }
            case "alarm-query":
            {
                var payload = JsonSerializer.Serialize(new { deviceId });
                await Helpers.SendAsync(stream, Csms.BuildFrame(Csms.Type.AlarmQuery, seq, ts, payload), cts.Token);
                var resp = await Helpers.ReadSomeAsync(stream, cts.Token);
                Print("AlarmQueryReply/Resp", resp, print);
                break;
            }
            case "alarm-ack":
            {
                if (string.IsNullOrWhiteSpace(alarmId)) { Console.WriteLine("--alarmId required"); return; }
                var payload = JsonSerializer.Serialize(new { alarmId, @operator = string.IsNullOrWhiteSpace(op) ? null : op });
                await Helpers.SendAsync(stream, Csms.BuildFrame(Csms.Type.AlarmAcknowledge, seq, ts, payload), cts.Token);
                var resp = await Helpers.ReadSomeAsync(stream, cts.Token);
                Print("AlarmAcknowledgeReply/Resp", resp, print);
                break;
            }
            case "alarm-dispose":
            {
                if (string.IsNullOrWhiteSpace(alarmId)) { Console.WriteLine("--alarmId required"); return; }
                var payload = JsonSerializer.Serialize(new { alarmId, @operator = string.IsNullOrWhiteSpace(op) ? null : op, note = string.IsNullOrWhiteSpace(note) ? null : note });
                await Helpers.SendAsync(stream, Csms.BuildFrame(Csms.Type.AlarmDispose, seq, ts, payload), cts.Token);
                var resp = await Helpers.ReadSomeAsync(stream, cts.Token);
                Print("AlarmDisposeReply/Resp", resp, print);
                break;
            }
            default:
                Helpers.Usage();
                break;
        }
    }

    private static void Print(string title, byte[] bytes, string mode)
    {
        if (string.Equals(mode, "json", StringComparison.OrdinalIgnoreCase) && Helpers.TryParseFrame(bytes, out var frame) && frame != null)
        {
            Console.WriteLine($"--- {title} (type={frame.MessageType}, seq={frame.Seq}) ---");
            Console.WriteLine(frame.PayloadJson);
            return;
        }

        Helpers.PrintBytes(title, bytes);
    }
}

