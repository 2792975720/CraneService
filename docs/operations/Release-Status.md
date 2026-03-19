# CraneService 发布状态清单（Single Source of Truth）

本文档作为 `docs` 目录的统一发布状态页，集中维护以下内容：

- 已完成能力（按 P0/P1/P2）
- 已上线 HTTP API 清单
- 已落库表结构清单
- 当前明确未完成/待规划项

> 维护约定：后续每次迭代，优先更新本文件；其它文档仅引用本页，减少重复维护与口径漂移。

---

## 0) 文档元信息

- 文档版本：`v3`
- 最后更新：`2026-03-19`
- 适用环境：`development`（当前仓库默认）
- 发布判定口径：
  - `已实现`：代码与表结构已落地
  - `已联调`：有脚本或接口级联调通过
  - `已验收`：满足当前后端验收清单

---

## 0.1 当前目录分层（2026-03）

- 主服务源码：`src/Host`、`src/Configuration`、`src/Application`、`src/Core`、`src/Infrastructure`、`src/Services`、`src/Protocol`
- API 项目：`tools/CraneService.Api`（已按 `Endpoints/*`、`Middleware/*`、`Startup/*` 分层）
- 运维脚本：`tools/scripts/*`（`common`、`regression`、`perf`）
- 文档：`docs/*`

说明：
- 路径迁移对照与脚本入口见 `docs/reference/Scripts.md`。
- 快速启动与目录总览见 `README.md`。
- 分层职责与依赖边界见 `docs/architecture/ARCHITECTURE.md`。
- 上线执行与回滚清单见 `docs/operations/GO-LIVE-CHECKLIST.md`。

---

## 1) 当前版本总览

- **P0**：`已实现/已联调`（字段贯穿、最小账号鉴权、查询增强）
- **P1-1**：`已实现/已联调`（机构动作聚合与查询）
- **P1-2**：`已实现/已联调`（持续超限 + 跳变/组合规则 + DB 规则 + 规则管理 API）
- **P1-3**：`已实现/已联调`（SSE 实时推送）
- **P2-2**：`已实现/已联调`（系统健康检查 + 历史）
- **P2-3**：`已实现/已联调`（审计日志）
- **P2-4**：`已实现/已联调`（配置化限流 + 限流审计）
- **P2-5**：`已实现/已联调`（主服务优先读取 DB 轮换密钥 + 定时刷新缓存 + API 轮换即生效）
- **P2-6**：`已实现（首版）/已联调`（账号管理 API + 基础 RBAC）

---

## 2) 已完成能力清单

### 2.1 接入与协议

- TCP + CSMS v1 帧协议接入
- HELLO 鉴权（白名单 + HMAC）
- HELLO 密钥轮换过渡（`DeviceSecrets` + `DeviceSecretVersions`）
- 主服务密钥源升级：优先 `DeviceSecretHistory`（DB），按刷新周期自动加载
- `DeviceSecretHistory.SecretValue` 采用 AES 静态加密存储（`enc:v1:`）
- Seq 幂等、协议错误统计、事件可追溯

### 2.2 存储与可靠性

- SQLite + JSONL 双落地
- 落库成功后再 ACK（失败返回错误，不确认）
- 自动建表/补列（`EnsureDatabaseSchema` / `EnsureColumnExists`）
- SQLite Outbox 异步分发（事件写入解耦）+ DLQ（最大重试后死信）+ 管理 API（查询/单条重放/批量重放/指标）+ 健康阈值检查并写系统告警（支持自动定时任务、最近运行态与历史查询）+ 保留期清理任务

### 2.3 监控与告警

- 告警状态机（触发/清除/确认/处置）
- 规则引擎 v1（持续超限、数据库规则动态加载）
- 规则引擎 v2（Threshold / Jump / Composite / Expression，含嵌套分组）
- 机构动作聚合（按 `operationId`）

### 2.4 API 与安全

- Bearer Token 鉴权（登录/登出/me）
- 账号管理 API（用户列表、创建、启停、重置密码）
- 账号管理 API v2（用户名修改、角色变更、用户删除）
- 规则管理 API（查询、upsert、启停）
- SSE 实时事件推送
- API 限流（按 token/IP，支持配置化）
- 审计日志（登录/登出/规则/限流/密钥轮换）
- 基础 RBAC（`admin` 写权限，`viewer` 只读）

### 2.5 运维与可观测性

- 健康检查（数据库、磁盘）与历史记录
- 保留期清理（OutboxHealthHistory/AuditLog/CraneAlarmHistory，支持手工触发与定时任务）
- 常用 SQL 查询文档与联调脚本文档

---

## 3) 已上线 HTTP API（后端）

### 3.1 认证

- `POST /api/auth/login`
- `POST /api/auth/logout`
- `GET /api/auth/me`
- `GET /api/users`
- `POST /api/users`
- `PUT /api/users/{userId}/status`
- `PUT /api/users/{userId}/password`

说明：

- 认证接口中，`/api/auth/login` 不需要 Bearer Token。
- 其余 `/api/*` 默认需要 Bearer Token（除非后续显式放开）。

### 3.2 设备与数据

- `GET /api/devices`
- `GET /api/devices/{deviceId}`
- `GET /api/devices/{deviceId}/data/latest`
- `GET /api/devices/{deviceId}/data`
- `GET /api/devices/{deviceId}/state`
- `GET /api/dashboard/summary`

### 3.3 动作

- `GET /api/devices/{deviceId}/actions`
- `GET /api/actions/{operationId}`

### 3.4 告警与事件

- `GET /api/devices/{deviceId}/alarms/active`
- `GET /api/devices/{deviceId}/alarms/history`
- `GET /api/alarms/{alarmId}/history`
- `GET /api/events`
- `GET /api/events/{id}`
- `GET /api/stream/events`（SSE）

说明：

- `/api/stream/events` 为长连接接口，受独立限流策略约束。

### 3.5 规则、健康、审计、安全

- `GET /api/rules`
- `PUT /api/rules/{ruleId}`
- `POST /api/rules/{ruleId}/enable`
- `GET /api/system/health`
- `GET /api/system/health/history`
- `GET /api/audit/logs`
- `POST /api/security/device-secrets/{deviceId}/rotate`
- `GET /api/security/device-secrets/{deviceId}/history`

说明：

- 规则变更、登录登出、限流命中、密钥轮换会落 `AuditLog`。
- 密钥轮换历史查询不返回 `SecretValue`。

---

## 4) 已落库核心表清单

### 4.1 核心业务

- `CraneDevice`
- `CraneData`
- `CraneAlarm`
- `CraneDeviceState`
- `CraneMechanismAction`

### 4.2 告警闭环

- `CraneAlarmState`
- `CraneAlarmHistory`

### 4.3 规则与运维

- `AlarmRuleConfig`
- `SystemHealthLog`
- `AuditLog`
- `DeviceSecretHistory`

敏感字段说明：

- `DeviceSecretHistory.SecretValue` 为敏感字段，仅用于主服务 HELLO 验签。
- `SecretValue` 采用 AES 静态加密存储（`enc:v1:`），禁止在接口与日志中明文回传。

### 4.4 API 账号体系

- `UserAccount`
- `UserSession`

---

## 5) 运行前置条件（必查）

- API 与主服务需指向同一数据库（至少在目标环境下保持一致）。
- 已配置 `AuthApi:SecretValueEncryptionKey`（API 加密写入使用）。
- 已配置 `Auth:SecretValueEncryptionKey`（主服务解密读取使用）。
- 两端加密密钥需一致，否则轮换后主服务无法解密生效。
- 已配置 `Auth:DatabaseRefreshSeconds`（建议 10~30 秒）。
- 生产环境建议将加密密钥放入安全配置源，不直接写仓库文件。

---

## 5) 当前待补齐项（明确未完成）

- WebSocket 实时推送（当前为 SSE）
- MQ/Outbox 异步解耦
- 更细粒度 RBAC 权限矩阵（当前为 admin/viewer 基础版）
- 登录身份与设备上报“操作人”的强绑定校验
- 前端 3D 看板、视频联动（非本仓库）

---

## 6) 已知限制与风险

- 当前实时能力基于 SSE，不包含 WebSocket 双向能力。
- 已引入 SQLite Outbox + DLQ，后续可平滑升级至 MQ 以进一步提升跨进程吞吐。
- 目前账号体系为最小可用，权限粒度尚未细化到资源级。
- 密钥轮换已支持 DB 驱动，但密钥托管仍属于应用侧管理，需配合运维加固（密钥轮换制度、配置隔离、备份脱敏）。

---

## 7) 下一阶段执行入口（建议）

- P2-6 账号与权限增强：账号管理 API + RBAC（优先级：高）
- P2-7 上报身份强绑定：登录态与设备上报链路关联校验（优先级：高）
- P2-8 消息解耦：从 SQLite Outbox 升级到 MQ（优先级：中）
- P2-9 实时能力升级：WebSocket（若需求方强制）与订阅鉴权（优先级：中）

---

## 8) 发布前最小回归清单（后端）

- 登录成功，未登录访问受保护接口返回 `401`。
- 规则 upsert/启停可用，且能在查询接口看到结果。
- SSE 连接可建立并持续收到事件/心跳。
- 健康检查接口返回 `ok/warn/error`，历史可查询。
- 审计日志可查询到登录、规则操作记录。
- 触发限流后返回 `429`，且有 `api_rate_limited` 审计记录。
- 调用密钥轮换接口后，等待刷新窗口内新密钥 HELLO 成功。
- 旧密钥在并存窗口外可按预期失效。
- `DeviceSecretHistory.SecretValue` 不通过 API 返回。
- 关键表（Device/Data/Alarm/Rule/Health/Audit/Secret）可正常读写。

---

## 9) 维护流程建议

每次迭代后按顺序执行：

1. 先更新本页（能力/API/表状态）
2. 若有必要，再更新专题文档（如协议、脚本、SQL）
3. 在其它文档仅保留“引用本页”的说明，避免重复列状态

