# CraneService 质量改进台账

本文件用于持续跟踪“工业级质量收口”工作，目标是在不改变业务行为的前提下，逐步降低静态分析告警与维护风险。

---

## 1) 目标与范围

- 目标：建立可持续的质量治理节奏（分批修复、可验证、可回归）。
- 范围：当前优先覆盖 `tools/CraneService.Api` 与 `tests/CraneService.Api.Tests`。
- 原则：
  - 先修低风险、高收益告警（命名、区域性格式化、可空安全）。
  - 不做业务语义重构，不改变接口行为与数据库语义。
  - 每批改动必须可通过构建与测试验证。

---

## 2) 批次计划

### Batch 1（已完成）

- `CA1707`（测试方法命名中下划线）：
  - 统一调整测试方法名为 PascalCase，无下划线。
- `CA1305`（区域性格式化不明确）：
  - 对 `Convert.ToInt32(...)`、`ToString()` 等涉及区域性的调用补充 `CultureInfo.InvariantCulture`。
  - 通过 `GlobalUsings` 引入全局 `System.Globalization`，减少重复 `using`。

### Batch 2（已完成）

- `CA1050`（命名空间外声明类型）：
  - 已将 `tools/CraneService.Api` 的 `Common/Models/Endpoints/Middleware/Startup` 核心类型统一纳入 `CraneService.Api` 命名空间。
  - 已同步修正 `using static ApiFunctions` 到 `using static CraneService.Api.ApiFunctions`，并更新 `Program.cs` 与测试项目引用。

### Batch 3（待开始）

- `CA1848`（日志模板性能建议）：
  - 针对高频日志路径引入 `LoggerMessage` 模式。
  - 优先处理核心循环与连接生命周期日志。

---

## 3) 执行约束

- 每次只处理一个告警类别，控制变更面。
- 每批至少包含：
  - 变更说明（涉及文件 + 原因）
  - 构建/测试结果
  - 风险说明与回滚点

---

## 4) 验证清单

- `dotnet build CraneService.sln`
- `dotnet test tests/CraneService.Api.Tests/CraneService.Api.Tests.csproj`
- API 冒烟检查：
  - 登录、用户管理、规则管理、事件查询、SSE 连接

---

## 5) 近期建议

- 进入 `CA1848` 收口，优先 `src/Host/TcpServer.cs`、`src/Host/Worker.cs`、`src/Application/Monitoring/*`。
- 并行评估 `CA1869`（`JsonSerializerOptions` 重复创建）与 `CA1835`（`ReadAsync/WriteAsync` Memory 重载）的批量修复收益。
- 最后评估是否提高 CI 门槛（例如将部分规则升级为 warning-as-error）。
