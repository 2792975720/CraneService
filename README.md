## CraneService（起重机械监测/告警服务端）

基于 TCP 的设备数据接入服务端，支持：

- **CSMS v1 帧协议**（推荐）与 **换行 JSON 兼容模式**
- 数据/事件落库导出：**JSONL 文件** + 可选 **SQLite**
- **可追溯性**：seq、设备时间戳、来源端点、CRC、错误码、响应记录等
- **告警闭环**：触发/恢复/确认/处置 + 协议接口
- **GB/T 28264 表2/表3 合规校验**：缺项事件化 + 覆盖率统计
- **接入鉴权**：设备白名单 + HELLO HMAC（可选）
- **TLS**：可选启用（PFX）

相关文档：

- `docs/README.md`：文档分类导航页（按 architecture/protocol/requirements/operations/reference/quality）
- `docs/protocol/Protocol-CSMS-v1.md`：协议说明（含 StateQuery、告警接口、鉴权/TLS、可靠性说明）
- `docs/protocol/Field-Dictionary.md`：字段字典与落库导出字段说明
- `docs/protocol/Versioning.md`：协议版本策略
- `docs/operations/OPERATION.md`：操作说明（运维/联调）
- `docs/reference/Scripts.md`：脚本与工具功能说明（Windows 服务安装脚本、联调客户端 Demo）
- `docs/architecture/ARCHITECTURE.md`：目录职责与依赖边界（分层约束）
- `docs/operations/GO-LIVE-CHECKLIST.md`：上线前检查、发布步骤、回滚与故障速查
- `docs/operations/SRE-RUNBOOK.md`：值班巡检、故障排查与应急操作
- `docs/quality/QUALITY-IMPROVEMENT.md`：质量治理台账（告警分批收口计划）
- `docs/requirements/Requirements-Mapping.md`：与《起重机械安全监控管理系统需求确认》的对照（四大模块、已覆盖与待补齐）
- `docs/requirements/Requirements-Breakdown.md`：需求拆解（HTTP API 清单、库表/协议扩展、机构映射、实施阶段）
- `CONTRIBUTING.md`：贡献流程、构建与文档同步约定

---

## 目录结构

```
CraneService/
  src/
    Host/                       # 主服务入口与 TCP 监听
    Configuration/              # 主服务配置对象
    Application/
    Core/
    Infrastructure/
    Services/
    Protocol/
  tools/
    CraneService.Api/           # HTTP API（供前端查设备/数据/告警/事件）
    CsmsClientDemo/
  docs/
  data/                         # 运行时导出目录（默认）
```

---

## 快速开始

在项目根目录运行服务端：

```bash
dotnet run
```

默认监听端口来自 `appsettings.json` 的 `TcpServer:Port`（默认 `9000`）。

### 前端用 HTTP API（CraneService.Api）

供前端展示用的 HTTP 接口在独立项目 `CraneService.Api`，读同一 SQLite，与主服务可同机或分机部署：

```bash
# 先确保主服务已写库（或已有 crane.db），再启动 API
dotnet run --project tools/CraneService.Api
```

默认监听 `http://localhost:5080`。接口见 `docs/requirements/Requirements-Breakdown.md`（如 `/api/devices`、`/api/devices/{id}/data/latest`、`/api/events` 等）。  
若与主服务共用同一数据库，请将 `CraneService.Api` 的 `appsettings.json` 中 `Database:ConnectionString` 设为与主服务相同的路径（如主服务使用绝对路径则此处也写绝对路径）。

---

## Windows 开机自启（服务方式运行）

建议参考 `docs/operations/OPERATION.md` 的“Windows 开机自启（写入系统服务）”章节，将程序安装为 Windows Service 并设置 `start= auto`。

---

## 配置（`appsettings.json`）

### TCP
- **`TcpServer:Port`**：监听端口

### 协议
- **`Protocol:EnableFramedProtocol`**：是否启用帧协议（建议 `true`）
- **`Protocol:RequireHello`**：是否要求先发 HELLO
- **`Protocol:HelloTimeoutSeconds`**：HELLO 超时断链
- **`Protocol:HeartbeatTimeoutSeconds`**：心跳超时断链
- **`Protocol:MaxPayloadBytes`**：单帧最大负载
- **`Protocol:ErrorStatsFlushSeconds`**：协议错误统计落库周期（秒）

### 存储
- **`Storage:BasePath`**：落地目录（默认 `data`）
- **`Storage:RetentionDays`**：保留天数
- **`Storage:SamplingPeriodMsMax`**：采样周期超限事件阈值
- **`Storage:DeviceTimestampDriftMsMax`**：设备时间漂移告警阈值（ms）

### SQLite（可选）
- **`Database:Enabled`**：是否启用 SQLite
- **`Database:ConnectionString`**：连接串（默认 `Data Source=crane.db`）

### 告警（示例阈值）
- **`Alarm:MaxWeight`**：载荷上限
- **`Alarm:MaxWindSpeed`**：风速上限（m/s）

### 合规校验（GB/T 28264 表2/表3）
- **`Compliance:RequiredParametersByCraneType`**：按机型必选参数（`MonitoringParameter` 枚举名）
- **`Compliance:RequiredStatusesByCraneType`**：按机型必选状态（`MonitoringStatus` 枚举名）
- **`Compliance:RequiredSourcesByCraneType`**：按机型必选采集源（`MonitoringSource` 枚举名，对应表1）
- **`Compliance:CoverageFlushSeconds`**：覆盖率统计落库周期（秒）

### 设备鉴权（白名单 + HELLO HMAC）
- **`Auth:Enabled`**：启用设备白名单
- **`Auth:RequireSignedHello`**：要求 HELLO 必须带签名
- **`Auth:DeviceSecrets`**：`deviceId -> sharedSecret`

签名计算：`HMAC-SHA256(Base64)`，输入串：

`deviceId + "\n" + clientVersion + "\n" + nonce + "\n" + seq + "\n" + timestampMs`

### TLS（可选）
- **`Tls:Enabled=true`** 时必须配置：
  - **`Tls:CertificatePath`**：PFX 路径
  - **`Tls:CertificatePassword`**：PFX 密码（可空）

---

## 数据落库与导出

### 文件（JSONL）
- `data/yyyyMMdd/device-data.jsonl`：设备数据（含 parameters/statuses/sources 与追溯元数据）
- `data/yyyyMMdd/events.jsonl`：事件流水（协议错误/响应记录/会话/合规/告警闭环等）
- `data/device-state.jsonl`：设备 lastSeq 记录（对账/补传）

### SQLite（启用时）
- `CraneData`：设备数据
- `CraneAlarm`：事件流水（结构化追溯字段）
- `CraneDeviceState`：每设备最后处理序号
- `CraneAlarmState / CraneAlarmHistory`：告警闭环状态与历史

---

## 客户端 Demo（联调/验收演示）

演示客户端位于 `tools/CsmsClientDemo`。

### 运行 HELLO（建议加 `--print json`）

```bash
dotnet run --project tools/CsmsClientDemo -- --host 127.0.0.1 --port 9000 --deviceId demo-device-1 --secret change-me --cmd hello --print json
```

### 上报数据

```bash
dotnet run --project tools/CsmsClientDemo -- --host 127.0.0.1 --port 9000 --deviceId demo-device-1 --secret change-me --cmd data --print json
```

### 查询 lastSeq

```bash
dotnet run --project tools/CsmsClientDemo -- --host 127.0.0.1 --port 9000 --deviceId demo-device-1 --secret change-me --cmd state --print json
```

### 告警查询/确认/处置

```bash
dotnet run --project tools/CsmsClientDemo -- --host 127.0.0.1 --port 9000 --deviceId demo-device-1 --secret change-me --cmd alarm-query --print json
dotnet run --project tools/CsmsClientDemo -- --host 127.0.0.1 --port 9000 --deviceId demo-device-1 --secret change-me --cmd alarm-ack --alarmId <id> --op admin --print json
dotnet run --project tools/CsmsClientDemo -- --host 127.0.0.1 --port 9000 --deviceId demo-device-1 --secret change-me --cmd alarm-dispose --alarmId <id> --op admin --note done --print json
```

### TLS 场景

若服务端启用 TLS（`Tls:Enabled=true`），客户端命令加 `--tls`：

```bash
dotnet run --project tools/CsmsClientDemo -- --host 127.0.0.1 --port 9000 --tls --deviceId demo-device-1 --secret change-me --cmd hello --print json
```

---

## 常见问题

- **服务端启动后连不上**：确认端口 `TcpServer:Port`，以及防火墙策略。
- **TLS 启用但握手失败**：确认 `Tls:CertificatePath` 是有效 PFX；客户端加 `--tls`。
- **HELLO 被拒绝**：检查 `Auth:DeviceSecrets` 是否包含 deviceId，secret 是否一致；若要求签名，nonce/signature 必须提供且正确。
- **返回 `store_failed`**：服务端持久化失败（按设计不会 Ack）；检查磁盘空间/目录权限/SQLite 文件占用等。

