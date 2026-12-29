using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Relay.Application;
using Relay.Domain;
using Relay.Infrastructure;

public class SchedulerService(IServiceScopeFactory scopes, ILogger<SchedulerService> log,
    TaskPublisher publisher) : BackgroundService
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

        var runs = await db.WorkflowRuns.Where(r => r.Status == RunStatus.Running).ToListAsync(ct);
        foreach (var run in runs)
        {
            var version = await db.WorkflowVersions.SingleAsync(v => v.Id == run.WorkflowVersionId, ct);
            var def = JsonSerializer.Deserialize<WorkflowDefinition>(version.DefinitionJson)!;
            var tasks = await db.TaskRuns.Where(t => t.WorkflowRunId == run.Id).ToListAsync(ct);
            var done = tasks.Where(t => t.Status == TaskRunStatus.Succeeded)
                            .Select(t => t.TaskKey).ToHashSet();

            // 1. unlock tasks whose parents have all succeeded
            var newlyReady = new List<TaskRun>();
            foreach (var task in tasks.Where(t => t.Status == TaskRunStatus.Pending))
            {
                var parents = def.Tasks!.Single(s => s.Key == task.TaskKey).DependsOn ?? [];
                if (parents.All(done.Contains))
                {
                    task.MoveTo(TaskRunStatus.Ready);
                    newlyReady.Add(task);
                }
            }
            await db.SaveChangesAsync(ct);

            // 2. tell the workers
            foreach (var task in newlyReady)
            {
                await publisher.PublishAsync(task.Id, ct);
                log.LogInformation("Queued task {Key}", task.TaskKey);
            }

            // 3. close finished runs
            var failed = tasks.Any(t => t.Status == TaskRunStatus.Failed);
            if (failed || tasks.All(t => t.Status == TaskRunStatus.Succeeded))
            {
                run.Status = failed ? RunStatus.Failed : RunStatus.Succeeded;
                run.FinishedAt = DateTime.UtcNow;
                await db.SaveChangesAsync(ct);
            }
        }
    }
}