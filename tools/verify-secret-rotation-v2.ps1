param(
  [string]$ApiBaseUrl = "http://localhost:5100",
  [string]$ApiUsername = "admin",
  [string]$ApiPassword = "change-me-123",
  [string]$DeviceId = "demo-device-1",
  [string]$OldSecret = "change-me",
  [string]$NewSecret = "change-me-v2",
  [string]$NewVersion = "v2",
  [int]$RefreshWaitSeconds = 20,
  [string]$TcpHost = "127.0.0.1",
  [int]$TcpPort = 9000,
  [switch]$UseTls,
  [switch]$RollbackAfterVerify
)

$ErrorActionPreference = "Stop"

function Invoke-Hello {
  param(
    [string]$Host,
    [int]$Port,
    [string]$DeviceId,
    [string]$Secret,
    [switch]$Tls
  )

  $tlsArg = ""
  if ($Tls) { $tlsArg = "--tls" }

  $cmd = "dotnet run --project tools/CsmsClientDemo -- --host $Host --port $Port $tlsArg --deviceId $DeviceId --secret $Secret --cmd hello --print json"
  Write-Host ">> $cmd"
  $output = Invoke-Expression $cmd 2>&1 | Out-String
  return $output
}

Write-Host "== 1) 登录 API 获取 token =="
$loginBody = @{ username = $ApiUsername; password = $ApiPassword } | ConvertTo-Json
$loginResp = Invoke-RestMethod -Method Post -Uri "$ApiBaseUrl/api/auth/login" -ContentType "application/json" -Body $loginBody
$token = $loginResp.token
if ([string]::IsNullOrWhiteSpace($token)) {
  throw "登录失败：未拿到 token。"
}
$headers = @{ Authorization = "Bearer $token"; Accept = "application/json" }
Write-Host "登录成功。"

Write-Host "== 2) 下发密钥轮换 =="
$rotateBody = @{
  version = $NewVersion
  secret = $NewSecret
  validFromUtc = (Get-Date).ToUniversalTime().ToString("o")
  validToUtc = $null
} | ConvertTo-Json

$rotateResp = Invoke-RestMethod -Method Post `
  -Uri "$ApiBaseUrl/api/security/device-secrets/$DeviceId/rotate" `
  -Headers $headers `
  -ContentType "application/json" `
  -Body $rotateBody
Write-Host "轮换接口返回：$($rotateResp | ConvertTo-Json -Depth 10)"

Write-Host "== 3) 等待主服务刷新缓存（$RefreshWaitSeconds 秒） =="
Start-Sleep -Seconds $RefreshWaitSeconds

Write-Host "== 4) 用新密钥执行 HELLO（预期成功） =="
$newHelloOut = Invoke-Hello -Host $TcpHost -Port $TcpPort -DeviceId $DeviceId -Secret $NewSecret -Tls:$UseTls
Write-Host $newHelloOut
if ($newHelloOut -notmatch '"status"\s*:\s*"ok"') {
  throw "验证失败：新密钥 HELLO 未返回 status=ok。"
}
Write-Host "新密钥验证通过。"

Write-Host "== 5) 用旧密钥执行 HELLO（预期失败，若旧密钥仍有效则可能成功） =="
$oldHelloOut = Invoke-Hello -Host $TcpHost -Port $TcpPort -DeviceId $DeviceId -Secret $OldSecret -Tls:$UseTls
Write-Host $oldHelloOut
if ($oldHelloOut -match '"status"\s*:\s*"ok"') {
  Write-Warning "旧密钥仍可用（这通常表示你处于双密钥并存窗口）。如需立即失效，请执行回收或设置旧版本 ValidToUtc。"
} else {
  Write-Host "旧密钥已失效（符合预期）。"
}

if ($RollbackAfterVerify) {
  Write-Host "== 6) 回滚：重新写入旧密钥版本并等待刷新 =="
  $rollbackVersion = "rollback-" + (Get-Date).ToUniversalTime().ToString("yyyyMMddHHmmss")
  $rollbackBody = @{
    version = $rollbackVersion
    secret = $OldSecret
    validFromUtc = (Get-Date).ToUniversalTime().ToString("o")
    validToUtc = $null
  } | ConvertTo-Json

  $rollbackResp = Invoke-RestMethod -Method Post `
    -Uri "$ApiBaseUrl/api/security/device-secrets/$DeviceId/rotate" `
    -Headers $headers `
    -ContentType "application/json" `
    -Body $rollbackBody
  Write-Host "回滚接口返回：$($rollbackResp | ConvertTo-Json -Depth 10)"
  Start-Sleep -Seconds $RefreshWaitSeconds
  Write-Host "回滚完成。"
}

Write-Host "== 完成：密钥轮换验证脚本执行结束 =="
