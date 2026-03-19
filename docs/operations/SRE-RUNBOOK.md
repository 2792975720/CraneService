# SRE 运行手册（Runbook）

面向值班与运维同学，提供常见场景下的标准操作流程。

---

## 1) 服务启动顺序

1. 启动主服务（TCP 接入）
2. 启动 API 服务（HTTP 查询与管理）
3. 健康检查：
   - `GET /api/system/health?persist=true`
   - `GET /api/outbox/health/last`

---

## 2) 常用巡检项（每班次）

- API 5xx 是否异常升高
- Outbox dead 是否持续增长
- SSE 是否可持续连接并推送
- 数据库文件大小增长是否异常
- 保留期清理是否按预期运行

---

## 3) 标准排障流程

### 3.1 API 无数据/空列表

- 检查 API 与主服务是否连接同一数据库路径
- 检查 `appsettings.*.json` 的 `Database:ConnectionString`
- 检查主服务是否仍在写入 `CraneData`

### 3.2 `no such table`

- 确认进程启动日志中自动建表逻辑已执行
- 确认连接字符串未指向错误空库

### 3.3 `database is locked`

- 确认 WAL 与 busy_timeout 已启用
- 检查是否出现长事务或高并发写峰值

### 3.4 设备轮换密钥后不生效

- 检查 `DeviceSecretHistory` 的 `ValidFromUtc/ValidToUtc/Status`
- 检查主服务密钥刷新间隔配置

---

## 4) 应急动作

- 限流临时收紧：调整 API `RateLimit` 配置后重启 API
- Outbox 堵塞缓解：
  - 先看 `/api/outbox/metrics`
  - 必要时执行 deadletter 重放接口
- 回滚：按 `docs/operations/GO-LIVE-CHECKLIST.md` 执行标准回滚流程

---

## 5) 值班交接模板

- 当前版本：
- 当前告警：
- Outbox 指标（pending/dead）：
- 近 24h 异常：
- 临时配置变更：
- 待跟进事项：

