# CraneService 分阶段实施路线图（P0 / P1 / P2）

本文档将当前设计按优先级与周次拆解为可执行清单，覆盖：
- 字段贯穿与查询增强
- 最小账号鉴权
- 动作聚合、规则引擎与实时推送
- MQ 解耦、自检、审计、限流、密钥轮换

> 发布状态总览与已完成清单请优先参考：`docs/operations/Release-Status.md`。

---

## 总览

> 说明：本文件同时保留“历史实施清单”和“剩余规划”两部分。  
> 已完成能力以“当前实施状态”为准；后续章节中的“建议/可选”用于下一阶段演进参考。

### 当前实施状态（已补充）

- `P0`：已完成（字段贯穿、最小账号鉴权、查询返回增强、文档同步）
- `P1-1`：已完成（`CraneMechanismAction` 表 + `operationId` 聚合 + 动作查询接口）
- `P1-2`：已完成 v1（持续超限 + 配置化规则 + API 规则管理接口）
- `P1-3`：已完成 SSE v1（`/api/stream/events`，数据库增量轮询推送）
- 规则中心“优先 DB 规则 + 定时刷新缓存”：已落地
- `P2-2`：已完成第一版（`/api/system/health` + `/api/system/health/history` + `SystemHealthLog`）
- `P2-3`：已完成第一版（`AuditLog` + 登录/登出/规则变更审计 + `/api/audit/logs`）
- `P2-4`：已完成第二版（API 限流配置化 + 登录/SSE 独立限额 + 限流命中审计）
- `P2-5`：已完成 v2（主服务优先 DB 密钥 + 定时刷新缓存 + API 轮换即生效）

### 周次与目标

| 阶段 | 周次 | 目标 |
|---|---|---|
| P0 | 第 1 周 | 字段贯穿（协议→内存→落库→查询）+ 最小账号鉴权 + 查询返回增强 |
| P1 | 第 2-3 周 | 动作表与聚合、规则引擎 v1、SSE 实时推送 |
| P2 | 第 4 周+ | MQ 解耦、自检与健康告警、审计、限流、密钥轮换 |

### 统一字段（贯穿主线）

新增 3 个可选字段（先以 string 落地）：
- `operatorId: string?`
- `operationId: string?`
- `mechanismName: string?`（后续可枚举化）

---

## P0（第 1 周）

### P0-1 统一“操作人/操作ID/机构名”字段（协议→内存→落库→查询）

#### 协议（CSMS Data JSON）

在 Data payload 中新增可选字段：
- `operatorId`
- `operationId`
- `mechanismName`

#### 代码改造清单

- `CraneService/src/Core/Models/DeviceData.cs`
  - 新增 3 个属性，与 `parameters` / `statuses` / `sources` 同级。
- `CraneService/src/Host/TcpServer.cs`
  - 解析 Data payload 时映射上述字段到 `DeviceData`。
- `CraneService/src/Infrastructure/Storage/DbDataStore.cs`
  - `INSERT CraneData` 时写入 3 字段。
- `CraneService/src/Infrastructure/Storage/FileDataStore.cs`
  - JSONL 记录补上 3 字段（便于审计追溯）。

#### SQLite 表结构变更

- `CraneData` 新增列：
  - `OperatorId TEXT NULL`
  - `OperationId TEXT NULL`
  - `MechanismName TEXT NULL`
- 建议：`CraneAlarm` 同步新增上述 3 列，便于事件上下文追溯。

#### 迁移策略

在 `DbDataStore.Initialize()` 中对上述列执行 `EnsureColumnExists(...)` 自动演进，避免手工迁移阻塞发布。

---

### P0-2 最小账号鉴权（先保护 API，不影响设备 HMAC）

#### 账号模型

- `UserAccount`：`Id, Username, PasswordHash, Salt, Role, IsEnabled, CreatedUtc, UpdatedUtc`
- `UserSession`：`Token, UserId, ExpiresUtc, CreatedUtc, LastSeenUtc`

#### 建议代码位置（历史参考）

- 当前目录：`tools/CraneService.Api/Endpoints/Auth/*`、`tools/CraneService.Api/Middleware/*`、`tools/CraneService.Api/Startup/*`
- 或直接放在 API 项目中（结构保持清晰即可）

#### 文件改造清单

- `tools/CraneService.Api/Endpoints/Auth/AuthEndpoints.cs`
  - 登录/登出/当前用户接口
- `tools/CraneService.Api/Middleware/ApiMiddlewares.cs`
  - `Authorization: Bearer <token>` 校验与限流
- `tools/CraneService.Api/Common/ApiFunctions.cs`
  - 密码哈希与会话读写等公共能力（SQLite）

#### SQLite 表结构

新增：
- `UserAccount`
- `UserSession`

#### API 接口

- `POST /api/auth/login`：用户名 + 密码 -> token
- `POST /api/auth/logout`：注销当前 token
- `GET /api/auth/me`：返回当前用户

#### 权限最小落地

- 角色先定义两种：`admin` / `viewer`
- 保护范围：除 `POST /api/auth/login` 外，所有 `/api/*` 必须携带 token

---

### P0-3 查询返回增强（带出 3 字段）

#### 目标接口

- `GET /api/devices/{deviceId}/data/latest`
- `GET /api/devices/{deviceId}/data`
- `GET /api/events`
- `GET /api/events/{id}`（若 `CraneAlarm` 同步落库 3 字段）

#### 改造点

- 修改 `tools/CraneService.Api/Endpoints/Device/DeviceEndpoints.cs` 与 `tools/CraneService.Api/Endpoints/Device/EventStreamEndpoints.cs` 的查询与 DTO 映射
- SQL `SELECT` 增加：
  - `OperatorId`
  - `OperationId`
  - `MechanismName`
- JSON 响应中输出上述字段

---

### P0-4 文档与验收脚本

#### 文档更新

- `docs/protocol/Protocol-CSMS-v1.md`：补 Data 示例字段
- `docs/protocol/Field-Dictionary.md`：补字段字典与含义
- `docs/reference/SQL-Queries.md`：补按 `operatorId` / `mechanismName` 过滤示例

#### 工具脚本更新

- `tools/CsmsClientDemo/Program.cs`
  - Data 示例 payload 增加 `operatorId` / `operationId` / `mechanismName`
  - 便于一条命令验证落库与 API 返回

#### P0 验收标准

- 使用 `CsmsClientDemo --cmd data --print json` 上报后：
  - SQLite 的 `CraneData` 新列有值
  - API `GET /api/devices/{id}/data/latest` 返回包含 `operatorId` / `operationId` / `mechanismName`
- API 未登录访问返回 `401`
- 登录后可正常访问所有查询接口

---

## P1（第 2-3 周）

### P1-1 机构动作表与写入（动作开始/结束）

#### 表结构

`CraneMechanismAction`：
- `Id` (PK)
- `OperationId` (UNIQUE)
- `DeviceId`
- `MechanismName`
- `OperatorId`
- `StartUtc`
- `EndUtc`
- `StartDataId`
- `EndDataId`
- `Status`

#### 写入策略

- A（建议先落地）：以 `operationId` 作为主线
  - 同一 `operationId` 的 Data 视为同一次动作
  - 首次出现写 Start，后续更新 End（可基于超时窗口封口）
- B（后续增强）：基于参数/状态规则识别开始与结束
  - 例：速度 > 阈值开始，速度 = 0 且持续 N 秒结束

#### 文件改造清单

- 主服务新增 `src/Application/Actions/*`（聚合器/状态机）
- 在 `DeviceDataService` 处理 Data 后调用动作聚合逻辑
- 存储新增 `src/Infrastructure/Storage/DbActionRepository.cs`
- 配置新增 `ActionAggregationOptions`（超时窗口、识别阈值）

---

### P1-2 规则引擎 v1（持续/跳变/组合）

#### v1 能力范围

- 持续超限：参数连续超过阈值（T）达（N）秒触发
- 跳变：相邻采样差值超过阈值触发
- 状态组合：多个 status 同时 active 触发
- 恢复/清除：条件解除后自动 clear，并与告警闭环融合

#### 文件改造清单

- 新增 `src/Application/Monitoring/Rules/*`（Rule / Evaluator / State）
- 复用或扩展 `src/Application/Monitoring/AlarmService.cs`
  - 由规则引擎产出 `AlarmTrigger` / `Clear`
- 配置新增 `Rules` 节点（阈值、窗口、开关）

---

### P1-3 实时推送（先 SSE，后 WebSocket）

#### 方案

- API 新增：`GET /api/stream/events`（`text/event-stream`）
- 服务端将“新数据 / 新事件 / 告警变化”写入进程内广播通道（`Channel`/Buffer）

#### 文件改造清单

- `tools/CraneService.Api/Endpoints/Device/EventStreamEndpoints.cs`：新增 SSE endpoint
- 可选新增 `tools/CraneService.Api/Endpoints/Device/EventStreamHub.cs`（通道管理 + 订阅）

#### 事件源策略

- 初期：按主键增量轮询数据库并推送（实现快、侵入低）
- 后期：主服务写入时同步 publish（实时性更强）

#### P1 接口

- 动作：
  - `GET /api/devices/{deviceId}/actions?from&to&mechanismName&operatorId&limit`
  - `GET /api/actions/{operationId}`
- 规则（最小管理集，先只读可行）：
  - `GET /api/rules`
  - `POST /api/rules`（可选）
- 实时：
  - `GET /api/stream/events`（SSE）

#### P1 验收标准

- 能按 `operationId` 查询动作起止
- 新增一条 Data 能触发规则告警并落库，告警状态机正确
- SSE 可持续输出事件/告警变化（浏览器或 PowerShell 可验证）

---

## P2（第 4 周+）

### P2-1 MQ 解耦（建议实施）

#### 目标

- 将写库与下游处理解耦
- 支持重试、削峰、异步分发

#### 方案

- 本地优先：SQLite Outbox（`OutboxMessage`）+ 后台投递
- 规模提升后：接入 RabbitMQ 或 Kafka（二选一）

#### 文件改造清单

- 新增 `src/Infrastructure/Messaging/*`
  - 发布/消费组件
  - Outbox worker

---

### P2-2 系统自检与健康告警

#### 自检项

- DB 可连接与可写
- 磁盘空间
- 配置有效性
- 证书可用性（TLS）

#### 表结构

`SystemHealthLog(Id, CheckType, Status, Message, CreatedUtc)`

#### 接口

- `GET /api/system/health`
- `GET /api/system/health/history`

---

### P2-3 审计日志

#### 表结构

`AuditLog(Id, ActorType, ActorId, Action, Resource, Result, Ip, CreatedUtc, MetadataJson)`

#### 覆盖点

- 登录/登出
- 告警确认与处置
- 规则变更
- 用户管理
- 密钥轮换

---

### P2-4 限流

#### API 限流

- 按 token/IP 进行请求速率限制
- 优先保护查询接口与 SSE

#### 设备侧限流（可选）

- 按 `deviceId` 控制上报速率
- 超限时执行丢弃或降采样策略

---

### P2-5 密钥轮换

#### 设备 HMAC Secret 轮换

- 引入“版本 + 生效期”策略
- 允许双密钥并存过渡，避免上报中断

#### 接口

- `POST /api/security/device-secrets/{deviceId}/rotate`

#### 表结构（已落地）

`DeviceSecretHistory(DeviceId, SecretVersion, SecretHash, SecretValue, ValidFromUtc, ValidToUtc, Status, CreatedBy, CreatedUtc)`

---

## 里程碑验收清单（汇总）

### P0 验收

- 新增三字段能从协议进入内存并落库
- API 查询接口返回三字段
- API 最小鉴权生效（未登录 401，登录后可访问）

### P1 验收

- 动作聚合可按 `operationId` 查询起止
- 规则引擎可触发与清除告警，并形成闭环（支持 DB 规则动态生效）
- SSE 可稳定推送数据/事件/告警变化

### P2 验收

- 异常（DB/磁盘等）可事件化并可查询
- 敏感操作可追溯到操作人（AuditLog）
- 限流生效且不影响正常业务
- 设备密钥支持平滑轮换不中断

---

## 实施建议（风险与顺序）

- 优先保障 P0 全链路打通，再进入 P1 能力建设。
- P1 建议先做动作聚合 A 策略（`operationId` 归并），快速形成业务闭环。
- SSE 先用“数据库增量轮询”方案，后续再优化为写入即发布。
- P2 的 Outbox 与审计日志可并行推进，优先落审计以满足可追溯要求。

