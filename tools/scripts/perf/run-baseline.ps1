param(
  [string]$BaseUrl = "http://localhost:5100",
  [string]$AdminUser = "admin",
  [string]$AdminPassword = "change-me-123",
  [int]$Requests = 10000,
  [int]$SampleEvery = 1000
)

$ErrorActionPreference = "Stop"
$root = Split-Path -Parent $PSScriptRoot
. "$root\common\ApiAuth.ps1"

Write-Host "登录..."
$login = Login-Api -BaseUrl $BaseUrl -Username $AdminUser -Password $AdminPassword
$h = New-AuthHeader -Token $login.token

$endpoints = @(
  "$BaseUrl/api/devices",
  "$BaseUrl/api/events?limit=20",
  "$BaseUrl/api/rules?enabled=true",
  "$BaseUrl/api/outbox/metrics",
  "$BaseUrl/api/system/health"
)

$latencies = New-Object System.Collections.Generic.List[double]
$swTotal = [System.Diagnostics.Stopwatch]::StartNew()
for ($i = 1; $i -le $Requests; $i++) {
  $ep = $endpoints[($i - 1) % $endpoints.Count]
  $sw = [System.Diagnostics.Stopwatch]::StartNew()
  Invoke-RestMethod -Method Get -Uri $ep -Headers $h | Out-Null
  $sw.Stop()
  $latencies.Add($sw.Elapsed.TotalMilliseconds)
  if (($i % $SampleEvery) -eq 0) { Write-Host "progress: $i/$Requests" }
}
$swTotal.Stop()

$arr = $latencies.ToArray() | Sort-Object
$avg = ($arr | Measure-Object -Average).Average
$p50 = $arr[[Math]::Floor($arr.Length * 0.50)]
$p95 = $arr[[Math]::Floor($arr.Length * 0.95)]
$p99 = $arr[[Math]::Floor($arr.Length * 0.99)]

Write-Host "----- PERF BASELINE -----"
Write-Host "Requests: $Requests"
Write-Host ("TotalSeconds: {0:N2}" -f $swTotal.Elapsed.TotalSeconds)
Write-Host ("RPS: {0:N2}" -f ($Requests / [Math]::Max($swTotal.Elapsed.TotalSeconds, 0.001)))
Write-Host ("Latency(ms) avg={0:N2} p50={1:N2} p95={2:N2} p99={3:N2}" -f $avg, $p50, $p95, $p99)
