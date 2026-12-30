# Relay

A small distributed workflow engine. You define tasks and their dependencies,
and Relay runs them in order on multiple workers, recovering from failures.

![Workflow graph](docs/graph.png)

## Features
- DAG validation (cycles, duplicate keys, unknown dependencies)
- Parallel workers over RabbitMQ, with atomic task claiming
- Transactional outbox, leases, heartbeats and retries with backoff
- Dashboard with graph, attempt history, retry and cancel
- API keys with per-owner isolation

## Architecture
```
Dashboard → API → PostgreSQL (source of truth)
                   ↓ outbox
               RabbitMQ → Workers → API (claim, heartbeat, report)
```

## Quick start
Needs Docker Desktop.
```
docker compose -f deploy/docker-compose.yml up -d --build
```
Open http://localhost:3000, then create and start a run (PowerShell):
```
$h = @{ "X-Api-Key" = "shristi-dev-key" }
$wf = Invoke-RestMethod http://localhost:5080/api/v1/workflows -Method Post -Headers $h -ContentType "application/json" -Body '{"name":"demo","tasks":[{"key":"a","type":"echo"},{"key":"b","type":"echo","dependsOn":["a"]}]}'
Invoke-RestMethod "http://localhost:5080/api/v1/workflows/$($wf.id)/runs" -Method Post -Headers $h
```

## Design decisions
- **PostgreSQL is the source of truth.** The queue only announces work.
- **At-least-once delivery.** Handlers must be safe to repeat.
- **Lease tokens** stop an old worker from reporting a reassigned task.

## Benchmark
1 to 4 workers took throughput from 7.2 to 20.5 tasks/sec.
See [details](docs/benchmark-results.md).

## Known limitations
- Task handlers are simulated
- Assumes a single scheduler
- A failed task stops the rest of its run from being scheduled
- Development keys are in the repo, and the dashboard has no login
- No metrics or tracing