## CraneService 操作说明（运维/联调）

> 发布状态总览与已完成能力请优先参考：`docs/operations/Release-Status.md`。

### 1) 运行前检查
- **端口**：确认服务器 `TcpServer:Port`（默认 `9000`）在防火墙放行
- **落库目录权限**：确认 `Storage:BasePath`（默认 `data`）可写
- **SQLite（可选）**：`Database:Enabled=true` 时，确保 `crane.db` 所在目录可写
- **TLS（可选）**：`Tls:Enabled=true` 时必须配置有效的 `Tls:CertificatePath`（PFX）和密码（如有）

---

### 2) 启动/停止服务端
在项目根目录运行：

- **启动**：

```bash
dotnet run
```

- **停止**：在运行窗口按 **Ctrl+C**

> 如果遇到“编译失败/文件被占用”，通常是服务端仍在运行并锁住了 `bin\Debug\net10.0\CraneService.exe`，先停止再 build。

---

### 2.1) Windows 开机自启（写入系统服务）

生产环境建议将程序安装为 **Windows Service** 并设置 **Automatic** 自启。下面给出两种常用方式：

#### 方式 A（推荐）：发布成独立 exe + `sc.exe` 创建服务

1) 发布（建议 Release）到固定目录（示例 `C:\CraneService`）：

```bash
dotnet publish -c Release -r win-x64 --self-contained true -p:PublishSingleFile=true -o C:\CraneService
```

2) 以管理员打开 PowerShell，创建服务（服务名示例 `CraneService`）：

```powershell
sc.exe create CraneService binPath= "\"C:\CraneService\CraneService.exe\"" start= auto DisplayName= "CraneService"
```

3) 配置失败自动重启（可选，但强烈建议）：

```powershell
sc.exe failure CraneService reset= 86400 actions= restart/5000/restart/5000/restart/5000
```

4) 启动/停止/查看状态：

```powershell
sc.exe start CraneService
sc.exe stop CraneService
sc.exe query CraneService
```

> 说明：
> - 服务的“工作目录”由 Windows 管理；请确保 `appsettings.json`/证书路径/`Storage:BasePath` 使用**绝对路径**（或将配置文件放在发布目录并用程序默认加载）。
> - 如启用 TLS，`Tls:CertificatePath` 建议写成绝对路径。

#### 方式 B：`nssm` 托管 `dotnet`（不发布也可）

当你希望以 `dotnet <dll>` 方式运行时，可用 `nssm`（第三方工具）创建服务：

1) 先 `dotnet publish -c Release -o C:\CraneService`（不必 self-contained）
2) 用 `nssm install CraneService`，配置：
   - Application：`C:\Program Files\dotnet\dotnet.exe`
   - Arguments：`C:\CraneService\CraneService.dll`
   - Startup directory：`C:\CraneService`
3) 在 `nssm` 中设置自动重启、日志重定向等。

#### 卸载服务

```powershell
sc.exe stop CraneService
sc.exe delete CraneService
```

#### 一键脚本（Python）

脚本与联调客户端完整用法见 **`docs/reference/Scripts.md`**。此处仅列出常用命令。

项目自带脚本：`tools/windows_service_setup.py`（需要管理员权限创建/删除服务）。

发布：

```powershell
python tools/windows_service_setup.py publish --out C:\CraneService
```

安装为服务（开机自启 + 失败重启）：

```powershell
python tools/windows_service_setup.py install --name CraneService --exe C:\CraneService\CraneService.exe
```

启动/停止/状态/卸载：

```powershell
python tools/windows_service_setup.py start --name CraneService
python tools/windows_service_setup.py stop --name CraneService
python tools/windows_service_setup.py status --name CraneService
python tools/windows_service_setup.py uninstall --name CraneService
```

### 3) 硬件如何接入（数据从哪里来）
本服务端**不直接读取硬件**。硬件侧需要一个“采集终端/网关”作为 TCP 客户端，把现场数据转换为协议消息并上报：

- 采集终端/网关 →（TCP）→ CraneService
- 推荐使用 **CSMS v1 帧协议**：先 `Hello`，再周期 `Data`，并定期 `Heartbeat`
- 兼容模式：换行 JSON（不建议用于验收/追溯）

协议详见：`docs/protocol/Protocol-CSMS-v1.md`

---

### 4) 接入鉴权（白名单 + HMAC）
如果配置：
- `Auth:Enabled=true`：只允许密钥白名单中的 `deviceId`
- `Auth:RequireSignedHello=true`：HELLO 必须带 `nonce/signature`

签名计算：
- 算法：`HMAC-SHA256`（Base64）
- 输入串：`deviceId + "\n" + clientVersion + "\n" + nonce + "\n" + seq + "\n" + timestampMs`
- key：设备当前有效密钥（支持单密钥与多版本密钥并存）

密钥配置支持两种方式（可并存，推荐逐步迁移到版本化）：

- 旧版：`Auth:DeviceSecrets[deviceId] = "<secret>"`
- v1 轮换版：`Auth:DeviceSecretVersions[deviceId] = [{ Version, Secret, ValidFromUtc, ValidToUtc }]`

生效规则：

- `ValidFromUtc` 为空：立即生效
- `ValidToUtc` 为空：长期有效
- HELLO 校验时，会对该 `deviceId` 的“当前生效”密钥集合逐个验签；任一匹配即通过
- 可通过“旧密钥设置 `ValidToUtc` + 新密钥设置 `ValidFromUtc`”实现无中断轮换

`P2-5 v2`（当前默认策略）：

- 主服务优先从数据库 `DeviceSecretHistory` 读取密钥（若存在有效记录）
- 若数据库无可用密钥，回退到 `appsettings` 中的 `Auth:DeviceSecrets / DeviceSecretVersions`
- 刷新周期由 `Auth:DatabaseRefreshSeconds` 控制（默认 15 秒）
- `DeviceSecretHistory.SecretValue` 使用 AES 静态加密存储（`enc:v1:`）
- 加密密钥配置：`Auth:SecretValueEncryptionKey`（建议使用 Base64 的 32 字节密钥）

---

### 5) TLS（可选）
启用 TLS：
- `Tls:Enabled=true`
- `Tls:CertificatePath` 指向 PFX
- `Tls:CertificatePassword` 填密码（可空）

启用后：客户端必须先完成 TLS 握手再发协议帧。

---

### 6) 联调操作（内置 Demo 客户端）
客户端在 `tools/CsmsClientDemo`。

#### 6.1 HELLO（建议 JSON 输出）
```bash
dotnet run --project tools/CsmsClientDemo -- --host 127.0.0.1 --port 9000 --deviceId demo-device-1 --secret change-me --cmd hello --print json
```

#### 6.2 上报数据
```bash
dotnet run --project tools/CsmsClientDemo -- --host 127.0.0.1 --port 9000 --deviceId demo-device-1 --secret change-me --cmd data --print json
```

#### 6.3 查询 lastSeq（对账/补传）
```bash
dotnet run --project tools/CsmsClientDemo -- --host 127.0.0.1 --port 9000 --deviceId demo-device-1 --secret change-me --cmd state --print json
```

#### 6.4 告警查询/确认/处置
```bash
dotnet run --project tools/CsmsClientDemo -- --host 127.0.0.1 --port 9000 --deviceId demo-device-1 --secret change-me --cmd alarm-query --print json
dotnet run --project tools/CsmsClientDemo -- --host 127.0.0.1 --port 9000 --deviceId demo-device-1 --secret change-me --cmd alarm-ack --alarmId <id> --op admin --print json
dotnet run --project tools/CsmsClientDemo -- --host 127.0.0.1 --port 9000 --deviceId demo-device-1 --secret change-me --cmd alarm-dispose --alarmId <id> --op admin --note done --print json
```

> TLS 场景：上述命令加 `--tls`

---

### 7) 查看落库与取证（验收常用）
#### 7.1 文件导出
- **设备数据**：`data/yyyyMMdd/device-data.jsonl`
- **事件流水**：`data/yyyyMMdd/events.jsonl`
- **lastSeq**：`data/device-state.jsonl`

#### 7.2 关键事件类型（events.jsonl）
- `protocol_frame_error`：帧解析错误（CRC/长度/版本等）
- `protocol_error_response_sent`：服务端 Error 响应（含 code/message）
- `protocol_response_sent`：服务端响应记录（HelloAck/Ack/HeartbeatAck/StateReply/告警回复）
- `hello_received`：收到 HELLO（含 clientVersion）
- `session_connected/session_disconnected`：会话上线下线
- `store_failed`：持久化失败（不会 Ack）
- `compliance_missing_parameters/statuses`：表2/表3缺项
- `compliance_coverage_stats`：覆盖率统计
- `alarm_triggered/cleared/acknowledged/disposed`：告警闭环

---

### 8) 常见故障处理
- **TLS 开启但无法连接**：检查 PFX 路径/密码；客户端是否加 `--tls`
- **HELLO 鉴权失败**：检查 `deviceId` 是否在白名单、secret 是否一致、签名输入串是否按规则拼接
- **收到 `store_failed`**：检查磁盘空间/目录权限/SQLite 文件占用；服务端设计为“落库失败不 Ack”
- **数据缺项事件频繁**：调整 `Compliance` 的必选项矩阵，或让采集终端补齐表2/表3字段

