# CraneService 上线检查清单

本文档用于生产上线前后的统一执行清单，覆盖配置、数据库、安全、回归、发布、回滚与故障排查。

---

## 1) 上线前必检（Pre-Flight）

- 环境与版本
  - [ ] 目标机器已安装对应 .NET 运行环境（主服务/API）
  - [ ] 使用的代码版本与发布包版本一致（记录 commit/tag）
  - [ ] `docs/operations/Release-Status.md` 标记功能状态与当前版本一致

- 配置与密钥
  - [ ] 主服务配置：`appsettings.Production.json` 已就绪
  - [ ] API 配置：`tools/CraneService.Api/appsettings.Production.json` 已就绪
  - [ ] `Database:ConnectionString` 指向生产库路径
  - [ ] `AuthApi:SeedAdmin` 已替换默认弱密码
  - [ ] `AuthApi:SecretValueEncryptionKey` 已配置有效 16/24/32 字节密钥
  - [ ] 限流/保留期/OutboxHealth 参数已按生产规模确认

- 路径与权限
  - [ ] `data/`（或生产自定义数据目录）可写
  - [ ] SQLite 数据库目录可写、可备份
  - [ ] 运行账号具备日志与数据目录最小权限

---

## 2) 数据库与结构检查

- 表结构
  - [ ] 启动后自动建表成功（无 `no such table`）
  - [ ] 核心表存在：`CraneData`、`CraneAlarm`、`CraneAlarmState`、`CraneAlarmHistory`
  - [ ] 运维表存在：`AuditLog`、`OutboxMessage`、`OutboxDeadLetter`、`OutboxHealthHistory`
  - [ ] 安全表存在：`UserAccount`、`UserSession`、`DeviceSecretHistory`

- 索引与容量
  - [ ] 高频查询索引存在（设备、事件、告警、Outbox）
  - [ ] 保留期清理策略启用并参数合理（建议 30/90/180 天）

---

## 3) 发布前回归（最小集）

- 鉴权与 RBAC
  - [ ] 登录/登出/me 正常
  - [ ] viewer 仅只读，admin 可写
  - [ ] 用户管理（创建/禁用/改密/改角色/删除）可用

- 规则与告警
  - [ ] Threshold/Jump/Composite/Expression 四类规则可查询与更新
  - [ ] 规则触发后告警状态流转正确（触发/清除）

- Outbox 与健康
  - [ ] Outbox pending/deadletter/metrics 接口可用
  - [ ] 单条/批量重放可用
  - [ ] `/api/outbox/health/check` 与 `/api/outbox/health/history` 正常

- 实时与系统
  - [ ] `/api/stream/events` SSE 可持续连接并有 keepalive
  - [ ] `/api/system/health`、`/api/system/health/history` 正常

建议执行：
- `tools/scripts/regression/run-regression.ps1`
- `tools/scripts/perf/run-baseline.ps1`

---

## 4) 上线执行步骤（建议）

1. 停止旧服务（主服务/API）
2. 备份数据库与关键配置（见第 5 节）
3. 部署新版本文件
4. 启动主服务，再启动 API
5. 执行健康检查：
   - `GET /api/system/health?persist=true`
   - `GET /api/outbox/health/last`
6. 执行回归最小集（第 3 节）
7. 观察 15~30 分钟：
   - 错误日志
   - Outbox dead 数量
   - SSE 连接稳定性
8. 宣布上线完成

---

## 5) 回滚策略（必须预先准备）

- 备份项
  - [ ] SQLite 库文件备份（至少 1 份，含时间戳）
  - [ ] 生产配置备份（不入库明文密钥需单独安全存放）
  - [ ] 当前发布包备份

- 回滚触发条件（示例）
  - [ ] API 连续 5 分钟 5xx 显著高于基线
  - [ ] 数据写入中断或 Outbox dead 快速增长
  - [ ] 鉴权异常导致业务不可用

- 回滚步骤
  1. 停止新版本服务
  2. 恢复旧版本可执行文件
  3. 必要时恢复数据库与配置备份
  4. 启动旧版本并执行健康检查
  5. 记录回滚原因与影响范围

---

## 6) 常见故障速查

- `no such table`
  - 检查 `Database:ConnectionString` 是否指向正确数据库
  - 确认启动日志中自动建表逻辑已执行

- `database is locked`
  - 检查是否启用 WAL 与 busy_timeout
  - 检查是否有长事务/并发写峰值异常

- 登录失败或 token 异常
  - 检查 `UserAccount` 状态、密码策略、会话过期时间
  - 检查 API 时钟与服务器时钟

- 设备密钥轮换后不生效
  - 检查 `DeviceSecretHistory` 记录状态与有效期
  - 检查主服务密钥刷新周期配置

---

## 7) 上线记录模板

- 上线时间：
- 上线人：
- 版本（commit/tag）：
- 配置版本：
- 数据库备份文件：
- 回归结果：
- 观察窗口结果：
- 是否回滚：
- 备注：

