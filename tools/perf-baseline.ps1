param(
  [string]$BaseUrl = "http://localhost:5100",
  [string]$AdminUser = "admin",
  [string]$AdminPassword = "change-me-123",
  [int]$Requests = 10000,
  [int]$SampleEvery = 1000
)

$ErrorActionPreference = "Stop"
& "$PSScriptRoot\scripts\perf\run-baseline.ps1" `
  -BaseUrl $BaseUrl `
  -AdminUser $AdminUser `
  -AdminPassword $AdminPassword `
  -Requests $Requests `
  -SampleEvery $SampleEvery
