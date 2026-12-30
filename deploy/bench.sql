WITH t AS (
  SELECT EXTRACT(EPOCH FROM a."StartedAt" - o."CreatedAt") AS wait,
         a."FinishedAt" AS finished, r."StartedAt" AS started
  FROM "TaskRuns" tr
  JOIN "WorkflowRuns" r ON r."Id" = tr."WorkflowRunId"
  JOIN "WorkflowVersions" v ON v."Id" = r."WorkflowVersionId"
  JOIN "OutboxEvents" o ON o."TaskRunId" = tr."Id"
  JOIN "TaskAttempts" a ON a."TaskRunId" = tr."Id"
  WHERE tr."AttemptCount" = 1 AND tr."Status" = 'Succeeded'
    AND v."Name" = (SELECT "Name" FROM "WorkflowVersions"
                    WHERE "Name" LIKE 'bench-%' ORDER BY "Name" DESC LIMIT 1)
)
SELECT count(*) AS tasks,
  round((count(*) / EXTRACT(EPOCH FROM max(finished) - min(started)))::numeric, 1) AS tasks_per_sec,
  round(percentile_cont(0.5) WITHIN GROUP (ORDER BY wait)::numeric, 2) AS p50_wait_s,
  round(percentile_cont(0.95) WITHIN GROUP (ORDER BY wait)::numeric, 2) AS p95_wait_s
FROM t;