## 字段字典（对外开放）

本字典用于第三方对接与验收取证，覆盖：

- **上行数据**：`Hello`、`Data`、`Heartbeat`、`StateQuery`、告警相关命令
- **下行响应**：`HelloAck`、`Ack`、`HeartbeatAck`、`StateReply`、告警相关回复、`Error`
- **服务端落库导出**：`device-data.jsonl`、`events.jsonl`、SQLite（如启用）

> 约定：除非特别说明，时间均为 **UTC**，Unix 毫秒为 `int64`。

> 目录定位（当前版本）：主服务源码位于 `src/*`，HTTP API 位于 `CraneService.Api/*`；发布能力总览请参考 `docs/operations/Release-Status.md`。

---

## 1) 帧头字段（CSMS v1）

- **Magic**：固定 ASCII `"CSMS"`
- **Version**：协议版本（当前 `1`）
- **MessageType**：消息类型（见 `docs/protocol/Protocol-CSMS-v1.md`）
- **Flags**：预留（`uint16`，当前未使用）
- **PayloadLength**：负载长度（字节）
- **Seq**：序列号（发送方递增，用于幂等/重传/对账）
- **TimestampMs**：发送方声明的 UTC Unix 毫秒时间戳
- **Crc32**：CRC32(Version..Payload)

---

## 2) 负载字段（JSON）

### 2.1 Hello（C→S）

- **deviceId**（string，必填）：设备唯一标识
- **clientVersion**（string，可选）：客户端版本
- **nonce**（string，可选）：随机数（建议每次连接不同）
- **signature**（string，可选）：HMAC-SHA256 Base64
  - 仅在 `Auth:Enabled=true` 且 `Auth:RequireSignedHello=true` 时为必填
  - 输入串：`deviceId + "\\n" + clientVersion + "\\n" + nonce + "\\n" + seq + "\\n" + timestampMs`
  - 密钥可来自 `Auth:DeviceSecrets` 或 `Auth:DeviceSecretVersions` 当前生效集合（支持轮换过渡）

### 2.2 Data（C→S）

#### 顶层字段

- **deviceId**（string，必填）：设备唯一标识（若启用 RequireHello，会被服务端用 HELLO 的 deviceId 覆盖）
- **craneType**（string/enum，可选）：机型（`CraneType` 枚举名）
- **weight**（number）：载荷（工程单位由项目约定）
- **height**（number）：起升高度（工程单位由项目约定）
- **windSpeed**（number）：风速（m/s 建议）
- **operatorId**（string，可选）：当前操作人标识（用于审计/追溯）
- **operationId**（string，可选）：当前操作流水号（如 `ACT260319-MT-0001`）
- **mechanismName**（string，可选）：机构名称（如 `MainTrolley` / `AuxTrolley` / `Gantry` / `Drum`）

#### parameters（数组，可选）

每项：
- **parameter**（string/enum）：`MonitoringParameter` 枚举名（对应 GB/T 28264 表2）
- **value**（number）：数值
- **unit**（string）：单位（建议使用统一缩写，例如 `m/s`、`t`、`m`）

#### statuses（数组，可选）

每项：
- **status**（string/enum）：`MonitoringStatus` 枚举名（对应 GB/T 28264 表3）
- **active**（bool）：状态是否激活
- **description**（string，可选）：描述

#### sources（数组，可选）

用于严格覆盖 GB/T 28264 表1“信息采集源”，说明相关装置/采集源是否存在/已接入。

每项：
- **source**（string/enum）：`MonitoringSource` 枚举名（对应 GB/T 28264 表1）
- **present**（bool）：是否存在/已接入（true=已采集或可采集；false=未安装/未接入/不可用）
- **description**（string，可选）：描述

### 2.3 Ack / HelloAck / HeartbeatAck（S→C）

- **status**（string）：`ok`
- **seq**（number）：Ack 对应的序列号（Ack/HeartbeatAck）
- **serverVersion**（string）：服务端版本（HelloAck）

### 2.4 Error（S→C）

- **status**（string）：`error`
- **code**（string）：错误码（例如 `stale_seq`、`bad_data`、`store_failed`、`device_not_allowed`、`bad_hello_signature`）
- **message**（string）：错误说明

---

## 3) 服务端导出落库字段

### 3.1 `data/yyyyMMdd/device-data.jsonl`

每行一个对象，核心字段：

- **receivedAtUnixMs**：服务端接收时间（UTC Unix ms）
- **deviceId/craneType/weight/height/windSpeed/operatorId/operationId/mechanismName/parameters/statuses/sources**：对应 Data
- **seq/deviceTimestampUnixMs/remoteEndPoint/mode/protocolVersion/frameType/flags/payloadLength/crc32Expected/crc32Actual/crc32Ok**：可追溯元数据

### 3.2 `data/yyyyMMdd/events.jsonl`

每行一个对象：

- **type**：事件类型（例如 `protocol_frame_error`、`protocol_error_response_sent`、`protocol_response_sent`、`alarm_triggered`、`compliance_missing_parameters` 等）
- **message**：事件消息（部分为 JSON 串）
- **occurredAtUnixMs**：发生时间（UTC Unix ms）
- **deviceId/seq/remoteEndPoint/operatorId/operationId/mechanismName/...**：追溯元数据（若有）

---

## 4) 合规校验与覆盖率

由 `Compliance` 配置控制：

- `compliance_missing_parameters`：缺少必选监控参数（表2）
- `compliance_missing_statuses`：缺少必选监控状态（表3）
- `compliance_missing_sources`：缺少必选信息采集源（表1）
- `compliance_coverage_stats`：覆盖率统计（按 deviceId+craneType）

