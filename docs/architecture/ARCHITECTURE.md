# CraneService 架构与目录边界

本文档用于约束当前仓库的目录职责、依赖方向与变更边界，降低后续迭代的耦合风险。

---

## 1) 顶层结构

```text
CraneService/
  src/                         # 主服务源码
  tools/CraneService.Api/      # HTTP API
  tools/scripts/               # 运维/回归/性能脚本
  docs/                        # 文档
  data/                        # 运行数据（默认）
```

---

## 2) 主服务分层（src）

- `src/Host`
  - **职责**：进程入口、宿主启动、TCP 监听与会话驱动
  - **可依赖**：`Configuration`、`Application`、`Services`、`Protocol`
  - **禁止**：直接写复杂业务规则（应下沉到 `Application`）

- `src/Configuration`
  - **职责**：配置对象（`*Options`）
  - **可依赖**：仅基础库
  - **禁止**：业务逻辑与 IO

- `src/Application`
  - **职责**：业务流程编排（告警、规则、动作聚合等）
  - **可依赖**：`Core`、`Services`（接口）
  - **禁止**：直接依赖具体存储实现细节

- `src/Core`
  - **职责**：核心模型、枚举、领域值对象
  - **可依赖**：仅基础库
  - **禁止**：基础设施和外部系统引用

- `src/Infrastructure`
  - **职责**：SQLite/文件等存储实现、外部集成实现
  - **可依赖**：`Core`、`Application` 契约
  - **禁止**：反向驱动 `Host` 或改写业务策略

- `src/Protocol`
  - **职责**：CSMS 帧协议编解码与消息契约
  - **可依赖**：`Core`
  - **禁止**：持久化与 API 逻辑

- `src/Services`
  - **职责**：跨层服务接口/服务实现（例如 SecretProvider、Outbox 分发器）
  - **可依赖**：`Core`
  - **禁止**：变成“杂项目录”，新增前先判断应否归入 `Application` 或 `Infrastructure`

---

## 3) API 服务分层（tools/CraneService.Api）

- `Program.cs`
  - **职责**：组合根（装配调用），不承载业务细节

- `Startup/`
  - **职责**：启动初始化、后台周期任务注册

- `Middleware/`
  - **职责**：横切逻辑（限流、Token 鉴权）

- `Endpoints/`
  - **职责**：按业务域暴露 HTTP 接口
  - 当前建议域：`Auth`、`User`、`Rule`、`System`、`Outbox`、`Security`、`Device`
  - `Registry/EndpointRegistry.cs` 统一注册入口

- `Common/`
  - **职责**：API 复用公共函数（数据库、审计、加密、健康检查工具）

- `Models/`
  - **职责**：请求/响应 DTO 与轻量状态对象

---

## 4) 依赖方向约束

- 主服务：`Host -> Application -> Core`，`Infrastructure` 提供实现，不反向依赖 `Host`
- API：`Program -> Startup/Middleware/Endpoints`，业务公共逻辑收敛到 `Common`
- 文档/脚本不得硬编码旧目录（如根目录 `Program.cs`、`CraneService.Api/Program.cs`）

---

## 5) 变更约定

- 新增功能优先按业务域落到对应目录，不在 `Program.cs` 直接堆叠代码
- 目录迁移后必须同步：
  - `README.md`
  - `docs/operations/Release-Status.md`
  - `docs/reference/Scripts.md`（如涉及脚本调用）
- 每次结构性调整后执行：
  - `dotnet build CraneService.csproj`
  - `dotnet build tools/CraneService.Api/CraneService.Api.csproj`

