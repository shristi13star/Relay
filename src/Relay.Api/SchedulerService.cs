using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Relay.Application;
using Relay.Domain;
using Relay.Infrastructure;

public class SchedulerService(IServiceScopeFactory scopes, ILogger<SchedulerService> log)
    : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken ct)
    {
        while (!ct.IsCancellationRequested)
        {
            try { await TickAsync(ct); }
            catch (Exception ex) { log.LogError(ex, "Scheduler tick failed"); }
            await Task.Delay(1000, ct);
        }
    }

    private async Task TickAsync(CancellationToken ct)
    {
        using var scope = scopes.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<RelayDbContext>();

        await RecoverExpiredAsync(db, ct);

        var runs = await db.WorkflowRuns.Where(r => r.Status == RunStatus.Running).ToListAsync(ct);
        foreach (var run in runs)
        {
            var version = await db.WorkflowVersions.SingleAsync(v => v.Id == run.WorkflowVersionId, ct);
            var def = JsonSerializer.Deserialize<WorkflowDefinition>(version.DefinitionJson)!;
            var tasks = await db.TaskRuns.Where(t => t.WorkflowRunId == run.Id).ToListAsync(ct);
            var done = tasks.Where(t => t.Status == TaskRunStatus.Succeeded)
                            .Select(t => t.TaskKey).ToHashSet();

            foreach (var task in tasks)
            {
                var unlocked = task.Status == TaskRunStatus.Pending &&
                    (def.Tasks!.Single(s => s.Key == task.TaskKey).DependsOn ?? []).All(done.Contains);
                var retryDue = task.Status == TaskRunStatus.RetryWait &&
                    task.AvailableAt <= DateTime.UtcNow;
                if (!unlocked && !retryDue) continue;

                task.MoveTo(TaskRunStatus.Ready);
                db.OutboxEvents.Add(new OutboxEvent
                {
                    Id = Guid.NewGuid(), TaskRunId = task.Id, CreatedAt = DateTime.UtcNow
                });
                log.LogInformation("Ready: {Key}", task.TaskKey);
            }

            var failed = tasks.Any(t => t.Status == TaskRunStatus.Failed);
            if (failed || tasks.All(t => t.Status == TaskRunStatus.Succeeded))
            {
                run.Status = failed ? RunStatus.Failed : RunStatus.Succeeded;
                run.FinishedAt = DateTime.UtcNow;
            }

            await db.SaveChangesAsync(ct);
        }
    }

    private async Task RecoverExpiredAsync(RelayDbContext db, CancellationToken ct)
    {
        var expired = await db.TaskRuns.AsNoTracking()
            .Where(t => t.Status == TaskRunStatus.Running && t.LeaseExpiresAt < DateTime.UtcNow)
            .ToListAsync(ct);

        foreach (var task in expired)
        {
            var retry = task.AttemptCount < RetryPolicy.MaxAttempts;
            var next = retry ? TaskRunStatus.RetryWait : TaskRunStatus.Failed;
            DateTime? availableAt = retry
                ? DateTime.UtcNow + RetryPolicy.Delay(task.AttemptCount) : null;

            await using var tx = await db.Database.BeginTransactionAsync(ct);

            // only if the lease is still the same and still expired
            var rows = await db.TaskRuns
                .Where(t => t.Id == task.Id && t.Status == TaskRunStatus.Running
                    && t.LeaseToken == task.LeaseToken && t.LeaseExpiresAt < DateTime.UtcNow)
                .ExecuteUpdateAsync(s => s
                    .SetProperty(t => t.Status, next)
                    .SetProperty(t => t.AvailableAt, availableAt)
                    .SetProperty(t => t.LeaseToken, (Guid?)null)
                    .SetProperty(t => t.LeaseExpiresAt, (DateTime?)null), ct);
            if (rows == 0) continue;

            await db.TaskAttempts
                .Where(a => a.TaskRunId == task.Id && a.AttemptNumber == task.AttemptCount)
                .ExecuteUpdateAsync(s => s
                    .SetProperty(a => a.FinishedAt, DateTime.UtcNow)
                    .SetProperty(a => a.Error, "Lease expired"), ct);

            await tx.CommitAsync(ct);
            log.LogWarning("Lease expired: {Key} -> {Status}", task.TaskKey, next);
        }
    }
}