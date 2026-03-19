param(
  [string]$BaseUrl = "http://localhost:5100",
  [string]$AdminUser = "admin",
  [string]$AdminPassword = "change-me-123",
  [switch]$SkipSse
)

$ErrorActionPreference = "Stop"
& "$PSScriptRoot\scripts\regression\run-regression.ps1" `
  -BaseUrl $BaseUrl `
  -AdminUser $AdminUser `
  -AdminPassword $AdminPassword `
  -SkipSse:$SkipSse
