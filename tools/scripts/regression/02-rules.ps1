param(
  [string]$BaseUrl,
  [hashtable]$Headers
)

$rules = @(
  @{ id="reg_threshold"; body=@{ alarmType="rule_reg_threshold"; ruleType="Threshold"; source="Parameter"; parameter="ActualLoad"; comparator=">"; threshold=1; sustainSeconds=0; level="Warning"; enabled=$true } },
  @{ id="reg_jump"; body=@{ alarmType="rule_reg_jump"; ruleType="Jump"; source="Parameter"; parameter="ActualLoad"; comparator=">"; threshold=5; sustainSeconds=0; level="Major"; enabled=$true } },
  @{ id="reg_composite"; body=@{ alarmType="rule_reg_composite"; ruleType="Composite"; source="Parameter"; parameter="ActualLoad"; comparator=">"; threshold=80; secondarySource="WindSpeed"; secondaryComparator=">"; secondaryThreshold=10; combineLogic="AND"; sustainSeconds=1; level="Major"; enabled=$true } },
  @{ id="reg_expression"; body=@{ alarmType="rule_reg_expression"; ruleType="Expression"; source="Parameter"; parameter="ActualLoad"; comparator=">"; threshold=0; sustainSeconds=1; level="Critical"; enabled=$true; ruleExpressionJson=(@{ logic="AND"; conditions=@(@{ source="Parameter"; parameter="ActualLoad"; comparator=">"; threshold=70 }, @{ source="WindSpeed"; comparator=">"; threshold=8 }) } | ConvertTo-Json -Depth 10 -Compress) } }
)

foreach ($r in $rules) {
  Invoke-RestMethod -Method Put `
    -Uri "$BaseUrl/api/rules/$($r.id)" `
    -Headers $Headers `
    -ContentType "application/json" `
    -Body ($r.body | ConvertTo-Json -Depth 20) | Out-Null
}

$ruleList = Invoke-RestMethod -Method Get -Uri "$BaseUrl/api/rules?enabled=true" -Headers $Headers
Assert-True ($ruleList.items.Count -ge 4) "规则条数不足"
