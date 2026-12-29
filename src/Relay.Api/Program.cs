using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Relay.Application;
using Relay.Domain;
using Relay.Infrastructure;

var builder = WebApplication.CreateBuilder(args);

builder.Services.AddOpenApi();
builder.Services.AddDbContext<RelayDbContext>(o =>
    o.UseNpgsql(builder.Configuration.GetConnectionString("Relay")));
builder.Services.AddSingleton<TaskPublisher>();
builder.Services.AddHostedService<SchedulerService>();
builder.Services.AddHostedService<OutboxPublisherService>();

var app = builder.Build();

if (app.Environment.IsDevelopment()) app.MapOpenApi();

// ---------- public API ----------

app.MapPost("/api/v1/workflows", async (WorkflowDefinition def, RelayDbContext db) =>
{
    var error = WorkflowValidator.Validate(def);
    if (error is not null) return Results.BadRequest(new { error });

    var last = await db.WorkflowVersions
        .Where(w => w.Name == def.Name)
        .MaxAsync(w => (int?)w.Version) ?? 0;

    var saved = new WorkflowVersion
    {
        Id = Guid.NewGuid(), Name = def.Name, Version = last + 1,
        DefinitionJson = JsonSerializer.Serialize(def)
    };
    db.Add(saved);
    await db.SaveChangesAsync();
    return Results.Ok(new { saved.Id, saved.Version });
});

app.MapPost("/api/v1/workflows/{id:guid}/runs", async (Guid id, RelayDbContext db) =>
{
    var version = await db.WorkflowVersions.FindAsync(id);
    if (version is null) return Results.NotFound();

    var def = JsonSerializer.Deserialize<WorkflowDefinition>(version.DefinitionJson)!;
    var run = new WorkflowRun
    {
        Id = Guid.NewGuid(), WorkflowVersionId = id,
        Status = RunStatus.Running, StartedAt = DateTime.UtcNow
    };
    db.Add(run);

    foreach (var t in def.Tasks!)
        db.Add(new TaskRun
        {
            Id = Guid.NewGuid(), WorkflowRunId = run.Id,
            TaskKey = t.Key, Status = TaskRunStatus.Pending
        });

    await db.SaveChangesAsync();
    return Results.Ok(new { runId = run.Id });
});

app.MapGet("/api/v1/runs/{runId:guid}/tasks", async (Guid runId, RelayDbContext db) =>
{
    var tasks = await db.TaskRuns.Where(t => t.WorkflowRunId == runId)
        .OrderBy(t => t.TaskKey).ToListAsync();
    return tasks.Select(t => new { t.TaskKey, Status = t.Status.ToString(), t.AttemptCount });
});

// ---------- worker API ----------

app.MapPost("/internal/v1/tasks/{id:guid}/claim",
    async (Guid id, ClaimRequest req, RelayDbContext db) =>
{
    var token = Guid.NewGuid();
    await using var tx = await db.Database.BeginTransactionAsync();

    var rows = await db.TaskRuns
        .Where(t => t.Id == id && t.Status == TaskRunStatus.Ready)
        .ExecuteUpdateAsync(s => s
            .SetProperty(t => t.Status, TaskRunStatus.Running)
            .SetProperty(t => t.WorkerId, req.WorkerId)
            .SetProperty(t => t.LeaseToken, token)
            .SetProperty(t => t.LeaseExpiresAt, t => DateTime.UtcNow.AddSeconds(15))
            .SetProperty(t => t.AttemptCount, t => t.AttemptCount + 1));
    if (rows == 0) return Results.NoContent();

    var task = await db.TaskRuns.AsNoTracking().SingleAsync(t => t.Id == id);
    db.TaskAttempts.Add(new TaskAttempt
    {
        Id = Guid.NewGuid(), TaskRunId = id,
        AttemptNumber = task.AttemptCount, StartedAt = DateTime.UtcNow
    });
    await db.SaveChangesAsync();
    await tx.CommitAsync();
    return Results.Ok(new { task.Id, task.TaskKey, LeaseToken = token });
});

app.MapPost("/internal/v1/tasks/{id:guid}/heartbeat",
    async (Guid id, ReportRequest req, RelayDbContext db) =>
{
    var rows = await db.TaskRuns
        .Where(t => t.Id == id && t.Status == TaskRunStatus.Running && t.LeaseToken == req.LeaseToken)
        .ExecuteUpdateAsync(s => s
            .SetProperty(t => t.LeaseExpiresAt, t => DateTime.UtcNow.AddSeconds(15)));
    return rows == 1 ? Results.Ok() : Results.Conflict();
});

async Task<IResult> Report(Guid id, ReportRequest req, bool ok, RelayDbContext db)
{
    await using var tx = await db.Database.BeginTransactionAsync();

    var task = await db.TaskRuns.AsNoTracking().SingleOrDefaultAsync(t =>
        t.Id == id && t.Status == TaskRunStatus.Running && t.LeaseToken == req.LeaseToken);
    if (task is null) return Results.Conflict();

    var retry = !ok && req.Retryable && task.AttemptCount < RetryPolicy.MaxAttempts;
    var next = ok ? TaskRunStatus.Succeeded
             : retry ? TaskRunStatus.RetryWait : TaskRunStatus.Failed;
    DateTime? availableAt = retry ? DateTime.UtcNow + RetryPolicy.Delay(task.AttemptCount) : null;

    var rows = await db.TaskRuns
        .Where(t => t.Id == id && t.Status == TaskRunStatus.Running && t.LeaseToken == req.LeaseToken)
        .ExecuteUpdateAsync(s => s
            .SetProperty(t => t.Status, next)
            .SetProperty(t => t.AvailableAt, availableAt)
            .SetProperty(t => t.LeaseToken, (Guid?)null)
            .SetProperty(t => t.LeaseExpiresAt, (DateTime?)null));
    if (rows == 0) return Results.Conflict();

    var error = ok ? null : req.Error ?? "Task failed";
    await db.TaskAttempts
        .Where(a => a.TaskRunId == id && a.AttemptNumber == task.AttemptCount)
        .ExecuteUpdateAsync(s => s
            .SetProperty(a => a.FinishedAt, DateTime.UtcNow)
            .SetProperty(a => a.Error, error));

    await tx.CommitAsync();
    return Results.Ok();
}

app.MapPost("/internal/v1/tasks/{id:guid}/complete",
    (Guid id, ReportRequest req, RelayDbContext db) => Report(id, req, true, db));

app.MapPost("/internal/v1/tasks/{id:guid}/fail",
    (Guid id, ReportRequest req, RelayDbContext db) => Report(id, req, false, db));

app.Run();