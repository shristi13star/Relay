# Benchmark

Setup: Docker Desktop on a Windows laptop, 200 independent tasks
(10 runs × 20), 100 ms simulated work, one run per worker count.

| Workers | Tasks/sec | p50 wait (s) | p95 wait (s) |
|---|---|---|---|
| 1 | 7.2 | 14.06 | 25.67 |
| 2 | 13.4 | 7.50 | 13.02 |
| 4 | 20.5 | 5.48 | 8.24 |

Wait is from outbox creation to attempt start, so it includes backlog time.