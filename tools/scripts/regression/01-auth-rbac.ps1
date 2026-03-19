param(
  [string]$BaseUrl,
  [hashtable]$Headers
)

$users = Invoke-RestMethod -Method Get -Uri "$BaseUrl/api/users?limit=20" -Headers $Headers
Assert-True ($null -ne $users.items) "users.items 不能为空"
