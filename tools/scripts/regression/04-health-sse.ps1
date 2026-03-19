param(
  [string]$BaseUrl,
  [hashtable]$Headers,
  [switch]$SkipSse
)

$health = Invoke-RestMethod -Method Get -Uri "$BaseUrl/api/system/health?persist=true" -Headers $Headers
Assert-True ($null -ne $health.status) "health.status 不能为空"

$outboxHealth = Invoke-RestMethod -Method Post -Uri "$BaseUrl/api/outbox/health/check?persist=true" -Headers $Headers
Assert-True ($null -ne $outboxHealth.status) "outbox health status 不能为空"

if (-not $SkipSse) {
  try {
    Invoke-WebRequest -Uri "$BaseUrl/api/stream/events?fromId=0&pollMs=1000" -Headers $Headers -TimeoutSec 5 | Out-Null
  } catch {
    $msg = $_.Exception.Message
    if ($msg -match "401|403") { throw }
  }
}

$last = Invoke-RestMethod -Method Get -Uri "$BaseUrl/api/outbox/health/last" -Headers $Headers
Assert-True ($null -ne $last.successCount) "last.successCount 不能为空"
