# CraneService 通信协议（CSMS v1）

> 发布状态总览与已完成能力请优先参考：`docs/operations/Release-Status.md`。

本协议用于起重机械安全监控管理系统“远程传输单元 → 服务器端”的数据传输，满足 GB/T 28264-2017 中关于：

- 6.10 **系统的通信协议要求**（通信协议应符合现行国家标准规定）
- 6.10.2 / 7.16 **通信协议的开放性**（用户通信协议应对外开放，可记录数据导出）

> 说明：GB/T 28264-2017 标准条文未在此重复；本文是服务器端实现对应的“对外公开协议说明”。

相关文档：

- 字段字典：`docs/protocol/Field-Dictionary.md`
- 版本策略：`docs/protocol/Versioning.md`

## 1. 传输层

- 传输层：TCP
- 默认端口：由 `appsettings.json` 的 `TcpServer:Port` 配置

## 2. 编码与分包

服务器端支持两种应用层格式：

1) **帧协议（推荐）**：二进制帧 + UTF-8 JSON 负载（可版本演进、可校验、可对外公开）
2) **兼容模式**：一行一个 JSON，以 `\n` 结尾（历史兼容）

## 3. 帧协议（CSMS v1）

### 3.1 帧结构（小端）

| 字段 | 长度 | 说明 |
|---|---:|---|
| Magic | 4 | ASCII `"CSMS"` |
| Version | 1 | 协议版本，当前为 `1` |
| MessageType | 1 | 消息类型（见 3.2） |
| Flags | 2 | 预留 |
| PayloadLength | 4 | 负载长度（字节） |
| Seq | 4 | 序号（发送方递增） |
| TimestampMs | 8 | 发送方 UTC Unix 毫秒时间戳 |
| Payload | N | UTF-8 JSON，长度为 `PayloadLength` |
| Crc32 | 4 | CRC32(Version..Payload)，不含 Magic、不含自身 |

### 3.2 MessageType

| 值 | 名称 | 方向 | 说明 |
|---:|---|---|---|
| 1 | Hello | C→S | 建立连接后声明身份（DeviceId） |
| 2 | HelloAck | S→C | 身份确认 |
| 3 | Data | C→S | 数据上报 |
| 4 | Ack | S→C | 对 Data 的确认 |
| 5 | Heartbeat | C→S | 心跳 |
| 6 | HeartbeatAck | S→C | 心跳确认 |
| 7 | Error | S→C | 错误响应 |
| 8 | StateQuery | C→S | 查询服务端已处理的最后 Seq |
| 9 | StateReply | S→C | StateQuery 的响应 |
| 10 | AlarmQuery | C→S | 查询设备当前告警（active/ack） |
| 11 | AlarmQueryReply | S→C | AlarmQuery 的响应 |
| 12 | AlarmAcknowledge | C→S | 确认告警 |
| 13 | AlarmAcknowledgeReply | S→C | AlarmAcknowledge 的响应 |
| 14 | AlarmDispose | C→S | 处置/关闭告警 |
| 15 | AlarmDisposeReply | S→C | AlarmDispose 的响应 |

### 3.3 负载 JSON

#### Hello（type=1）

```json
{
  "deviceId": "string",
  "clientVersion": "string",
  "nonce": "string",
  "signature": "string"
}
```

当启用 `Auth:Enabled=true` 且 `Auth:RequireSignedHello=true` 时：

- `deviceId` 必须在服务端密钥白名单中存在（`Auth:DeviceSecrets` 或 `Auth:DeviceSecretVersions`）
- `signature` 必须是 `HMAC-SHA256` 的 Base64 值
- 签名输入为：`deviceId + "\\n" + clientVersion + "\\n" + nonce + "\\n" + seq + "\\n" + timestampMs`

> 说明：为保持兼容性，当前版本只对 HELLO 做 HMAC 鉴权；建立会话后仍依赖 Seq 幂等与可追溯记录。
>
> 密钥轮换 v1：服务端支持同一 `deviceId` 在一段时间内多密钥并存，并按 `ValidFromUtc/ValidToUtc` 生效窗口验签，便于平滑切换。

## 5. TLS（可选）

服务端可通过配置启用 TLS：

- `Tls:Enabled=true`
- `Tls:CertificatePath` 指向 PFX 文件
- `Tls:CertificatePassword` 为证书密码（可为空）

启用后，TCP 连接会先进行 TLS 握手，再进行本协议的数据传输。

#### Data（type=3）

```json
{
  "deviceId": "string",
  "operatorId": "string",
  "operationId": "string",
  "mechanismName": "string",
  "weight": 0.0,
  "height": 0.0,
  "windSpeed": 0.0,
  "parameters": [
    { "parameter": "ActualLoad", "value": 1.23, "unit": "t" }
  ],
  "statuses": [
    { "status": "EmergencyStop", "active": false, "description": "..." }
  ],
  "sources": [
    { "source": "RatedLoadLimiter", "present": true, "description": "..." }
  ]
}
```

> 如果启用了 `Protocol:RequireHello=true`，服务器会以 Hello 中的 `deviceId` 为准。
>
> `sources` 用于严格对标 GB/T 28264 表1（信息采集源），“present=true”表示该采集源/装置已接入可采集。
>
> `operatorId` / `operationId` / `mechanismName` 为可选字段，用于“操作人关联、机构动作追溯与统计”。

#### Ack（type=4）

```json
{
  "status": "ok",
  "seq": 123
}
```

#### Error（type=7）

```json
{
  "status": "error",
  "code": "string",
  "message": "string"
}
```

#### StateQuery（type=8）

```json
{
  "deviceId": "string"
}
```

> `deviceId` 为空时，服务端会尝试使用已 HELLO 绑定的 `deviceId`。

#### StateReply（type=9）

```json
{
  "status": "ok",
  "deviceId": "string",
  "lastSeq": 123
}
```

#### AlarmQuery（type=10）

```json
{
  "deviceId": "string"
}
```

#### AlarmQueryReply（type=11）

```json
{
  "status": "ok",
  "deviceId": "string",
  "alarms": [
    {
      "alarmId": "string",
      "deviceId": "string",
      "alarmType": "string",
      "level": "Critical",
      "state": "Active",
      "firstTriggeredUnixMs": 0,
      "lastUpdatedUnixMs": 0,
      "clearedUnixMs": null,
      "acknowledgedUnixMs": null,
      "acknowledgedBy": null,
      "disposedUnixMs": null,
      "disposedBy": null,
      "lastMessage": "string"
    }
  ]
}
```

#### AlarmAcknowledge（type=12）

```json
{
  "alarmId": "string",
  "operator": "string"
}
```

#### AlarmAcknowledgeReply（type=13）

```json
{
  "status": "ok",
  "alarmId": "string",
  "updated": true
}
```

#### AlarmDispose（type=14）

```json
{
  "alarmId": "string",
  "operator": "string",
  "note": "string"
}
```

#### AlarmDisposeReply（type=15）

```json
{
  "status": "ok",
  "alarmId": "string",
  "updated": true
}
```

## 4. 服务端行为

- 默认要求客户端先发送 Hello（可在配置中关闭）。若启用 `RequireHello=true`：
  - 客户端需在连接建立后的 `HelloTimeoutSeconds` 内发送 Hello，否则服务器断开连接。
- **可靠性（Ack 与落库一致性）**：服务端仅在数据**成功持久化**后返回 Ack；若持久化失败，会返回 Error（`store_failed`）。
- **重传与幂等（Seq）**：
  - 客户端在未收到 Ack 时可以重传同一条消息（保持 `Seq` 不变）。
  - 服务器端对 **重复 `Seq` 的 Data** 不重复执行业务逻辑，直接重发上一条 Ack（幂等）。
  - 如果收到比已处理 `Seq` 更小的 Data（乱序旧包），服务器返回 Error（`stale_seq`）。
- 服务端仍兼容 “换行 JSON” 模式：每行 JSON 处理后返回 `{"status":"ok"}` + `\n`。

## 6. 可追溯事件（服务端导出）

服务端会在 `events.jsonl` / SQLite（如启用）中记录关键事件，常见包括：

- **`protocol_frame_error`**：帧解析失败（bad_magic/unsupported_version/invalid_payload_length/crc32_mismatch）
- **`protocol_error_response_sent`**：服务端下发 Error 响应（含 code/message）
- **`protocol_response_sent`**：服务端下发响应（HelloAck/Ack/HeartbeatAck/StateReply/告警回复）
- **`session_connected` / `session_disconnected`**：会话上线/下线
- **`hello_received`**：收到 HELLO（含 clientVersion）
- **`protocol_error_stats`**：协议错误聚合统计（按 errorCode+deviceId/remoteEndPoint）
- **`compliance_missing_parameters` / `compliance_missing_statuses`**：表2/表3 必选项缺失
- **`compliance_coverage_stats`**：表2/表3 覆盖率统计
- **`alarm_triggered` / `alarm_cleared` / `alarm_acknowledged` / `alarm_disposed`**：告警闭环事件

