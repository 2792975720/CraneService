function Assert-True {
  param([bool]$Condition, [string]$Message)
  if (-not $Condition) { throw "ASSERT FAILED: $Message" }
}

function Login-Api {
  param(
    [string]$BaseUrl,
    [string]$Username,
    [string]$Password
  )

  $login = Invoke-RestMethod -Method Post `
    -Uri "$BaseUrl/api/auth/login" `
    -ContentType "application/json" `
    -Body (@{ username = $Username; password = $Password } | ConvertTo-Json)
  Assert-True (-not [string]::IsNullOrWhiteSpace($login.token)) "token 不能为空"
  return $login
}

function New-AuthHeader {
  param([string]$Token)
  return @{ Authorization = "Bearer $Token"; Accept = "application/json" }
}
