# SQL 常用查询（SQLite）

本文整理 `crane.db` 的常用查询语句，便于联调、验收取证与运维排障。

> 说明  
> - 本项目使用 SQLite。你可以用 DB Browser for SQLite / DBeaver / VSCode SQLite 插件打开数据库。  
> - 时间字段通常为 `TimestampUtc`（UTC）或 `...UnixMs`（UTC Unix 毫秒）。  
> - 部分字段（如 `ParametersJson/StatusesJson/SourcesJson/Message`）是 JSON 字符串，可用 `json_extract/json_each` 查询（需要 SQLite 编译时包含 JSON1，一般默认已带）。

---

## 参数/状态/采集源名称清单（用于写 SQL）

下列名称是数据库 JSON 字段里存储的**枚举名字符串**，可直接用于本文的 `$parameterName` / `$statusName` / `$sourceName`。

### 表2：监控参数 `MonitoringParameter`（`CraneData.ParametersJson`）

- `RatedLoad`：额定起重量
- `ActualLoad`：实际起重量
- `LiftingMoment`：起重力矩
- `LiftingHeight`：起升高度
- `LoweringDepth`：下降深度
- `WorkingRadius`：幅度/工作半径
- `TrolleyTravel`：小车运行行程
- `CraneTravel`：大车运行行程
- `TravelDistance`：运行行程（汇总项：无法区分大小车/多轴时使用）
- `WindSpeed`：风速
- `SlewingAngle`：回转角度
- `TravelSkew`：大车运行偏斜
- `Levelness`：水平度
- `OutriggerVerticality`：支腿垂直度
- `OperationCommand`：操作指令（建议用数值编码 + unit/约定说明）
- `WorkCycleIndex`：工作循环/循环计数
- `WorkingTime`：工作时间
- `CumulativeWorkingTime`：累计工作时间

### 表3：监控状态 `MonitoringStatus`（`CraneData.StatusesJson`）

- `LimitPosition`：限位状态（通用）
- `OverloadProtection`：超载保护
- `AntiSlip`：抗风防滑
- `Interlock`：联锁保护（通用）
- `PowerSupply`：供电状态/电源
- `OverspeedProtection`：超速保护
- `DoorInterlock`：门限位/门联锁
- `EmergencyStop`：急停
- `SystemFault`：系统故障
- `HoistBrake`：起升机构制动器开闭
- `RailTravelSafetySignal`：轨道运行安全信号（同/不同轨道等）
- `WorkingConditionSet`：工况设置
- `CableReel`：供电电缆卷筒状态
- `OverHole`：过孔状态
- `AntiBackTilt`：防后倾状态

### 表1：信息采集源 `MonitoringSource`（`CraneData.SourcesJson`）

- `RatedLoadLimiter`：额定起重量限制器
- `LoadMomentLimiter`：力矩限制器
- `HoistHeightOrLoweringDepthLimiter`：起升高度/下降深度限位
- `TravelLimitSwitch`：运行行程限位（通用）
- `WorkingRadiusLimiterOrIndicator`：幅度限位/幅度指示
- `SkewLimitSwitch`：偏斜限位
- `DoorLimitSwitch`：门限位
- `MechanismInterlock`：机构联锁装置
- `LevelSensor`：水平度传感器
- `AntiSlipDevice`：抗风防滑装置
- `WindSpeedSensor`：风速传感器
- `SlewingLimiter`：回转限位
- `AntiCollisionDevice`：防碰撞装置
- `OverspeedProtectionDevice`：超速保护装置
- `CableReelSafetyLimit`：供电电缆卷筒安全限位
- `HoistBrakeController`：起升制动器控制/反馈装置
- `OverHoleDevice`：过孔装置
- `AntiBackTiltDevice`：防后倾装置

---

## 0) 快速确认“有没有数据”

```sql
SELECT
  -- 设备表：已出现/登记过的设备数量
  (SELECT COUNT(*) FROM CraneDevice) AS device_count,
  -- 数据表：累计写入的设备上报数据条数
  (SELECT COUNT(*) FROM CraneData) AS data_count,
  -- 事件流水：协议错误、响应记录、合规缺项、告警闭环等事件条数
  (SELECT COUNT(*) FROM CraneAlarm) AS event_count,
  -- 告警当前状态表：告警闭环的“当前态”记录条数
  (SELECT COUNT(*) FROM CraneAlarmState) AS alarm_state_count,
  -- 告警历史表：告警状态流转历史条数
  (SELECT COUNT(*) FROM CraneAlarmHistory) AS alarm_history_count,
  -- 对账/补传：每设备最后处理序号 lastSeq 记录条数
  (SELECT COUNT(*) FROM CraneDeviceState) AS device_state_count;
```

最近 1 条数据与最近 10 条事件：

```sql
SELECT * FROM CraneData ORDER BY Id DESC LIMIT 1;

SELECT * FROM CraneAlarm ORDER BY Id DESC LIMIT 10;
```

---

## 1) 设备清单与基本信息

设备列表：

```sql
SELECT DeviceId, CraneType
FROM CraneDevice
ORDER BY DeviceId;
```

某设备最近一次上报（也可用于“准实时”展示）：

```sql
SELECT *
FROM CraneData
WHERE DeviceId = $deviceId
ORDER BY Id DESC
LIMIT 1;
```

---

## 2) 设备数据（CraneData）

### 2.1 最近 N 条上报

```sql
SELECT Id, DeviceId, TimestampUtc, Weight, Height, WindSpeed, OperatorId, OperationId, MechanismName, Seq, RemoteEndPoint, Mode
FROM CraneData
WHERE DeviceId = $deviceId
ORDER BY Id DESC
LIMIT 50;
```

### 2.2 按时间范围查询

```sql
SELECT Id, DeviceId, TimestampUtc, Weight, Height, WindSpeed, OperatorId, OperationId, MechanismName, Seq
FROM CraneData
WHERE DeviceId = $deviceId
  AND TimestampUtc >= $fromUtc
  AND TimestampUtc <  $toUtc
ORDER BY TimestampUtc ASC;
```

示例参数：
- `$fromUtc`：`'2026-03-18T00:00:00Z'`
- `$toUtc`：`'2026-03-19T00:00:00Z'`

### 2.3 JSON 字段解析：查询某个参数（表2）最新值

`ParametersJson` 是数组：`[{ "Parameter": "...", "Value": ..., "Unit": "..." }, ...]`

```sql
SELECT
  d.Id,
  d.DeviceId,
  d.TimestampUtc,
  -- 表2参数枚举名（MonitoringParameter）
  json_extract(p.value, '$.Parameter') AS parameter,
  -- 数值
  json_extract(p.value, '$.Value')     AS value,
  -- 单位（例如 t / m / m/s）
  json_extract(p.value, '$.Unit')      AS unit
FROM CraneData d
JOIN json_each(d.ParametersJson) p
WHERE d.DeviceId = $deviceId
  AND json_extract(p.value, '$.Parameter') = $parameterName
ORDER BY d.Id DESC
LIMIT 1;
```

示例：
- `$parameterName`：`'WindSpeed'` / `'LiftingMoment'` 等（见 `MonitoringParameter` 枚举名）

### 2.4 JSON 字段解析：查询某个状态（表3）在一段时间内的变化

`StatusesJson` 是数组：`[{ "Status": "...", "Active": true/false, "Description": "..." }, ...]`

```sql
SELECT
  d.TimestampUtc,
  -- 表3状态枚举名（MonitoringStatus）
  json_extract(s.value, '$.Status') AS status,
  -- 是否激活（0/1 或 false/true）
  json_extract(s.value, '$.Active') AS active,
  -- 可选描述
  json_extract(s.value, '$.Description') AS description,
  -- 追溯序列号（与协议 Ack/响应可关联）
  d.Seq
FROM CraneData d
JOIN json_each(d.StatusesJson) s
WHERE d.DeviceId = $deviceId
  AND d.TimestampUtc >= $fromUtc AND d.TimestampUtc < $toUtc
  AND json_extract(s.value, '$.Status') = $statusName
ORDER BY d.TimestampUtc ASC;
```

### 2.5 JSON 字段解析：查询采集源（表1）是否 present

`SourcesJson` 是数组：`[{ "Source": "...", "Present": true/false, "Description": "..." }, ...]`

```sql
SELECT
  d.Id,
  d.DeviceId,
  d.TimestampUtc,
  -- 表1采集源枚举名（MonitoringSource）
  json_extract(src.value, '$.Source') AS source,
  -- 是否存在/已接入（0/1 或 false/true）
  json_extract(src.value, '$.Present') AS present,
  -- 可选描述
  json_extract(src.value, '$.Description') AS description
FROM CraneData d
JOIN json_each(d.SourcesJson) src
WHERE d.DeviceId = $deviceId
  AND json_extract(src.value, '$.Source') = $sourceName
ORDER BY d.Id DESC
LIMIT 20;
```

---

## 3) 事件流水（CraneAlarm）

> 表名叫 `CraneAlarm`，但它承载的是“事件流水”（协议错误/响应记录/会话上下线/合规缺项/告警闭环等）。

### 3.1 最近 N 条事件

```sql
SELECT Id, TimestampUtc, EventType, DeviceId, Seq, OperatorId, OperationId, MechanismName, RemoteEndPoint, ErrorCode, ErrorMessage, Message
FROM CraneAlarm
ORDER BY Id DESC
LIMIT 100;
```

### 3.2 按设备过滤事件

```sql
SELECT Id, TimestampUtc, EventType, Seq, OperatorId, OperationId, MechanismName, Message
FROM CraneAlarm
WHERE DeviceId = $deviceId
ORDER BY Id DESC
LIMIT 200;
```

### 3.3 查看协议错误（CRC/长度/版本等）

```sql
SELECT TimestampUtc, DeviceId, RemoteEndPoint, ErrorCode, ErrorMessage, Crc32Expected, Crc32Actual, Crc32Ok, PayloadLength
FROM CraneAlarm
WHERE EventType = 'protocol_frame_error'
ORDER BY Id DESC
LIMIT 200;
```

### 3.4 “请求-响应可追溯”：按 seq 找到服务端响应记录

服务端发送 `HelloAck/Ack/HeartbeatAck/StateReply/告警回复` 前会写 `protocol_response_sent` 事件。

```sql
SELECT Id, TimestampUtc, EventType, DeviceId, Seq, Message, RemoteEndPoint
FROM CraneAlarm
WHERE EventType IN ('protocol_response_sent', 'protocol_error_response_sent')
  AND DeviceId = $deviceId
  AND Seq = $seq
ORDER BY Id DESC;
```

### 3.5 查落库失败（不会 Ack）

```sql
SELECT TimestampUtc, DeviceId, Seq, RemoteEndPoint, Message
FROM CraneAlarm
WHERE EventType = 'store_failed'
ORDER BY Id DESC
LIMIT 200;
```

---

## 4) 合规缺项与覆盖率（GB/T 28264 表1/2/3）

缺少必选参数（表2）：

```sql
SELECT TimestampUtc, DeviceId, Seq, Message
FROM CraneAlarm
WHERE EventType = 'compliance_missing_parameters'
ORDER BY Id DESC
LIMIT 200;
```

缺少必选状态（表3）：

```sql
SELECT TimestampUtc, DeviceId, Seq, Message
FROM CraneAlarm
WHERE EventType = 'compliance_missing_statuses'
ORDER BY Id DESC
LIMIT 200;
```

缺少必选采集源（表1）：

```sql
SELECT TimestampUtc, DeviceId, Seq, Message
FROM CraneAlarm
WHERE EventType = 'compliance_missing_sources'
ORDER BY Id DESC
LIMIT 200;
```

覆盖率统计（周期性落库的摘要）：

```sql
SELECT TimestampUtc, Message
FROM CraneAlarm
WHERE EventType = 'compliance_coverage_stats'
ORDER BY Id DESC
LIMIT 50;
```

> `Message` 通常是 JSON 串，包含每个 `deviceId+craneType` 的样本数与覆盖率。

---

## 5) 告警闭环（状态/历史）

### 5.1 查询某设备当前“活跃告警”（未处置）

```sql
SELECT AlarmId, DeviceId, AlarmType, Level, State, FirstTriggeredUtc, LastUpdatedUtc, ClearedUtc, AcknowledgedUtc, DisposedUtc, LastMessage
FROM CraneAlarmState
WHERE DeviceId = $deviceId
  -- State: 1=Active（激活未恢复）, 3=Acknowledged（已确认但未处置）
  AND State IN (1, 3)
ORDER BY LastUpdatedUtc DESC;
```

### 5.2 查询某条告警的状态流转历史

```sql
SELECT AlarmId, OccurredUtc, FromState, ToState, Level, Operator, Message
FROM CraneAlarmHistory
WHERE AlarmId = $alarmId
ORDER BY OccurredUtc ASC;
```

### 5.3 查最近的告警事件（事件流水）

```sql
SELECT TimestampUtc, DeviceId, EventType, Message
FROM CraneAlarm
WHERE EventType IN ('alarm_triggered', 'alarm_cleared', 'alarm_acknowledged', 'alarm_disposed')
ORDER BY Id DESC
LIMIT 200;
```

---

## 6) lastSeq（对账/补传）

查询某设备服务端已处理的最后序号：

```sql
SELECT DeviceId, LastSeq, UpdatedUtc
FROM CraneDeviceState
WHERE DeviceId = $deviceId
LIMIT 1;
```

找出“长时间不更新 lastSeq”的设备（示例：超过 1 天）：

```sql
SELECT DeviceId, LastSeq, UpdatedUtc
FROM CraneDeviceState
WHERE UpdatedUtc < datetime('now', '-1 day')
ORDER BY UpdatedUtc ASC;
```

---

## 7) 追溯与排障常用

### 7.1 按 RemoteEndPoint 看某 IP 的错误/事件

```sql
SELECT TimestampUtc, EventType, DeviceId, Seq, ErrorCode, Message
FROM CraneAlarm
WHERE RemoteEndPoint = $remote
ORDER BY Id DESC
LIMIT 500;
```

### 7.2 查设备时间漂移

```sql
SELECT TimestampUtc, DeviceId, Seq, Message
FROM CraneAlarm
WHERE EventType = 'device_time_drift_exceeded'
ORDER BY Id DESC
LIMIT 200;
```

### 7.3 协议错误统计（聚合事件）

```sql
SELECT TimestampUtc, Message
FROM CraneAlarm
WHERE EventType = 'protocol_error_stats'
ORDER BY Id DESC
LIMIT 50;
```

### 7.4 按操作人/机构查询数据（P0）

```sql
SELECT Id, DeviceId, TimestampUtc, OperatorId, OperationId, MechanismName, Weight, Height, WindSpeed
FROM CraneData
WHERE OperatorId = $operatorId
  AND ($mechanismName IS NULL OR MechanismName = $mechanismName)
ORDER BY Id DESC
LIMIT 200;
```

### 7.5 按操作流水查询事件（P0）

```sql
SELECT Id, TimestampUtc, EventType, DeviceId, Seq, OperatorId, OperationId, MechanismName, Message
FROM CraneAlarm
WHERE OperationId = $operationId
ORDER BY Id ASC;
```

---

## 8) 规则/健康/审计/密钥轮换（P1/P2）

### 8.1 规则配置（AlarmRuleConfig）

```sql
SELECT Id, RuleId, AlarmType, Source, Parameter, Comparator, Threshold, SustainSeconds, Level, Enabled, UpdatedAtUtc
FROM AlarmRuleConfig
ORDER BY RuleId ASC;
```

仅看启用规则：

```sql
SELECT RuleId, AlarmType, Source, Parameter, Comparator, Threshold, SustainSeconds, Level, UpdatedAtUtc
FROM AlarmRuleConfig
WHERE Enabled = 1
ORDER BY UpdatedAtUtc DESC;
```

### 8.2 系统健康检查历史（SystemHealthLog）

```sql
SELECT Id, CheckType, Status, Message, CreatedUtc
FROM SystemHealthLog
ORDER BY Id DESC
LIMIT 200;
```

仅看异常/告警：

```sql
SELECT Id, CheckType, Status, Message, CreatedUtc
FROM SystemHealthLog
WHERE Status IN ('warn', 'error')
ORDER BY Id DESC
LIMIT 200;
```

### 8.3 审计日志（AuditLog）

```sql
SELECT Id, ActorType, ActorId, Action, Resource, Result, Ip, CreatedUtc, MetadataJson
FROM AuditLog
ORDER BY Id DESC
LIMIT 200;
```

筛选“限流命中”：

```sql
SELECT Id, ActorType, ActorId, Action, Resource, Result, Ip, CreatedUtc, MetadataJson
FROM AuditLog
WHERE Action = 'api_rate_limited'
ORDER BY Id DESC
LIMIT 200;
```

筛选“设备密钥轮换”：

```sql
SELECT Id, ActorType, ActorId, Action, Resource, Result, Ip, CreatedUtc, MetadataJson
FROM AuditLog
WHERE Action = 'device_secret_rotate'
ORDER BY Id DESC
LIMIT 200;
```

### 8.4 设备密钥轮换历史（DeviceSecretHistory）

> 注意：本表同时保存 `SecretHash` 与 `SecretValue`。  
> `SecretValue` 为 AES 加密文本（`enc:v1:` 前缀），仅供主服务 HELLO 验签使用，API 历史查询不返回该字段。

```sql
SELECT Id, DeviceId, SecretVersion, SecretHash, ValidFromUtc, ValidToUtc, Status, CreatedBy, CreatedUtc
FROM DeviceSecretHistory
WHERE DeviceId = $deviceId
ORDER BY Id DESC
LIMIT 100;
```

查看当前生效的密钥版本（按时间窗口）：

```sql
SELECT DeviceId, SecretVersion, SecretHash, ValidFromUtc, ValidToUtc, Status
FROM DeviceSecretHistory
WHERE DeviceId = $deviceId
  AND Status = 'active'
  AND ValidFromUtc <= datetime('now')
  AND (ValidToUtc IS NULL OR ValidToUtc > datetime('now'))
ORDER BY ValidFromUtc DESC;
```

---

## 附：事件类型速查

常见 `CraneAlarm.EventType`：
- 协议/链路：`session_connected` / `session_disconnected` / `hello_received`
- 协议解析错误：`protocol_frame_error`
- 服务端响应记录：`protocol_response_sent` / `protocol_error_response_sent`
- 存储可靠性：`store_failed`
- 合规：`compliance_missing_parameters` / `compliance_missing_statuses` / `compliance_missing_sources` / `compliance_coverage_stats`
- 告警闭环：`alarm_triggered` / `alarm_cleared` / `alarm_acknowledged` / `alarm_disposed`

