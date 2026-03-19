# 需求拆解：接口清单、库表与协议扩展、实施阶段

本文在 `Requirements-Mapping.md` 基础上，拆解为可落地的 **HTTP API 清单**、**库表/协议扩展草案**、**机构与参数映射**、**实施阶段建议**，并同步当前项目实际进度，便于与前端对齐和排期。

> 发布状态总览与已完成清单请优先参考：`docs/operations/Release-Status.md`。

---

## 一、HTTP API 清单（供前端调用）

当前已在 `tools/CraneService.Api` 落地大部分 REST 接口。下表标注 `状态`：`已实现 / 部分 / 规划`。

### 1.1 设备与数据

| 方法 | 路径 | 说明 | 状态 |
|------|------|------|------|
| GET | `/api/devices` | 设备列表 | 已实现 |
| GET | `/api/devices/{deviceId}` | 设备基本信息 + lastSeq | 已实现 |
| GET | `/api/devices/{deviceId}/data/latest` | 某设备最新一条上报数据 | 已实现 |
| GET | `/api/devices/{deviceId}/data` | 按时间范围查上报数据 | 已实现 |
| GET | `/api/devices/{deviceId}/state` | 某设备 lastSeq（对账/补传） | 已实现 |

### 1.2 告警

| 方法 | 路径 | 说明 | 状态 |
|------|------|------|------|
| GET | `/api/devices/{deviceId}/alarms/active` | 当前活跃告警（未处置） | 已实现 |
| GET | `/api/devices/{deviceId}/alarms/history` | 告警历史（含已处置） | 已实现 |
| GET | `/api/alarms/{alarmId}/history` | 某条告警状态流转历史 | 已实现 |
| GET | `/api/alarms/stats` | 告警统计（可选） | 规划 |

### 1.3 事件流水

| 方法 | 路径 | 说明 | 状态 |
|------|------|------|------|
| GET | `/api/events` | 事件列表（分页） | 已实现 |
| GET | `/api/events/{id}` | 单条事件详情 | 已实现 |
| GET | `/api/stream/events` | 事件实时推送（SSE） | 已实现 |

### 1.4 机构动作（扩展后）

| 方法 | 路径 | 说明 | 状态 |
|------|------|------|------|
| GET | `/api/devices/{deviceId}/actions` | 机构动作记录（起止、操作人、操作ID） | 已实现 |
| GET | `/api/actions/{operationId}` | 单个动作详情 | 已实现 |

> 当前已采用 `operationId` 聚合并落库 `CraneMechanismAction`。

### 1.5 综合看板/统计（可选）

| 方法 | 路径 | 说明 | 状态 |
|------|------|------|------|
| GET | `/api/dashboard/summary` | 汇总：设备数、今日告警数、最近事件数 | 已实现 |
| GET | `/api/devices/{deviceId}/stats` | 设备参数统计（max/min/avg） | 规划 |
| GET | `/api/system/health` | 健康检查（可选持久化） | 已实现 |
| GET | `/api/system/health/history` | 健康历史 | 已实现 |
| GET | `/api/audit/logs` | 审计日志查询 | 已实现 |

---

## 二、库表与协议扩展草案

### 2.1 操作人 / 操作ID / 机构名（已落地）

**协议扩展（Data 消息 JSON 负载）**  
在设备/网关上报的 Data 中增加可选字段，便于与权限、机构动作对齐：

| 字段 | 类型 | 说明 |
|------|------|------|
| `operatorId` | string, 可选 | 当前操作员/司机 ID（由前端登录后写入网关或由网关从本地获取） |
| `operationId` | string, 可选 | 本段操作的唯一 ID（如 ACT240316-MT-0001），可由网关或服务端生成 |
| `mechanismName` | string, 可选 | 机构名称（如 主小车/副小车/大车/卷筒），或枚举：MainTrolley / AuxTrolley / Gantry / Drum |

**库表扩展（已实现）**

- **CraneData** 已增加列：
  - `OperatorId` TEXT NULL
  - `OperationId` TEXT NULL
  - `MechanismName` TEXT NULL
- **CraneAlarm**（事件流水）已增加列：
  - `OperatorId` TEXT NULL
  - `OperationId` TEXT NULL
  - `MechanismName` TEXT NULL  
  以便事件详情中带“操作人、关联机构”。
- **CraneAlarmState / CraneAlarmHistory** 已有 AcknowledgedBy / DisposedBy / Operator，可统一约定为“操作人”，如需与账号体系一致可再增加 `OperatorId`（与本地账号表关联）。

**操作ID 生成规则示例**  
- 格式：`ACT` + `yyMMdd` + `-` + 机构缩写 + `-` + 序号（4 位）。  
- 示例：`ACT240316-MT-0001`（主小车）、`ACT240316-GY-0002`（大车）。  
- 生成位置：可在网关按“动作起止”生成，或服务端在写入时按规则生成并回填。

### 2.2 机构与参数/状态映射（供前端展示“机构状态监控”）

前端需知道：主小车、副小车、大车、卷筒 分别对应哪些参数/状态。建议在配置或字段字典中固定下来，例如：

| 机构 | 建议枚举/标识 | 主要参数（MonitoringParameter） | 主要状态（MonitoringStatus） |
|------|----------------|----------------------------------|------------------------------|
| 主小车 | MainTrolley | TrolleyTravel, ActualLoad(若为主吊) | LimitPosition, OverspeedProtection, HoistBrake 等 |
| 副小车 | AuxTrolley | TrolleyTravel（或单独约定） | 同上，按实际传感器配置 |
| 大车 | Gantry | CraneTravel, TravelSkew | LimitPosition, RailTravelSafetySignal, AntiSlip 等 |
| 卷筒 | Drum | LiftingHeight, LoweringDepth, ActualLoad | HoistBrake, OverspeedProtection 等 |

具体以现场传感器和国标表2/表3 为准；可在 `docs/protocol/Field-Dictionary.md` 或配置中维护“机构 → 参数/状态列表”，前端按机构过滤 parameters/statuses 展示。

### 2.3 机构动作表（已实现）

若需按“起止过程”查询动作（由重量/速度等触发），可新增一张表，由服务端在检测到“动作开始/结束”时写入，或由网关在 Data 中带 operationId + mechanismName，服务端按 operationId 聚合：

```text
CraneMechanismAction（建议）
  Id              INTEGER PRIMARY KEY
  OperationId     TEXT NOT NULL UNIQUE   -- 如 ACT240316-MT-0001
  DeviceId        TEXT NOT NULL
  MechanismName   TEXT NOT NULL          -- 主小车/大车/卷筒等
  OperatorId      TEXT NULL
  StartUtc        TEXT NOT NULL
  EndUtc         TEXT NULL              -- 结束时填
  StartDataId     INTEGER NULL           -- 关联 CraneData.Id
  EndDataId       INTEGER NULL
  CreatedAtUtc    TEXT NOT NULL
```

当前已落地该表与查询接口。

### 2.4 规则、自检、审计、限流、密钥轮换（已落地 v1/v2）

- **规则配置表**：`AlarmRuleConfig`（支持 API 管理与动态生效）
- **自检日志表**：`SystemHealthLog`
- **审计日志表**：`AuditLog`
- **限流**：API 侧按 token/IP 限流，阈值支持配置化，并记录限流审计
- **密钥轮换记录表**：`DeviceSecretHistory`（保存 `SecretHash` + 供主服务鉴权使用的 `SecretValue`，查询接口不返回明文）

---

## 三、实施阶段建议

### 阶段 1：后端基础能力（已完成）

1. **HTTP API 已完成**：`tools/CraneService.Api` 已提供设备、数据、告警、事件、动作、规则、SSE、自检、审计等接口。
2. 已实现最小账号鉴权（登录/登出/会话）与接口保护。
3. 已实现字段贯穿（`operatorId/operationId/mechanismName`）与落库查询。

### 阶段 2：后端增强能力（已完成首版）

1. 规则引擎 v1 已实现（持续超限 + DB 规则配置 + 规则管理 API）。
2. SSE 实时推送已实现。
3. 系统自检、审计、限流（配置化）已实现。
4. 密钥轮换 v1 已实现（多版本生效期 + 轮换留痕接口）。

### 阶段 3：待补齐重点（下一阶段）

1. 完整账号管理（新增/禁用/改密/重置），替代当前最小登录能力。
2. 细粒度 RBAC（角色到接口/动作权限码）。
3. 操作人强绑定（登录态与设备上报链路绑定校验），降低伪造风险。

### 阶段 4：按需演进

1. **WebSocket**：在 SSE 基础上补 WebSocket（若需求方强制要求）。
2. **MQ/Outbox**：事件异步化与削峰，提高高并发稳定性。
3. **规则引擎增强**：跳变、组合条件、跨设备规则等。
4. **国标映射深化**：持续完善参数/状态映射口径与验收矩阵。

---

## 四、文档与配置约定

- **机构与参数/状态映射**：在 `docs/protocol/Field-Dictionary.md` 或新文档 `docs/Mechanism-Mapping.md` 中维护，便于前端与采集端统一。
- **操作ID 规则**：在协议说明或配置中写明格式与示例（如 ACT240316-MT-0001）。
- **API 鉴权**：当前已使用 Bearer Token；文档需持续维护 Header、过期与错误码语义。

按上述拆解，当前可直接进入“阶段 3 待补齐项”的实施与验收。
