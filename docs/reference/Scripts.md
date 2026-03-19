# 脚本与工具功能说明

本文集中说明项目中所有**脚本与命令行工具**的用法，便于运维与联调时查阅。

> 发布状态总览与已完成能力请优先参考：`docs/operations/Release-Status.md`。

---

## 0) 目录迁移速查（2026-03）

为配合项目分层重排，常用路径已统一如下：

| 旧路径 | 新路径 |
|---|---|
| `Application/*` | `src/Application/*` |
| `Core/*` | `src/Core/*` |
| `Infrastructure/*` | `src/Infrastructure/*` |
| `Protocol/*` | `src/Protocol/*` |
| `Services/*` | `src/Services/*` |
| `Program.cs` / `TcpServer.cs` / `Worker.cs`（根目录） | `src/Host/*` |
| `*Options.cs`（根目录） | `src/Configuration/*` |
| `CraneService.Api/*`（根目录同级旧习惯） | `tools/CraneService.Api/*` |

---

## 1) Windows 服务安装脚本（Python）

**路径**：`tools/windows_service_setup.py`  
**用途**：将 CraneService 发布为 exe、安装/卸载为 Windows 服务，并支持开机自启与失败自动重启。  
**环境**：需安装 Python 3，且创建/删除服务时需**管理员权限**。

### 1.1 发布（生成独立 exe）

将项目发布到指定目录，生成单文件 exe（无需本机安装 .NET 运行时）。

| 参数 | 说明 | 默认值 |
|------|------|--------|
| `--out` | 发布输出目录 | `C:\CraneService` |
| `--runtime` | 运行时标识 (RID) | `win-x64` |
| `--configuration` | 生成配置 | `Release` |
| `--repo` | 仓库根目录（含 CraneService.csproj） | 自动推断（脚本所在目录的上一级） |

**示例**：

```powershell
# 发布到默认目录
python tools/windows_service_setup.py publish

# 发布到自定义目录
python tools/windows_service_setup.py publish --out D:\Deploy\CraneService --configuration Release
```

### 1.2 安装为 Windows 服务（开机自启）

创建系统服务并（默认）设为自动启动，可选配置失败后自动重启。

| 参数 | 说明 | 默认值 |
|------|------|--------|
| `--name` | 服务名（sc.exe 用） | `CraneService` |
| `--display` | 显示名称 | `CraneService` |
| `--exe` | CraneService.exe 的完整路径 | `C:\CraneService\CraneService.exe` |
| `--auto` / `--no-auto` | 是否开机自启 | 自启 |
| `--with-failure-restart` / `--no-failure-restart` | 是否配置失败自动重启（3 次，间隔 5s） | 启用 |

**示例**：

```powershell
# 需管理员权限
python tools/windows_service_setup.py install --name CraneService --exe C:\CraneService\CraneService.exe

# 不自启、不配置失败重启
python tools/windows_service_setup.py install --no-auto --no-failure-restart --exe C:\CraneService\CraneService.exe
```

### 1.3 启动 / 停止 / 状态 / 卸载

| 子命令 | 说明 |
|--------|------|
| `start --name <服务名>` | 启动服务 |
| `stop --name <服务名>` | 停止服务 |
| `status --name <服务名>` | 查看服务状态（sc query） |
| `uninstall --name <服务名>` | 停止并删除服务 |

**示例**：

```powershell
python tools/windows_service_setup.py start --name CraneService
python tools/windows_service_setup.py stop --name CraneService
python tools/windows_service_setup.py status --name CraneService
python tools/windows_service_setup.py uninstall --name CraneService
```

---

## 2) 联调客户端 Demo（CsmsClientDemo）

**路径**：`tools/CsmsClientDemo`（.NET 控制台项目）  
**用途**：通过 CSMS v1 协议连接 CraneService，发送 Hello/Data/StateQuery/告警查询与操作等，用于联调与验收。

### 2.1 通用参数

| 参数 | 说明 | 默认值 |
|------|------|--------|
| `--host` | 服务端 IP 或主机名 | `127.0.0.1` |
| `--port` | 服务端端口 | `9000` |
| `--tls` | 是否使用 TLS 连接 | 不使用 |
| `--deviceId` | 设备 ID（必填） | - |
| `--secret` | 设备密钥（Hello 签名用，必填） | - |
| `--cmd` | 要执行的命令 | `hello` |
| `--print` | 响应输出方式：`hex` 或 `json` | `hex` |

### 2.2 命令（--cmd）

| 命令 | 说明 |
|------|------|
| `hello` | 发送 Hello（带 HMAC 签名），接收 HelloAck |
| `data` | 先 Hello 再发一条示例 Data，接收 Ack |
| `state` | 先 Hello 再发 StateQuery，接收 StateReply（服务端 lastSeq） |
| `alarm-query` | 先 Hello 再查询当前告警列表 |
| `alarm-ack` | 先 Hello 再确认告警，需 `--alarmId <id>`，可选 `--op <操作人>` |
| `alarm-dispose` | 先 Hello 再处置告警，需 `--alarmId <id>`，可选 `--op`、`--note` |

### 2.3 示例

```powershell
# Hello（建议加 --print json 便于查看）
dotnet run --project tools/CsmsClientDemo -- --host 127.0.0.1 --port 9000 --deviceId demo-device-1 --secret change-me --cmd hello --print json

# 上报数据
dotnet run --project tools/CsmsClientDemo -- --host 127.0.0.1 --port 9000 --deviceId demo-device-1 --secret change-me --cmd data --print json

# 查询 lastSeq（对账/补传）
dotnet run --project tools/CsmsClientDemo -- --host 127.0.0.1 --port 9000 --deviceId demo-device-1 --secret change-me --cmd state --print json

# 告警查询
dotnet run --project tools/CsmsClientDemo -- --host 127.0.0.1 --port 9000 --deviceId demo-device-1 --secret change-me --cmd alarm-query --print json

# 告警确认（需替换 <id> 为实际告警 ID）
dotnet run --project tools/CsmsClientDemo -- --host 127.0.0.1 --port 9000 --deviceId demo-device-1 --secret change-me --cmd alarm-ack --alarmId <id> --op admin --print json

# 告警处置
dotnet run --project tools/CsmsClientDemo -- --host 127.0.0.1 --port 9000 --deviceId demo-device-1 --secret change-me --cmd alarm-dispose --alarmId <id> --op admin --note done --print json

# 使用 TLS 时加 --tls
dotnet run --project tools/CsmsClientDemo -- --host 127.0.0.1 --port 9000 --tls --deviceId demo-device-1 --secret change-me --cmd hello --print json
```

> 服务端若启用鉴权，需在 `Auth:DeviceSecrets` 中配置对应的 `deviceId` 与 `secret`；否则 Hello 会返回错误。
>
> `data` 示例负载已包含可选追溯字段：`operatorId`、`operationId`、`mechanismName`，用于后端落库与 API 查询时的操作人/机构关联。

---

## 3) P1 联调脚本（规则管理 + SSE）

本节用于验收 P1 已实现能力：规则管理接口、数据库动态规则生效、SSE 实时推送。

### 3.1 一次性脚本：登录 + upsert 规则 + 查询规则 + 订阅 SSE

```powershell
# 按需调整
$baseUrl = "http://localhost:5100"
$username = "admin"
$password = "change-me-123"
$ruleId = "actual_load_high"

# 1) 登录
$login = Invoke-RestMethod -Method Post `
  -Uri "$baseUrl/api/auth/login" `
  -ContentType "application/json" `
  -Body (@{ username = $username; password = $password } | ConvertTo-Json)

$token = $login.token
$h = @{ Authorization = "Bearer $token"; Accept = "application/json" }

# 2) upsert 规则（启用）
Invoke-RestMethod -Method Put `
  -Uri "$baseUrl/api/rules/$ruleId" `
  -Headers $h `
  -ContentType "application/json" `
  -Body '{
    "alarmType":"rule_actual_load_high",
    "source":"Parameter",
    "parameter":"ActualLoad",
    "comparator":">",
    "threshold":1.0,
    "sustainSeconds":5,
    "level":"Major",
    "enabled":true
  }' | ConvertTo-Json -Depth 10

# 2.1) 跳变规则（Jump）：ActualLoad 相邻两次差值 > 5 立即触发
Invoke-RestMethod -Method Put `
  -Uri "$baseUrl/api/rules/jump_actual_load_gt5" `
  -Headers $h `
  -ContentType "application/json" `
  -Body (@{
    alarmType = "rule_jump_actual_load_gt5"
    ruleType = "Jump"
    source = "Parameter"
    parameter = "ActualLoad"
    comparator = ">"
    threshold = 5
    sustainSeconds = 0
    level = "Major"
    enabled = $true
  } | ConvertTo-Json)

# 2.2) 组合规则（Composite）：ActualLoad > 80 AND WindSpeed > 12
Invoke-RestMethod -Method Put `
  -Uri "$baseUrl/api/rules/composite_load_wind" `
  -Headers $h `
  -ContentType "application/json" `
  -Body (@{
    alarmType = "rule_composite_load_wind"
    ruleType = "Composite"
    source = "Parameter"
    parameter = "ActualLoad"
    comparator = ">"
    threshold = 80
    secondarySource = "WindSpeed"
    secondaryComparator = ">"
    secondaryThreshold = 12
    combineLogic = "AND"
    sustainSeconds = 3
    level = "Critical"
    enabled = $true
  } | ConvertTo-Json)

# 2.3) 表达式规则（Expression）：多条件数组
$expr = @{
  logic = "AND"
  conditions = @(
    @{ source = "Parameter"; parameter = "ActualLoad"; comparator = ">"; threshold = 80 },
    @{ source = "WindSpeed"; comparator = ">"; threshold = 12 },
    @{ source = "Parameter"; parameter = "Height"; comparator = ">="; threshold = 40 }
  )
} | ConvertTo-Json -Depth 10 -Compress

Invoke-RestMethod -Method Put `
  -Uri "$baseUrl/api/rules/expression_multi_1" `
  -Headers $h `
  -ContentType "application/json" `
  -Body (@{
    alarmType = "rule_expression_multi_1"
    ruleType = "Expression"
    source = "Parameter"
    parameter = "ActualLoad"
    comparator = ">"
    threshold = 0
    sustainSeconds = 5
    level = "Critical"
    enabled = $true
    ruleExpressionJson = $expr
  } | ConvertTo-Json -Depth 10)

# 2.4) 表达式规则（Expression）：嵌套分组
$nestedExpr = @{
  logic = "OR"
  conditions = @(
    @{
      logic = "AND"
      conditions = @(
        @{ source = "Parameter"; parameter = "ActualLoad"; comparator = ">"; threshold = 85 },
        @{ source = "WindSpeed"; comparator = ">"; threshold = 10 }
      )
    },
    @{ source = "Parameter"; parameter = "Height"; comparator = ">"; threshold = 55 }
  )
} | ConvertTo-Json -Depth 20 -Compress

Invoke-RestMethod -Method Put `
  -Uri "$baseUrl/api/rules/expression_nested_1" `
  -Headers $h `
  -ContentType "application/json" `
  -Body (@{
    alarmType = "rule_expression_nested_1"
    ruleType = "Expression"
    source = "Parameter"
    parameter = "ActualLoad"
    comparator = ">"
    threshold = 0
    sustainSeconds = 3
    level = "Major"
    enabled = $true
    ruleExpressionJson = $nestedExpr
  } | ConvertTo-Json -Depth 20)

# 3) 查询规则列表
Invoke-RestMethod -Method Get -Uri "$baseUrl/api/rules" -Headers $h | ConvertTo-Json -Depth 10

# 4) 订阅 SSE（建议单独开一个终端执行）
# Invoke-WebRequest -Uri "$baseUrl/api/stream/events?fromId=0&pollMs=1000" -Headers @{ Authorization = "Bearer $token"; Accept = "text/event-stream" }
```

> 若规则接口报 `database is locked`，先确认 API 已重启到最新版本（包含 WAL + busy_timeout + 重试）。

### 3.2 触发规则并观察告警

在另一个终端持续发送 Data（示例工具会包含 `ActualLoad`），观察：

- `GET /api/devices/{deviceId}/alarms/active` 是否出现 `rule_actual_load_high`
- SSE 是否推送 `alarm_triggered` / `alarm_cleared`

示例：

```powershell
dotnet run --project tools/CsmsClientDemo -- --host 127.0.0.1 --port 9000 --deviceId demo-device-1 --secret change-me --cmd data --print json
```

---

## 4) 其他说明

- **无其他脚本**：当前项目仅包含上述 Python 脚本与 CsmsClientDemo 控制台工具。
- 日常启动/停止服务端、配置项说明、硬件对接方式等见 `docs/operations/OPERATION.md` 与 `README.md`。

---

## 5) P2 限流配置与验证

### 5.1 配置项（CraneService.Api）

在 `tools/CraneService.Api/appsettings.json`（或 `appsettings.Development.json`）中配置：

```json
"RateLimit": {
  "Enabled": true,
  "WindowSeconds": 60,
  "LoginPerWindow": 20,
  "ApiPerWindow": 300,
  "SsePerWindow": 20
}
```

## 8) SQLite Outbox 观测（主服务）

```powershell
# 需安装 sqlite3 命令行工具
$dbPath = "E:\BackendProject\CraneService\crane-dev.db"

# 待分发数量
sqlite3 $dbPath "SELECT COUNT(*) AS pending FROM OutboxMessage WHERE Status = 0;"

# 最近失败记录
sqlite3 $dbPath "SELECT Id, Attempts, LastError, NextAttemptUtc FROM OutboxMessage WHERE Status = 0 AND Attempts > 0 ORDER BY Id DESC LIMIT 20;"

# 死信队列（达到最大重试次数后的记录）
sqlite3 $dbPath "SELECT Id, OutboxId, Attempts, LastError, DeadLetteredUtc FROM OutboxDeadLetter ORDER BY Id DESC LIMIT 20;"
```

### 8.1 Outbox 管理 API（admin）

```powershell
$baseUrl = "http://localhost:5100"
$login = Invoke-RestMethod -Method Post `
  -Uri "$baseUrl/api/auth/login" `
  -ContentType "application/json" `
  -Body (@{ username = "admin"; password = "change-me-123" } | ConvertTo-Json)
$h = @{ Authorization = "Bearer $($login.token)"; Accept = "application/json" }

# 1) 查询 pending/status
Invoke-RestMethod -Method Get -Uri "$baseUrl/api/outbox/pending?status=0&limit=50" -Headers $h | ConvertTo-Json -Depth 10

# 2) 查询死信列表
$dlq = Invoke-RestMethod -Method Get -Uri "$baseUrl/api/outbox/deadletters?limit=50" -Headers $h
$dlq | ConvertTo-Json -Depth 10

# 3) 重放第一条死信
if ($dlq.items.Count -gt 0) {
  $id = $dlq.items[0].id
  Invoke-RestMethod -Method Post -Uri "$baseUrl/api/outbox/deadletters/$id/replay" -Headers $h | ConvertTo-Json -Depth 10
}

# 4) 批量重放（可按错误关键字筛选）
Invoke-RestMethod -Method Post `
  -Uri "$baseUrl/api/outbox/deadletters/replay-batch" `
  -Headers $h `
  -ContentType "application/json" `
  -Body (@{
    limit = 20
    errorContains = "payload"
  } | ConvertTo-Json) | ConvertTo-Json -Depth 10

# 5) Outbox 指标
Invoke-RestMethod -Method Get -Uri "$baseUrl/api/outbox/metrics" -Headers $h | ConvertTo-Json -Depth 10

# 6) Outbox 健康检查并落告警（写 CraneAlarmState/History）
Invoke-RestMethod -Method Post `
  -Uri "$baseUrl/api/outbox/health/check?persist=true" `
  -Headers $h | ConvertTo-Json -Depth 10

# 7) 配置自动周期检查（appsettings）
# "OutboxHealth": {
#   "Enabled": true,
#   "CheckIntervalSeconds": 30,
#   "PersistAlarm": true,
#   "DeadThreshold": 10,
#   "AlarmType": "system_outbox_dead_letter_high",
#   "DeviceId": "__system__"
# }

# 8) 查询自动任务最近运行状态
Invoke-RestMethod -Method Get `
  -Uri "$baseUrl/api/outbox/health/last" `
  -Headers $h | ConvertTo-Json -Depth 10

# 9) 查询自动任务历史（支持按 status/actorType 过滤）
Invoke-RestMethod -Method Get `
  -Uri "$baseUrl/api/outbox/health/history?status=error&actorType=system&limit=50" `
  -Headers $h | ConvertTo-Json -Depth 10

# 10) 手工触发保留期清理
Invoke-RestMethod -Method Post `
  -Uri "$baseUrl/api/system/retention/run" `
  -Headers $h | ConvertTo-Json -Depth 10
```

### 8.2 自动化回归与性能基线脚本

```powershell
# 全链路回归（鉴权/RBAC/规则四类/Outbox/SSE/健康）
powershell -ExecutionPolicy Bypass -File .\tools\regression-smoke.ps1

# 性能基线（默认 10k）
powershell -ExecutionPolicy Bypass -File .\tools\perf-baseline.ps1 -Requests 10000

# 性能基线（100k，建议压测环境）
powershell -ExecutionPolicy Bypass -File .\tools\perf-baseline.ps1 -Requests 100000 -SampleEvery 5000
```

脚本已按场景拆分到 `tools/scripts/`：

- `tools/scripts/common/ApiAuth.ps1`：通用登录与断言
- `tools/scripts/regression/`：回归子步骤（auth-rbac / rules / outbox / health-sse）
- `tools/scripts/regression/run-regression.ps1`：回归总入口
- `tools/scripts/perf/run-baseline.ps1`：性能基线总入口

兼容入口保留：

- `tools/regression-smoke.ps1`
- `tools/perf-baseline.ps1`

说明：

- `Enabled`：是否启用限流
- `WindowSeconds`：固定窗口长度（秒）
- `LoginPerWindow`：`/api/auth/login` 每窗口 IP 限额
- `ApiPerWindow`：普通 `/api/*` 每窗口 token/IP 限额
- `SsePerWindow`：`/api/stream/events` 每窗口 token/IP 限额

### 5.2 限流命中响应

超限返回：

- HTTP `429 Too Many Requests`
- 头：`Retry-After`
- Body：`{ "error":"rate_limited", "scope":"login|api|sse", "retryAfterSeconds":N }`

### 5.3 快速验证（PowerShell）

```powershell
$baseUrl = "http://localhost:5100"

# 连续登录（容易触发 login 限流）
1..25 | ForEach-Object {
  try {
    Invoke-RestMethod -Method Post `
      -Uri "$baseUrl/api/auth/login" `
      -ContentType "application/json" `
      -Body (@{ username = "admin"; password = "bad-password" } | ConvertTo-Json) | Out-Null
    "login attempt $_ : ok"
  } catch {
    "login attempt $_ : $($_.Exception.Response.StatusCode.value__)"
  }
}
```

### 5.4 审计查询（限流命中）

```powershell
# 先登录拿 token（使用正确密码）
$login = Invoke-RestMethod -Method Post `
  -Uri "$baseUrl/api/auth/login" `
  -ContentType "application/json" `
  -Body (@{ username = "admin"; password = "change-me-123" } | ConvertTo-Json)

$h = @{ Authorization = "Bearer $($login.token)" }
Invoke-RestMethod -Method Get -Uri "$baseUrl/api/audit/logs?action=api_rate_limited&limit=50" -Headers $h |
  ConvertTo-Json -Depth 10
```

---

## 6) P2 密钥轮换 v2（DB 驱动 + SecretValue 加密存储）

当前设备 HELLO 鉴权支持双配置：

- `Auth:DeviceSecrets`（单密钥，兼容旧配置）
- `Auth:DeviceSecretVersions`（推荐，支持多版本并存 + 生效期）

并支持 DB 驱动（`P2-5 v2`）：

- 主服务优先读取 `DeviceSecretHistory`（定时刷新缓存）
- 通过 API 写入轮换记录后，可直接驱动主服务生效（无需手改 `appsettings`）
- `DeviceSecretHistory.SecretValue` 使用 AES 静态加密保存（`enc:v1:`）

示例（`appsettings.json`）：

```json
"Auth": {
  "Enabled": true,
  "RequireSignedHello": true,
  "DeviceSecrets": {
    "demo-device-1": "change-me"
  },
  "DeviceSecretVersions": {
    "demo-device-1": [
      {
        "Version": "v1",
        "Secret": "change-me",
        "ValidFromUtc": "2026-01-01T00:00:00Z",
        "ValidToUtc": "2026-04-01T00:00:00Z"
      },
      {
        "Version": "v2",
        "Secret": "change-me-v2",
        "ValidFromUtc": "2026-03-20T00:00:00Z",
        "ValidToUtc": null
      }
    ]
  }
}
```

轮换建议：

- 先发布新版本服务端，允许 `v1 + v2` 并存一段时间
- 现场终端切换到新密钥后，验证 HELLO 正常
- 最后为旧密钥设置 `ValidToUtc`（或从配置删除）

### 6.1 API 轮换记录（审计与留痕）

新增接口（需 Bearer Token）：

- `POST /api/security/device-secrets/{deviceId}/rotate`
- `GET /api/security/device-secrets/{deviceId}/history`

示例：

```powershell
$baseUrl = "http://localhost:5100"
$deviceId = "demo-device-1"

# 1) 登录
$login = Invoke-RestMethod -Method Post `
  -Uri "$baseUrl/api/auth/login" `
  -ContentType "application/json" `
  -Body (@{ username = "admin"; password = "change-me-123" } | ConvertTo-Json)
$h = @{ Authorization = "Bearer $($login.token)"; Accept = "application/json" }

# 2) 记录一次轮换（落库 secretHash + 加密后的 secretValue；API 查询不返回 secretValue）
Invoke-RestMethod -Method Post `
  -Uri "$baseUrl/api/security/device-secrets/$deviceId/rotate" `
  -Headers $h `
  -ContentType "application/json" `
  -Body (@{
    version = "v2"
    secret = "change-me-v2"
    validFromUtc = "2026-03-20T00:00:00Z"
    validToUtc = $null
    revokePreviousAtUtc = "2026-04-01T00:00:00Z"
  } | ConvertTo-Json)

# 3) 查询历史
Invoke-RestMethod -Method Get `
  -Uri "$baseUrl/api/security/device-secrets/$deviceId/history?limit=20" `
  -Headers $h | ConvertTo-Json -Depth 10
```

### 6.2 一键验证脚本（登录 -> rotate -> 等待刷新 -> HELLO）

脚本路径：`tools/verify-secret-rotation-v2.ps1`

默认流程：

1. 调用 API 登录拿 token
2. 调用 rotate 接口写入新密钥
3. 等待主服务刷新缓存（默认 20 秒）
4. 用新密钥执行 `CsmsClientDemo --cmd hello`（预期成功）
5. 用旧密钥执行 HELLO（若处于并存窗口，可能仍成功）

示例：

```powershell
# 在仓库根目录执行
powershell -ExecutionPolicy Bypass -File tools/verify-secret-rotation-v2.ps1 `
  -ApiBaseUrl "http://localhost:5100" `
  -ApiUsername "admin" `
  -ApiPassword "change-me-123" `
  -DeviceId "demo-device-1" `
  -OldSecret "change-me" `
  -NewSecret "change-me-v2" `
  -NewVersion "v2" `
  -RefreshWaitSeconds 20 `
  -TcpHost "127.0.0.1" `
  -TcpPort 9000
```

可选参数：

- `-UseTls`：TCP HELLO 使用 TLS
- `-RollbackAfterVerify`：验证后自动写回旧密钥（用于联调环境）

---

## 7) P2-6 账号管理与 RBAC（首版）

新增接口（需 admin 角色）：

- `GET /api/users`
- `POST /api/users`
- `PUT /api/users/{userId}/status`
- `PUT /api/users/{userId}/password`
- `PUT /api/users/{userId}/profile`
- `DELETE /api/users/{userId}`

示例：

```powershell
$baseUrl = "http://localhost:5100"
$login = Invoke-RestMethod -Method Post `
  -Uri "$baseUrl/api/auth/login" `
  -ContentType "application/json" `
  -Body (@{ username = "admin"; password = "change-me-123" } | ConvertTo-Json)
$h = @{ Authorization = "Bearer $($login.token)"; Accept = "application/json" }

# 1) 创建 viewer 用户
Invoke-RestMethod -Method Post `
  -Uri "$baseUrl/api/users" `
  -Headers $h `
  -ContentType "application/json" `
  -Body (@{
    username = "viewer1"
    password = "Viewer1@StrongPass"
    role = "viewer"
    isEnabled = $true
  } | ConvertTo-Json)

# 2) 查询用户列表
$users = Invoke-RestMethod -Method Get -Uri "$baseUrl/api/users" -Headers $h
$users | ConvertTo-Json -Depth 10

# 3) 禁用指定用户（示例取第一个非 admin）
$target = $users.items | Where-Object { $_.username -ne "admin" } | Select-Object -First 1
if ($null -ne $target) {
  Invoke-RestMethod -Method Put `
    -Uri "$baseUrl/api/users/$($target.id)/status" `
    -Headers $h `
    -ContentType "application/json" `
    -Body (@{ isEnabled = $false } | ConvertTo-Json)
}

# 4) 修改用户名和角色（示例）
if ($null -ne $target) {
  Invoke-RestMethod -Method Put `
    -Uri "$baseUrl/api/users/$($target.id)/profile" `
    -Headers $h `
    -ContentType "application/json" `
    -Body (@{
      username = "viewer1-renamed"
      role = "viewer"
    } | ConvertTo-Json)
}

# 5) 重置密码（密码策略：>=10 且含大小写/数字/符号）
if ($null -ne $target) {
  Invoke-RestMethod -Method Put `
    -Uri "$baseUrl/api/users/$($target.id)/password" `
    -Headers $h `
    -ContentType "application/json" `
    -Body (@{
      newPassword = "Viewer1@StrongPass"
    } | ConvertTo-Json)
}

# 6) 删除用户（注意：不能删自己，且不能删最后一个启用的 admin）
if ($null -ne $target) {
  Invoke-RestMethod -Method Delete `
    -Uri "$baseUrl/api/users/$($target.id)" `
    -Headers $h
}
```
