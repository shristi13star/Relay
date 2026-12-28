using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Relay.Application;
using Relay.Domain;
using Relay.Infrastructure;

public class SchedulerService(IServiceScopeFactory scopes, ILogger<SchedulerService> log) : BackgroundService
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

            foreach (var task in tasks.Where(t => t.Status == TaskRunStatus.Pending))
            {
                var parents = def.Tasks!.Single(s => s.Key == task.TaskKey).DependsOn ?? [];
                if (parents.All(done.Contains)) task.MoveTo(TaskRunStatus.Ready);
            }
            await db.SaveChangesAsync(ct);

            foreach (var task in tasks.Where(t => t.Status == TaskRunStatus.Ready))
            {
                task.MoveTo(TaskRunStatus.Running);
                await db.SaveChangesAsync(ct);

                log.LogInformation("Running task {Key}", task.TaskKey);
                await Task.Delay(2000, ct);   // dummy handler: pretend to work

                task.MoveTo(TaskRunStatus.Succeeded);
                await db.SaveChangesAsync(ct);
            }

            if (tasks.All(t => t.Status == TaskRunStatus.Succeeded))
            {
                run.Status = RunStatus.Succeeded;
                run.FinishedAt = DateTime.UtcNow;
                await db.SaveChangesAsync(ct);
            }
        }
    }
}