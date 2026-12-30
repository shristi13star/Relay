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
builder.WebHost.ConfigureKestrel(o => o.Limits.MaxRequestBodySize = 64 * 1024);

var app = builder.Build();
if (app.Configuration.GetValue<bool>("MigrateOnStart"))
{
    using var scope = app.Services.CreateScope();
    scope.ServiceProvider.GetRequiredService<RelayDbContext>().Database.Migrate();
}
if (app.Environment.IsDevelopment()) app.MapOpenApi();

// ---------- who is calling? ----------

var apiKeys = app.Configuration.GetSection("ApiKeys").GetChildren()
    .ToDictionary(c => c.Key, c => c.Value!);
var workerKey = app.Configuration["WorkerKey"];

app.Use(async (ctx, next) =>
{
    if (ctx.Request.Path.StartsWithSegments("/api"))
    {
        var key = ctx.Request.Headers["X-Api-Key"].ToString();
        if (!apiKeys.TryGetValue(key, out var owner))
        {
            ctx.Response.StatusCode = 401;
            return;
        }
        ctx.Items["owner"] = owner;
    }
    else if (ctx.Request.Path.StartsWithSegments("/internal") &&
             ctx.Request.Headers["X-Worker-Key"].ToString() != workerKey)
    {
        ctx.Response.StatusCode = 401;
        return;
    }
    await next(ctx);
});

static string Owner(HttpContext ctx) => (string)ctx.Items["owner"]!;

static Task<bool> OwnsRun(Guid runId, string owner, RelayDbContext db) =>
    db.WorkflowRuns.AnyAsync(r => r.Id == runId &&
        db.WorkflowVersions.Any(v => v.Id == r.WorkflowVersionId && v.OwnerId == owner));

// ---------- public API ----------

app.MapPost("/api/v1/workflows", async (WorkflowDefinition def, HttpContext ctx, RelayDbContext db) =>
{
    var error = WorkflowValidator.Validate(def);
    if (error is not null) return Results.BadRequest(new { error });

    var owner = Owner(ctx);
    var last = await db.WorkflowVersions
        .Where(w => w.OwnerId == owner && w.Name == def.Name)
        .MaxAsync(w => (int?)w.Version) ?? 0;

    var saved = new WorkflowVersion
    {
        Id = Guid.NewGuid(), OwnerId = owner, Name = def.Name, Version = last + 1,
        DefinitionJson = JsonSerializer.Serialize(def)
    };
    db.Add(saved);
    await db.SaveChangesAsync();
    return Results.Ok(new { saved.Id, saved.Version });
});

app.MapPost("/api/v1/workflows/{id:guid}/runs", async (Guid id, HttpContext ctx, RelayDbContext db) =>
{
    var owner = Owner(ctx);
    var version = await db.WorkflowVersions
        .SingleOrDefaultAsync(v => v.Id == id && v.OwnerId == owner);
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

app.MapGet("/api/v1/runs", async (HttpContext ctx, RelayDbContext db) =>
{
    var owner = Owner(ctx);
    var runs = await (
        from r in db.WorkflowRuns
        join v in db.WorkflowVersions on r.WorkflowVersionId equals v.Id
        where v.OwnerId == owner
        orderby r.StartedAt descending
        select new { r.Id, v.Name, r.Status, r.StartedAt })
        .Take(20).ToListAsync();

    return runs.Select(r => new { r.Id, r.Name, Status = r.Status.ToString(), r.StartedAt });
});

app.MapGet("/api/v1/runs/{runId:guid}/tasks", async (Guid runId, HttpContext ctx, RelayDbContext db) =>
{
    if (!await OwnsRun(runId, Owner(ctx), db)) return Results.NotFound();

    var run = (await db.WorkflowRuns.FindAsync(runId))!;
    var version = (await db.WorkflowVersions.FindAsync(run.WorkflowVersionId))!;
    var def = JsonSerializer.Deserialize<WorkflowDefinition>(version.DefinitionJson)!;

    var tasks = await db.TaskRuns.Where(t => t.WorkflowRunId == runId)
        .OrderBy(t => t.TaskKey).ToListAsync();
    return Results.Ok(tasks.Select(t => new
    {
        t.Id, t.TaskKey, Status = t.Status.ToString(), t.AttemptCount,
        DependsOn = def.Tasks!.Single(s => s.Key == t.TaskKey).DependsOn ?? new List<string>()
    }));
});

app.MapGet("/api/v1/tasks/{taskId:guid}/attempts", async (Guid taskId, HttpContext ctx, RelayDbContext db) =>
{
    var task = await db.TaskRuns.FindAsync(taskId);
    if (task is null || !await OwnsRun(task.WorkflowRunId, Owner(ctx), db)) return Results.NotFound();

    return Results.Ok(await db.TaskAttempts.Where(a => a.TaskRunId == taskId)
        .OrderBy(a => a.AttemptNumber)
        .Select(a => new { a.AttemptNumber, a.StartedAt, a.FinishedAt, a.Error })
        .ToListAsync());
});

app.MapPost("/api/v1/tasks/{taskId:guid}/retry", async (Guid taskId, HttpContext ctx, RelayDbContext db) =>
{
    var task = await db.TaskRuns.FindAsync(taskId);
    if (task is null || !await OwnsRun(task.WorkflowRunId, Owner(ctx), db)) return Results.NotFound();

    var run = (await db.WorkflowRuns.FindAsync(task.WorkflowRunId))!;
    if (task.Status != TaskRunStatus.Failed || run.Status == RunStatus.Cancelled)
        return Results.Conflict(new { error = "Task cannot be retried" });

    task.MoveTo(TaskRunStatus.Ready);
    run.Status = RunStatus.Running;
    run.FinishedAt = null;
    db.OutboxEvents.Add(new OutboxEvent
        { Id = Guid.NewGuid(), TaskRunId = taskId, CreatedAt = DateTime.UtcNow });
    await db.SaveChangesAsync();
    return Results.Ok();
});

app.MapPost("/api/v1/runs/{runId:guid}/cancel", async (Guid runId, HttpContext ctx, RelayDbContext db) =>
{
    if (!await OwnsRun(runId, Owner(ctx), db)) return Results.NotFound();

    var run = (await db.WorkflowRuns.FindAsync(runId))!;
    if (run.Status != RunStatus.Running) return Results.Conflict(new { error = "Run is not running" });

    var open = await db.TaskRuns.Where(t => t.WorkflowRunId == runId &&
        t.Status != TaskRunStatus.Succeeded && t.Status != TaskRunStatus.Failed &&
        t.Status != TaskRunStatus.Blocked && t.Status != TaskRunStatus.Cancelled).ToListAsync();
    foreach (var t in open)
    {
        t.MoveTo(TaskRunStatus.Cancelled);
        t.LeaseToken = null;
        t.LeaseExpiresAt = null;
    }
    run.Status = RunStatus.Cancelled;
    run.FinishedAt = DateTime.UtcNow;
    await db.SaveChangesAsync();

    var ids = open.Select(t => t.Id).ToList();
    await db.TaskAttempts.Where(a => ids.Contains(a.TaskRunId) && a.FinishedAt == null)
        .ExecuteUpdateAsync(s => s
            .SetProperty(a => a.FinishedAt, DateTime.UtcNow)
            .SetProperty(a => a.Error, "Cancelled"));
    return Results.Ok();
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
app.MapGet("/health", async (RelayDbContext db) =>
    await db.Database.CanConnectAsync()
        ? Results.Ok(new { status = "healthy" })
        : Results.StatusCode(503));
app.Run();