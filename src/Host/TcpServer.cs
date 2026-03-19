using System.Collections.Concurrent;
using System.Net;
using System.Net.Security;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Security.Authentication;
using System.Security.Cryptography.X509Certificates;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using CraneService.Core.Models;
using CraneService.Protocol;
using CraneService.Application.Monitoring;
using CraneService.Services;
using Microsoft.Extensions.Options;

namespace CraneService
{
    /// <summary>
    /// TCP 服务器，监听配置端口，接收 JSON 数据并交由业务层处理。
    /// </summary>
    public class TcpServer
    {
        private readonly ILogger<TcpServer> _logger;
        private readonly IDeviceDataService _deviceDataService;
        private readonly Application.Storage.IDataStore _dataStore;
        private readonly IProtocolErrorStatsCollector _errorStats;
        private readonly Application.Storage.IDeviceStateReader _deviceStateReader;
        private readonly IAlarmService _alarmService;
        private readonly int _port;
        private readonly ProtocolOptions _protocolOptions;
        private readonly AuthOptions _authOptions;
        private readonly IDeviceSecretProvider _deviceSecretProvider;
        private readonly TlsOptions _tlsOptions;

        private TcpListener? _listener;
        private readonly ConcurrentBag<TcpClient> _clients = new();
        private CancellationTokenSource? _internalCts;

        public TcpServer(
            ILogger<TcpServer> logger,
            IDeviceDataService deviceDataService,
            Application.Storage.IDataStore dataStore,
            IProtocolErrorStatsCollector errorStats,
            Application.Storage.IDeviceStateReader deviceStateReader,
           IAlarmService alarmService,
            IOptions<TcpServerOptions> options,
            IOptions<ProtocolOptions> protocolOptions,
            IOptions<AuthOptions> authOptions,
            IDeviceSecretProvider deviceSecretProvider,
            IOptions<TlsOptions> tlsOptions)
        {
            _logger = logger;
            _deviceDataService = deviceDataService;
            _dataStore = dataStore;
            _errorStats = errorStats;
            _deviceStateReader = deviceStateReader;
            _alarmService = alarmService;
            _port = options.Value.Port > 0 ? options.Value.Port : 9000;
            _protocolOptions = protocolOptions.Value;
            _authOptions = authOptions.Value;
            _deviceSecretProvider = deviceSecretProvider;
            _tlsOptions = tlsOptions.Value;
        }

        /// <summary>
        /// 启动 TCP 服务器。
        /// </summary>
        public Task StartAsync(CancellationToken externalToken)
        {
            if (_listener != null)
            {
                _logger.LogWarning("TcpServer already started.");
                return Task.CompletedTask;
            }

            _listener = new TcpListener(IPAddress.Any, _port);
            _listener.Start();

            _internalCts = CancellationTokenSource.CreateLinkedTokenSource(externalToken);
            var token = _internalCts.Token;

            _logger.LogInformation("TcpServer listening on port {Port}.", _port);

            _ = Task.Run(() => AcceptLoopAsync(token), token);

            return Task.CompletedTask;
        }

        /// <summary>
        /// 停止 TCP 服务器。
        /// </summary>
        public Task StopAsync()
        {
            try
            {
                _internalCts?.Cancel();
            }
            catch
            {
                // ignore
            }

            try
            {
                _listener?.Stop();
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error stopping TcpListener.");
            }

            foreach (var client in _clients)
            {
                try
                {
                    client.Close();
                    client.Dispose();
                }
                catch
                {
                    // ignore
                }
            }

            _logger.LogInformation("TcpServer stopped.");

            return Task.CompletedTask;
        }

        private async Task AcceptLoopAsync(CancellationToken token)
        {
            if (_listener == null)
            {
                _logger.LogError("TcpListener not initialized.");
                return;
            }

            while (!token.IsCancellationRequested)
            {
                TcpClient? client = null;
                try
                {
                    client = await _listener.AcceptTcpClientAsync(token);
                    _clients.Add(client);

                    _logger.LogInformation("Client connected from {EndPoint}.", client.Client.RemoteEndPoint);

                    _ = Task.Run(() => HandleClientAsync(client, token), token);
                }
                catch (OperationCanceledException)
                {
                    break;
                }
                catch (ObjectDisposedException)
                {
                    break;
                }
                catch (Exception ex)
                {
                    _logger.LogError(ex, "Error accepting client.");
                    client?.Close();
                }
            }

            _logger.LogInformation("Accept loop exited.");
        }

        private async Task HandleClientAsync(TcpClient client, CancellationToken token)
        {
            using (client)
            {
                Stream? stream = null;

                try
                {
                    stream = await CreateStreamAsync(client);
                    var buffer = new byte[4096];
                    var textBuilder = new StringBuilder(); // 兼容旧的“换行 JSON”模式
                    var frameAccumulator = new FrameAccumulator(); // 帧协议缓冲区

                    var session = new ClientSession();
                    session.RemoteEndPoint = client.Client.RemoteEndPoint?.ToString();
                    var connectedAtUtc = DateTimeOffset.UtcNow;

                    _ = _dataStore.AppendEventAsync(
                        eventType: "session_connected",
                        message: $"remoteEndPoint={session.RemoteEndPoint}",
                        occurredAt: connectedAtUtc,
                        metadata: new Application.Storage.IngestionMetadata
                        {
                            RemoteEndPoint = session.RemoteEndPoint,
                            Mode = _protocolOptions.EnableFramedProtocol ? "framed" : "text"
                        },
                        cancellationToken: token);

                    while (!token.IsCancellationRequested && client.Connected)
                    {
                        var readTimeout = GetReadTimeout(session, connectedAtUtc);
                        int bytesRead = await ReadWithTimeoutAsync(stream, buffer, readTimeout, token);
                        if (bytesRead == 0)
                        {
                            _logger.LogInformation("Client disconnected: {EndPoint}.", client.Client.RemoteEndPoint);
                            break;
                        }

                        if (_protocolOptions.EnableFramedProtocol)
                        {
                            // 先尝试按帧协议处理（二进制），如果不满足 magic 再回退到文本模式
                            await ConsumeAsFramesOrFallbackAsync(stream, buffer.AsMemory(0, bytesRead), frameAccumulator, textBuilder, session, token);
                        }
                        else
                        {
                            // 仅文本模式
                            await ConsumeAsTextLinesAsync(stream, buffer.AsMemory(0, bytesRead), textBuilder, session, token);
                        }
                    }
                }
                catch (OperationCanceledException)
                {
                    // 正常取消
                }
                catch (TimeoutException)
                {
                    _logger.LogWarning("Client read timeout, disconnecting: {EndPoint}.", client.Client.RemoteEndPoint);
                }
                catch (Exception ex)
                {
                    _logger.LogError(ex, "Error handling client {EndPoint}.", client.Client.RemoteEndPoint);
                }
                finally
                {
                    var disconnectedAt = DateTimeOffset.UtcNow;
                    _ = _dataStore.AppendEventAsync(
                        eventType: "session_disconnected",
                        message: $"remoteEndPoint={client.Client.RemoteEndPoint}",
                        occurredAt: disconnectedAt,
                        metadata: new Application.Storage.IngestionMetadata
                        {
                            DeviceId = null,
                            RemoteEndPoint = client.Client.RemoteEndPoint?.ToString(),
                            Mode = _protocolOptions.EnableFramedProtocol ? "framed" : "text"
                        },
                        cancellationToken: token);

                    try
                    {
                        stream?.Close();
                    }
                    catch
                    {
                        // ignore
                    }
                }
            }
        }

        private async Task<Stream> CreateStreamAsync(TcpClient client)
        {
            var net = client.GetStream();
            if (!_tlsOptions.Enabled)
            {
                return net;
            }

            if (string.IsNullOrWhiteSpace(_tlsOptions.CertificatePath))
            {
                throw new InvalidOperationException("TLS is enabled but CertificatePath is empty.");
            }

            var cert = string.IsNullOrWhiteSpace(_tlsOptions.CertificatePassword)
                ? X509CertificateLoader.LoadPkcs12FromFile(_tlsOptions.CertificatePath, password: null)
                : X509CertificateLoader.LoadPkcs12FromFile(_tlsOptions.CertificatePath, _tlsOptions.CertificatePassword);

            var ssl = new SslStream(net, leaveInnerStreamOpen: false);
            await ssl.AuthenticateAsServerAsync(
                serverCertificate: cert,
                clientCertificateRequired: false,
                enabledSslProtocols: SslProtocols.Tls12 | SslProtocols.Tls13,
                checkCertificateRevocation: false);
            return ssl;
        }

        private async Task<bool> ProcessJsonLineAsync(string jsonLine, string? remoteEndPoint, CancellationToken token)
        {
            try
            {
                var options = new JsonSerializerOptions
                {
                    PropertyNameCaseInsensitive = true
                };
                options.Converters.Add(new JsonStringEnumConverter());

                var data = JsonSerializer.Deserialize<DeviceData>(jsonLine, options);
                if (data == null)
                {
                    _logger.LogWarning("Received invalid JSON: {Json}", jsonLine);
                    return false;
                }

                _logger.LogInformation(
                    "Received data from device {DeviceId}: weight={Weight}, height={Height}, windSpeed={WindSpeed}",
                    data.DeviceId, data.Weight, data.Height, data.WindSpeed);

                var metadata = new Application.Storage.IngestionMetadata
                {
                    Mode = "text",
                    RemoteEndPoint = remoteEndPoint
                };
                await _deviceDataService.HandleAsync(data, metadata, token);
                return true;
            }
            catch (JsonException jex)
            {
                _logger.LogWarning(jex, "Failed to parse JSON: {Json}", jsonLine);
                return false;
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Unexpected error processing JSON line: {Json}", jsonLine);
                return false;
            }
        }

        private async Task ConsumeAsFramesOrFallbackAsync(
            Stream stream,
            ReadOnlyMemory<byte> chunk,
            FrameAccumulator frameAccumulator,
            StringBuilder textBuilder,
            ClientSession session,
            CancellationToken token)
        {
            frameAccumulator.Append(chunk.Span);

            // 如果当前缓冲区看起来不像帧（magic 不匹配），回退到文本处理
            var current = frameAccumulator.AsSpan();
            if (current.Length > 0 && !CraneProtocol.LooksLikeFrame(current))
            {
                await ConsumeAsTextLinesAsync(stream, current.ToArray(), textBuilder, session, token);
                frameAccumulator.Clear();
                return;
            }

            // 尝试解析尽可能多的完整帧
            int offset = 0;
            while (true)
            {
                var span = frameAccumulator.AsSpan().Slice(offset);
                if (!CraneProtocol.TryParseFrame(
                        span,
                        _protocolOptions.MaxPayloadBytes,
                        out var frame,
                        out var info,
                        out var consumed,
                        out var errorCode,
                        out var errorMessage))
                {
                    break; // 需要更多数据
                }

                if (errorCode != null)
                {
                    _logger.LogWarning("Protocol frame error: {Code} {Message}", errorCode, errorMessage);
                    _errorStats.Increment(errorCode, session.DeviceId, session.RemoteEndPoint);

                    var meta = new Application.Storage.IngestionMetadata
                    {
                        DeviceId = session.DeviceId,
                        Seq = info.Seq,
                        DeviceTimestampUnixMs = info.TimestampMs,
                        RemoteEndPoint = session.RemoteEndPoint,
                        Mode = "framed",
                        ProtocolVersion = info.Version,
                        FrameType = info.Type?.ToString(),
                        Flags = info.Flags,
                        PayloadLength = info.PayloadLength,
                        Crc32Expected = info.Crc32Expected,
                        Crc32Actual = info.Crc32Actual,
                        Crc32Ok = info.Crc32Expected.HasValue && info.Crc32Actual.HasValue
                            ? info.Crc32Expected.Value == info.Crc32Actual.Value
                            : null,
                        ErrorCode = errorCode,
                        ErrorMessage = errorMessage
                    };

                    _ = _dataStore.AppendEventAsync(
                        eventType: "protocol_frame_error",
                        message: $"{errorCode}: {errorMessage}",
                        occurredAt: DateTimeOffset.UtcNow,
                        metadata: meta,
                        cancellationToken: token);

                    // 错误帧：如果 consumed>0 则丢弃相应字节继续
                    offset += Math.Max(consumed, 1);
                    continue;
                }

                offset += consumed;
                await HandleFrameAsync(stream, frame, session, token);
            }

            // 保留未消费部分
            frameAccumulator.Consume(offset);
        }

        private async Task ConsumeAsTextLinesAsync(
            Stream stream,
            ReadOnlyMemory<byte> chunk,
            StringBuilder textBuilder,
            ClientSession? session,
            CancellationToken token)
        {
            var text = Encoding.UTF8.GetString(chunk.Span);
            textBuilder.Append(text);

            while (true)
            {
                var fullText = textBuilder.ToString();
                var newlineIndex = fullText.IndexOf('\n');
                if (newlineIndex < 0)
                {
                    break;
                }

                var line = fullText[..newlineIndex].Trim('\r', '\n', ' ');
                textBuilder.Remove(0, newlineIndex + 1);

                if (string.IsNullOrWhiteSpace(line))
                {
                    continue;
                }

                var ok = await ProcessJsonLineAsync(line, session?.RemoteEndPoint, token);

                // 文本模式回包：只有落库成功才回 ok
                var replyJson = ok ? "{\"status\":\"ok\"}\n" : "{\"status\":\"error\"}\n";
                var replyBytes = Encoding.UTF8.GetBytes(replyJson);
                await stream.WriteAsync(replyBytes, 0, replyBytes.Length, token);
            }
        }

        private async Task HandleFrameAsync(Stream stream, CraneFrame frame, ClientSession session, CancellationToken token)
        {
            var payloadJson = Encoding.UTF8.GetString(frame.PayloadUtf8);

            // RequireHello：先收到 Hello 才接受 Data
            if (_protocolOptions.RequireHello && !session.HelloReceived && frame.Type != CraneMessageType.Hello)
            {
                await SendErrorAsync(stream, frame.Seq, "hello_required", "HELLO is required before other messages.", session, frame, token);
                return;
            }

            switch (frame.Type)
            {
                case CraneMessageType.Hello:
                {
                    var hello = JsonSerializer.Deserialize<HelloMessage>(payloadJson, new JsonSerializerOptions { PropertyNameCaseInsensitive = true });
                    if (hello == null || string.IsNullOrWhiteSpace(hello.DeviceId))
                    {
                        await SendErrorAsync(stream, frame.Seq, "bad_hello", "Invalid HELLO payload.", session, frame, token);
                        return;
                    }

                    if (_authOptions.Enabled)
                    {
                        var activeSecrets = _deviceSecretProvider.GetActiveSecrets(hello.DeviceId, DateTimeOffset.UtcNow);
                        if (activeSecrets.Count == 0)
                        {
                            await SendErrorAsync(stream, frame.Seq, "device_not_allowed", "DeviceId is not in whitelist.", session, frame, token);
                            return;
                        }

                        if (_authOptions.RequireSignedHello)
                        {
                            if (string.IsNullOrWhiteSpace(hello.Nonce) || string.IsNullOrWhiteSpace(hello.Signature))
                            {
                                await SendErrorAsync(stream, frame.Seq, "hello_signature_required", "HELLO signature is required.", session, frame, token);
                                return;
                            }

                            var ok = activeSecrets.Any(secret => VerifyHelloSignature(hello, frame.Seq, frame.TimestampMs, secret));
                            if (!ok)
                            {
                                await SendErrorAsync(stream, frame.Seq, "bad_hello_signature", "HELLO signature mismatch.", session, frame, token);
                                return;
                            }
                        }
                    }

                    // 幂等：重复 HELLO 直接重发 HelloAck
                    if (session.HelloReceived)
                    {
                        if (session.LastHelloAckBytes.Length > 0)
                        {
                            await SendBytesAsync(stream, session.LastHelloAckBytes, token);
                            return;
                        }
                    }

                    session.DeviceId = hello.DeviceId;
                    session.HelloReceived = true;
                    session.ClientVersion = hello.ClientVersion;

                    var helloMeta = new Application.Storage.IngestionMetadata
                    {
                        DeviceId = session.DeviceId,
                        Seq = frame.Seq,
                        DeviceTimestampUnixMs = frame.TimestampMs,
                        RemoteEndPoint = session.RemoteEndPoint,
                        Mode = "framed",
                        ProtocolVersion = frame.Version,
                        FrameType = frame.Type.ToString(),
                        Flags = frame.Flags,
                        PayloadLength = frame.PayloadLength,
                        Crc32Ok = true,
                        ClientVersion = hello.ClientVersion
                    };
                    _ = _dataStore.AppendEventAsync(
                        eventType: "hello_received",
                        message: $"deviceId={session.DeviceId}, clientVersion={hello.ClientVersion}",
                        occurredAt: DateTimeOffset.UtcNow,
                        metadata: helloMeta,
                        cancellationToken: token);

                    var ack = new HelloAckMessage { Status = "ok", ServerVersion = "CraneService/1" };
                    var ackJson = JsonSerializer.Serialize(ack);
                    session.LastHelloAckBytes = BuildFrameBytes(CraneMessageType.HelloAck, frame.Seq, ackJson);

                    _ = _dataStore.AppendEventAsync(
                        eventType: "protocol_response_sent",
                        message: "type=HelloAck",
                        occurredAt: DateTimeOffset.UtcNow,
                        metadata: helloMeta,
                        cancellationToken: token);

                    await SendBytesAsync(stream, session.LastHelloAckBytes, token);
                    return;
                }
                case CraneMessageType.Heartbeat:
                {
                    // 心跳也按序号幂等：重复心跳返回同样的 HeartbeatAck
                    if (session.LastHeartbeatAckSeq == frame.Seq && session.LastHeartbeatAckBytes.Length > 0)
                    {
                        await SendBytesAsync(stream, session.LastHeartbeatAckBytes, token);
                        return;
                    }

                    session.LastHeartbeatAckSeq = frame.Seq;
                    session.LastHeartbeatAckBytes = BuildFrameBytes(CraneMessageType.HeartbeatAck, frame.Seq, "{\"status\":\"ok\"}");

                    _ = _dataStore.AppendEventAsync(
                        eventType: "protocol_response_sent",
                        message: "type=HeartbeatAck",
                        occurredAt: DateTimeOffset.UtcNow,
                        metadata: new Application.Storage.IngestionMetadata
                        {
                            DeviceId = session.DeviceId,
                            Seq = frame.Seq,
                            DeviceTimestampUnixMs = frame.TimestampMs,
                            RemoteEndPoint = session.RemoteEndPoint,
                            Mode = "framed",
                            ProtocolVersion = frame.Version,
                            FrameType = frame.Type.ToString(),
                            Flags = frame.Flags,
                            PayloadLength = frame.PayloadLength,
                            Crc32Ok = true,
                            ClientVersion = session.ClientVersion
                        },
                        cancellationToken: token);

                    await SendBytesAsync(stream, session.LastHeartbeatAckBytes, token);
                    return;
                }
                case CraneMessageType.Data:
                {
                    // 幂等：如果收到重复 Seq，则直接重发上一次 ACK（不重复执行业务）
                    if (session.LastAckBytes.Length > 0 && session.LastAckSeq == frame.Seq)
                    {
                        await SendBytesAsync(stream, session.LastAckBytes, token);
                        return;
                    }

                    // 旧序号：拒绝（避免乱序导致重复写入）
                    if (session.HasProcessedAnyData && frame.Seq < session.LastAckSeq)
                    {
                        await SendErrorAsync(stream, frame.Seq, "stale_seq", $"Seq {frame.Seq} is older than last processed seq {session.LastAckSeq}.", session, frame, token);
                        return;
                    }

                    // Data 的 payload 采用与原有 JSON 一致的字段集合，便于兼容
                    var jsonOptions = new JsonSerializerOptions { PropertyNameCaseInsensitive = true };
                    jsonOptions.Converters.Add(new JsonStringEnumConverter());
                    var data = JsonSerializer.Deserialize<DeviceData>(payloadJson, jsonOptions);
                    if (data == null)
                    {
                        await SendErrorAsync(stream, frame.Seq, "bad_data", "Invalid DATA payload.", session, frame, token);
                        return;
                    }

                    // 如果 HELLO 声明过 deviceId，则以 HELLO 为准（可选策略）
                    if (!string.IsNullOrWhiteSpace(session.DeviceId))
                    {
                        data.DeviceId = session.DeviceId;
                    }

                    var metadata = new Application.Storage.IngestionMetadata
                    {
                        DeviceId = data.DeviceId,
                        Seq = frame.Seq,
                        DeviceTimestampUnixMs = frame.TimestampMs,
                        Mode = "framed",
                        ProtocolVersion = frame.Version,
                        RemoteEndPoint = session.RemoteEndPoint,
                        FrameType = frame.Type.ToString(),
                        Flags = frame.Flags,
                        PayloadLength = frame.PayloadLength,
                        Crc32Ok = true,
                        OperatorId = data.OperatorId,
                        OperationId = data.OperationId,
                        MechanismName = data.MechanismName
                    };

                    try
                    {
                        await _deviceDataService.HandleAsync(data, metadata, token);
                    }
                    catch (Exception ex)
                    {
                        _logger.LogError(ex, "Device data handling failed, not sending ACK. deviceId={DeviceId}, seq={Seq}", data.DeviceId, frame.Seq);

                        _ = _dataStore.AppendEventAsync(
                            eventType: "store_failed",
                            message: $"deviceId={data.DeviceId}, seq={frame.Seq}, error={ex.GetType().Name}: {ex.Message}",
                            occurredAt: DateTimeOffset.UtcNow,
                            metadata: new Application.Storage.IngestionMetadata
                            {
                                DeviceId = data.DeviceId,
                                Seq = frame.Seq,
                                DeviceTimestampUnixMs = frame.TimestampMs,
                                RemoteEndPoint = session.RemoteEndPoint,
                                Mode = "framed",
                                ProtocolVersion = frame.Version,
                                FrameType = frame.Type.ToString(),
                                Flags = frame.Flags,
                                PayloadLength = frame.PayloadLength,
                                Crc32Ok = true,
                                ErrorCode = "store_failed",
                                ErrorMessage = ex.ToString(),
                                ClientVersion = session.ClientVersion,
                                OperatorId = data.OperatorId,
                                OperationId = data.OperationId,
                                MechanismName = data.MechanismName
                            },
                            cancellationToken: token);

                        await SendErrorAsync(stream, frame.Seq, "store_failed", "Failed to persist data, ACK not sent.", session, frame, token);
                        return;
                    }

                    var ack = new AckMessage { Status = "ok", Seq = frame.Seq };
                    var ackJson = JsonSerializer.Serialize(ack);

                    session.HasProcessedAnyData = true;
                    session.LastAckSeq = frame.Seq;
                    session.LastAckBytes = BuildFrameBytes(CraneMessageType.Ack, frame.Seq, ackJson);

                    _ = _dataStore.AppendEventAsync(
                        eventType: "protocol_response_sent",
                        message: "type=Ack",
                        occurredAt: DateTimeOffset.UtcNow,
                        metadata: metadata,
                        cancellationToken: token);

                    await SendBytesAsync(stream, session.LastAckBytes, token);
                    return;
                }
                case CraneMessageType.StateQuery:
                {
                    var req = JsonSerializer.Deserialize<StateQueryMessage>(
                        payloadJson,
                        new JsonSerializerOptions { PropertyNameCaseInsensitive = true });

                    var deviceId = !string.IsNullOrWhiteSpace(req?.DeviceId) ? req.DeviceId : session.DeviceId;
                    if (string.IsNullOrWhiteSpace(deviceId))
                    {
                        await SendErrorAsync(stream, frame.Seq, "bad_state_query", "DeviceId is required.", session, frame, token);
                        return;
                    }

                    var lastSeq = await _deviceStateReader.GetLastSeqAsync(deviceId, token);
                    var reply = new StateReplyMessage { Status = "ok", DeviceId = deviceId, LastSeq = lastSeq };
                    var replyJson = JsonSerializer.Serialize(reply);
                    var replyBytes = BuildFrameBytes(CraneMessageType.StateReply, frame.Seq, replyJson);

                    var meta = new Application.Storage.IngestionMetadata
                    {
                        DeviceId = deviceId,
                        Seq = frame.Seq,
                        DeviceTimestampUnixMs = frame.TimestampMs,
                        RemoteEndPoint = session.RemoteEndPoint,
                        Mode = "framed",
                        ProtocolVersion = frame.Version,
                        FrameType = frame.Type.ToString(),
                        Flags = frame.Flags,
                        PayloadLength = frame.PayloadLength,
                        Crc32Ok = true,
                        ClientVersion = session.ClientVersion
                    };

                    _ = _dataStore.AppendEventAsync(
                        eventType: "protocol_response_sent",
                        message: $"type=StateReply, deviceId={deviceId}, lastSeq={lastSeq}",
                        occurredAt: DateTimeOffset.UtcNow,
                        metadata: meta,
                        cancellationToken: token);

                    await SendBytesAsync(stream, replyBytes, token);
                    return;
                }
                case CraneMessageType.AlarmQuery:
                {
                    var req = JsonSerializer.Deserialize<AlarmQueryMessage>(
                        payloadJson,
                        new JsonSerializerOptions { PropertyNameCaseInsensitive = true });

                    var deviceId = !string.IsNullOrWhiteSpace(req?.DeviceId) ? req.DeviceId : session.DeviceId;
                    if (string.IsNullOrWhiteSpace(deviceId))
                    {
                        await SendErrorAsync(stream, frame.Seq, "bad_alarm_query", "DeviceId is required.", session, frame, token);
                        return;
                    }

                    var alarms = await _alarmService.QueryActiveAsync(deviceId, token);
                    var dto = alarms.Select(a => new AlarmStateDto
                    {
                        AlarmId = a.AlarmId,
                        DeviceId = a.DeviceId,
                        AlarmType = a.AlarmType,
                        Level = a.Level.ToString(),
                        State = a.State.ToString(),
                        FirstTriggeredUnixMs = a.FirstTriggeredUtc.ToUnixTimeMilliseconds(),
                        LastUpdatedUnixMs = a.LastUpdatedUtc.ToUnixTimeMilliseconds(),
                        ClearedUnixMs = a.ClearedUtc?.ToUnixTimeMilliseconds(),
                        AcknowledgedUnixMs = a.AcknowledgedUtc?.ToUnixTimeMilliseconds(),
                        AcknowledgedBy = a.AcknowledgedBy,
                        DisposedUnixMs = a.DisposedUtc?.ToUnixTimeMilliseconds(),
                        DisposedBy = a.DisposedBy,
                        LastMessage = a.LastMessage
                    }).ToArray();

                    var reply = new AlarmQueryReplyMessage { Status = "ok", DeviceId = deviceId, Alarms = dto };
                    var replyJson = JsonSerializer.Serialize(reply);
                    var replyBytes = BuildFrameBytes(CraneMessageType.AlarmQueryReply, frame.Seq, replyJson);

                    _ = _dataStore.AppendEventAsync(
                        eventType: "protocol_response_sent",
                        message: $"type=AlarmQueryReply, deviceId={deviceId}, count={dto.Length}",
                        occurredAt: DateTimeOffset.UtcNow,
                        metadata: new Application.Storage.IngestionMetadata
                        {
                            DeviceId = deviceId,
                            Seq = frame.Seq,
                            DeviceTimestampUnixMs = frame.TimestampMs,
                            RemoteEndPoint = session.RemoteEndPoint,
                            Mode = "framed",
                            ProtocolVersion = frame.Version,
                            FrameType = frame.Type.ToString(),
                            Flags = frame.Flags,
                            PayloadLength = frame.PayloadLength,
                            Crc32Ok = true,
                            ClientVersion = session.ClientVersion
                        },
                        cancellationToken: token);

                    await SendBytesAsync(stream, replyBytes, token);
                    return;
                }
                case CraneMessageType.AlarmAcknowledge:
                {
                    var req = JsonSerializer.Deserialize<AlarmAcknowledgeMessage>(
                        payloadJson,
                        new JsonSerializerOptions { PropertyNameCaseInsensitive = true });
                    if (req == null || string.IsNullOrWhiteSpace(req.AlarmId))
                    {
                        await SendErrorAsync(stream, frame.Seq, "bad_alarm_ack", "AlarmId is required.", session, frame, token);
                        return;
                    }

                    var updated = await _alarmService.AcknowledgeAsync(req.AlarmId, req.Operator, DateTimeOffset.UtcNow, token);
                    var reply = new AlarmAcknowledgeReplyMessage { Status = "ok", AlarmId = req.AlarmId, Updated = updated };
                    var replyJson = JsonSerializer.Serialize(reply);
                    var replyBytes = BuildFrameBytes(CraneMessageType.AlarmAcknowledgeReply, frame.Seq, replyJson);

                    _ = _dataStore.AppendEventAsync(
                        eventType: "protocol_response_sent",
                        message: $"type=AlarmAcknowledgeReply, alarmId={req.AlarmId}, updated={updated}",
                        occurredAt: DateTimeOffset.UtcNow,
                        metadata: new Application.Storage.IngestionMetadata
                        {
                            DeviceId = session.DeviceId,
                            Seq = frame.Seq,
                            DeviceTimestampUnixMs = frame.TimestampMs,
                            RemoteEndPoint = session.RemoteEndPoint,
                            Mode = "framed",
                            ProtocolVersion = frame.Version,
                            FrameType = frame.Type.ToString(),
                            Flags = frame.Flags,
                            PayloadLength = frame.PayloadLength,
                            Crc32Ok = true,
                            ClientVersion = session.ClientVersion
                        },
                        cancellationToken: token);

                    await SendBytesAsync(stream, replyBytes, token);
                    return;
                }
                case CraneMessageType.AlarmDispose:
                {
                    var req = JsonSerializer.Deserialize<AlarmDisposeMessage>(
                        payloadJson,
                        new JsonSerializerOptions { PropertyNameCaseInsensitive = true });
                    if (req == null || string.IsNullOrWhiteSpace(req.AlarmId))
                    {
                        await SendErrorAsync(stream, frame.Seq, "bad_alarm_dispose", "AlarmId is required.", session, frame, token);
                        return;
                    }

                    var updated = await _alarmService.DisposeAsync(req.AlarmId, req.Operator, req.Note, DateTimeOffset.UtcNow, token);
                    var reply = new AlarmDisposeReplyMessage { Status = "ok", AlarmId = req.AlarmId, Updated = updated };
                    var replyJson = JsonSerializer.Serialize(reply);
                    var replyBytes = BuildFrameBytes(CraneMessageType.AlarmDisposeReply, frame.Seq, replyJson);

                    _ = _dataStore.AppendEventAsync(
                        eventType: "protocol_response_sent",
                        message: $"type=AlarmDisposeReply, alarmId={req.AlarmId}, updated={updated}",
                        occurredAt: DateTimeOffset.UtcNow,
                        metadata: new Application.Storage.IngestionMetadata
                        {
                            DeviceId = session.DeviceId,
                            Seq = frame.Seq,
                            DeviceTimestampUnixMs = frame.TimestampMs,
                            RemoteEndPoint = session.RemoteEndPoint,
                            Mode = "framed",
                            ProtocolVersion = frame.Version,
                            FrameType = frame.Type.ToString(),
                            Flags = frame.Flags,
                            PayloadLength = frame.PayloadLength,
                            Crc32Ok = true,
                            ClientVersion = session.ClientVersion
                        },
                        cancellationToken: token);

                    await SendBytesAsync(stream, replyBytes, token);
                    return;
                }
                default:
                    await SendErrorAsync(stream, frame.Seq, "unsupported_type", $"Unsupported message type: {frame.Type}", session, frame, token);
                    return;
            }
        }

        private static byte[] BuildFrameBytes(CraneMessageType type, uint seq, string jsonPayload)
            => CraneProtocol.BuildFrame(type, seq, DateTimeOffset.UtcNow.ToUnixTimeMilliseconds(), jsonPayload);

        private static Task SendBytesAsync(Stream stream, byte[] bytes, CancellationToken token)
            => stream.WriteAsync(bytes, 0, bytes.Length, token);

        private Task SendErrorAsync(
            Stream stream,
            uint seq,
            string code,
            string message,
            ClientSession? session,
            CraneFrame? frame,
            CancellationToken token)
        {
            var err = new ErrorMessage { Status = "error", Code = code, Message = message };
            var json = JsonSerializer.Serialize(err);
            var bytes = BuildFrameBytes(CraneMessageType.Error, seq, json);

            var meta = new Application.Storage.IngestionMetadata
            {
                DeviceId = session?.DeviceId,
                Seq = seq,
                DeviceTimestampUnixMs = frame?.TimestampMs,
                RemoteEndPoint = session?.RemoteEndPoint,
                Mode = "framed",
                ProtocolVersion = frame?.Version,
                FrameType = frame?.Type.ToString(),
                Flags = frame?.Flags,
                PayloadLength = frame?.PayloadLength,
                Crc32Ok = null,
                ErrorCode = code,
                ErrorMessage = message,
                ClientVersion = session?.ClientVersion
            };
            _ = _dataStore.AppendEventAsync(
                eventType: "protocol_error_response_sent",
                message: $"{code}: {message}",
                occurredAt: DateTimeOffset.UtcNow,
                metadata: meta,
                cancellationToken: token);

            if (!string.IsNullOrWhiteSpace(code))
            {
                _errorStats.Increment(code, session?.DeviceId, session?.RemoteEndPoint);
            }

            return SendBytesAsync(stream, bytes, token);
        }

        private static bool VerifyHelloSignature(HelloMessage hello, uint seq, long timestampMs, string secret)
        {
            var input = $"{hello.DeviceId}\n{hello.ClientVersion}\n{hello.Nonce}\n{seq}\n{timestampMs}";
            using var hmac = new HMACSHA256(Encoding.UTF8.GetBytes(secret));
            var bytes = hmac.ComputeHash(Encoding.UTF8.GetBytes(input));
            var expected = Convert.ToBase64String(bytes);
            return CryptographicOperations.FixedTimeEquals(
                Encoding.UTF8.GetBytes(expected),
                Encoding.UTF8.GetBytes(hello.Signature.Trim()));
        }

        private sealed class ClientSession
        {
            public bool HelloReceived { get; set; }
            public string DeviceId { get; set; } = string.Empty;
            public string? RemoteEndPoint { get; set; }
            public string? ClientVersion { get; set; }

            // Hello 幂等响应缓存
            public byte[] LastHelloAckBytes { get; set; } = Array.Empty<byte>();

            // Heartbeat 幂等响应缓存
            public uint LastHeartbeatAckSeq { get; set; }
            public byte[] LastHeartbeatAckBytes { get; set; } = Array.Empty<byte>();

            // Data 幂等：最后一次处理的 ACK（仅缓存最后一条，覆盖重试场景）
            public bool HasProcessedAnyData { get; set; }
            public uint LastAckSeq { get; set; }
            public byte[] LastAckBytes { get; set; } = Array.Empty<byte>();
        }

        private TimeSpan GetReadTimeout(ClientSession session, DateTimeOffset connectedAtUtc)
        {
            var heartbeat = _protocolOptions.HeartbeatTimeoutSeconds > 0
                ? TimeSpan.FromSeconds(_protocolOptions.HeartbeatTimeoutSeconds)
                : Timeout.InfiniteTimeSpan;

            if (_protocolOptions.RequireHello && !session.HelloReceived && _protocolOptions.HelloTimeoutSeconds > 0)
            {
                var helloTimeout = TimeSpan.FromSeconds(_protocolOptions.HelloTimeoutSeconds);
                var elapsed = DateTimeOffset.UtcNow - connectedAtUtc;
                var remaining = helloTimeout - elapsed;
                if (remaining <= TimeSpan.Zero)
                {
                    // 触发超时：让 ReadWithTimeout 立即超时
                    return TimeSpan.FromMilliseconds(1);
                }
                return heartbeat == Timeout.InfiniteTimeSpan ? remaining : (remaining < heartbeat ? remaining : heartbeat);
            }

            return heartbeat;
        }

        private static async Task<int> ReadWithTimeoutAsync(Stream stream, byte[] buffer, TimeSpan timeout, CancellationToken token)
        {
            if (timeout == Timeout.InfiniteTimeSpan)
            {
                return await stream.ReadAsync(buffer, 0, buffer.Length, token);
            }

            using var cts = CancellationTokenSource.CreateLinkedTokenSource(token);
            cts.CancelAfter(timeout);
            try
            {
                return await stream.ReadAsync(buffer, 0, buffer.Length, cts.Token);
            }
            catch (OperationCanceledException) when (!token.IsCancellationRequested)
            {
                throw new TimeoutException();
            }
        }

        private sealed class FrameAccumulator
        {
            private byte[] _buffer = Array.Empty<byte>();
            private int _length;

            public void Append(ReadOnlySpan<byte> data)
            {
                if (data.Length == 0)
                {
                    return;
                }

                EnsureCapacity(_length + data.Length);
                data.CopyTo(_buffer.AsSpan(_length));
                _length += data.Length;
            }

            public ReadOnlySpan<byte> AsSpan() => _buffer.AsSpan(0, _length);

            public void Consume(int count)
            {
                if (count <= 0)
                {
                    return;
                }

                if (count >= _length)
                {
                    Clear();
                    return;
                }

                var remaining = _length - count;
                Buffer.BlockCopy(_buffer, count, _buffer, 0, remaining);
                _length = remaining;
            }

            public void Clear()
            {
                _length = 0;
            }

            private void EnsureCapacity(int required)
            {
                if (_buffer.Length >= required)
                {
                    return;
                }

                var newSize = Math.Max(required, _buffer.Length == 0 ? 4096 : _buffer.Length * 2);
                Array.Resize(ref _buffer, newSize);
            }
        }
    }
}
