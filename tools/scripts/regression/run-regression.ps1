param(
  [string]$BaseUrl = "http://localhost:5100",
  [string]$AdminUser = "admin",
  [string]$AdminPassword = "change-me-123",
  [switch]$SkipSse
)

$ErrorActionPreference = "Stop"
$root = Split-Path -Parent $PSScriptRoot
. "$root\common\ApiAuth.ps1"

Write-Host "1) 登录..."
$login = Login-Api -BaseUrl $BaseUrl -Username $AdminUser -Password $AdminPassword
$h = New-AuthHeader -Token $login.token

Write-Host "2) 鉴权/RBAC..."
& "$PSScriptRoot\01-auth-rbac.ps1" -BaseUrl $BaseUrl -Headers $h

Write-Host "3) 规则四类..."
& "$PSScriptRoot\02-rules.ps1" -BaseUrl $BaseUrl -Headers $h

Write-Host "4) Outbox/DLQ..."
& "$PSScriptRoot\03-outbox.ps1" -BaseUrl $BaseUrl -Headers $h

Write-Host "5) 健康/SSE..."
& "$PSScriptRoot\04-health-sse.ps1" -BaseUrl $BaseUrl -Headers $h -SkipSse:$SkipSse

Write-Host "回归通过。"
