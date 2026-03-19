param(
  [string]$BaseUrl,
  [hashtable]$Headers
)

$m = Invoke-RestMethod -Method Get -Uri "$BaseUrl/api/outbox/metrics" -Headers $Headers
Assert-True ($null -ne $m.pending) "outbox metrics 缺少 pending"

$dead = Invoke-RestMethod -Method Get -Uri "$BaseUrl/api/outbox/deadletters?limit=5" -Headers $Headers
if ($dead.items.Count -gt 0) {
  Invoke-RestMethod -Method Post -Uri "$BaseUrl/api/outbox/deadletters/$($dead.items[0].id)/replay" -Headers $Headers | Out-Null
}
