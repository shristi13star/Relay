$h = @{ "X-Api-Key" = "shristi-dev-key" }
$tasks = 1..20 | ForEach-Object { @{ key = "t$_"; type = "echo" } }
$body = @{ name = "bench-$(Get-Date -Format yyyyMMddHHmmss)"; tasks = $tasks } | ConvertTo-Json -Depth 4
$wf = Invoke-RestMethod http://localhost:5080/api/v1/workflows -Method Post -Headers $h -ContentType "application/json" -Body $body
1..10 | ForEach-Object {
    $null = Invoke-RestMethod "http://localhost:5080/api/v1/workflows/$($wf.id)/runs" -Method Post -Headers $h
}
Start-Sleep 60
Get-Content deploy/bench.sql | docker compose -f deploy/docker-compose.yml exec -T postgres psql -U relay -d relay