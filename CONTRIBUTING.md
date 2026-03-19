# 贡献指南（Contributing）

本文档定义本仓库的最小工程规范，确保变更可构建、可回归、可上线。

---

## 1) 本地开发环境

- .NET SDK：`10.0.100+`（受 `global.json` 约束）
- OS：Windows 10/11（PowerShell）
- 可选工具：`sqlite3`（排障与数据检查）

---

## 2) 分支与提交建议

- 分支命名：`feature/*`、`fix/*`、`chore/*`
- 提交信息建议：
  - `feat: ...` 新功能
  - `fix: ...` 缺陷修复
  - `refactor: ...` 重构
  - `docs: ...` 文档
  - `chore: ...` 工程维护

---

## 3) 代码目录边界

- 主服务：`src/*`
- API：`tools/CraneService.Api/*`
- 文档：`docs/*`
- 脚本：`tools/scripts/*`

详细边界见：`docs/architecture/ARCHITECTURE.md`。

---

## 4) 提交前检查（必须）

在仓库根目录执行：

```powershell
dotnet build CraneService.csproj
dotnet build tools/CraneService.Api/CraneService.Api.csproj
dotnet test tests/CraneService.Api.Tests/CraneService.Api.Tests.csproj
```

若涉及行为改动，还需执行：

```powershell
pwsh tools/scripts/regression/run-regression.ps1
pwsh tools/scripts/perf/run-baseline.ps1
```

---

## 5) 文档同步要求

当你改动以下内容时，必须同步文档：

- 目录/分层调整 -> `README.md`、`docs/architecture/ARCHITECTURE.md`
- 功能状态变更 -> `docs/operations/Release-Status.md`
- 脚本入口变更 -> `docs/reference/Scripts.md`
- 上线流程变更 -> `docs/operations/GO-LIVE-CHECKLIST.md`

---

## 6) CI 门禁（工业级基线）

仓库已配置 GitHub Actions 工作流：`.github/workflows/ci.yml`，默认在 `push` 与 `pull_request` 触发，检查项包含：

- 主服务构建（Release）
- API 构建（Release）
- 单元测试执行（含基础覆盖率采集）
- 依赖漏洞检查（含传递依赖）
- README 文档入口一致性快速检查

建议：提交前先在本地完成第 4 节命令，减少 CI 往返时间。

