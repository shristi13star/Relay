using System.Text.Json;
using Relay.Application;
using Relay.Domain;
using Microsoft.EntityFrameworkCore;
using Relay.Infrastructure;

var builder = WebApplication.CreateBuilder(args);
// Add services to the container.
// Learn more about configuring OpenAPI at https://aka.ms/aspnet/openapi
builder.Services.AddOpenApi();
builder.Services.AddDbContext<RelayDbContext>(options =>
    options.UseNpgsql(builder.Configuration.GetConnectionString("Relay")));

builder.Services.AddHostedService<SchedulerService>();
builder.Services.AddSingleton<TaskPublisher>();
builder.Services.AddHostedService<OutboxPublisherService>();
var app = builder.Build();

// Configure the HTTP request pipeline.
if (app.Environment.IsDevelopment())
{
    app.MapOpenApi();
}

app.UseHttpsRedirection();

var summaries = new[]
{
    "Freezing", "Bracing", "Chilly", "Cool", "Mild", "Warm", "Balmy", "Hot", "Sweltering", "Scorching"
};

app.MapGet("/weatherforecast", () =>
{
    var forecast =  Enumerable.Range(1, 5).Select(index =>
        new WeatherForecast
        (
            DateOnly.FromDateTime(DateTime.Now.AddDays(index)),
            Random.Shared.Next(-20, 55),
            summaries[Random.Shared.Next(summaries.Length)]
        ))
        .ToArray();
    return forecast;
})
.WithName("GetWeatherForecast");
app.MapPost("/api/v1/workflows", async (WorkflowDefinition def, RelayDbContext db) =>
{
    // 1. reject broken workflows
    var error = WorkflowValidator.Validate(def);
    if (error is not null) return Results.BadRequest(new { error });

    // 2. same name again = next version
    var last = await db.WorkflowVersions
        .Where(w => w.Name == def.Name)
        .MaxAsync(w => (int?)w.Version) ?? 0;

    // 3. save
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
    return tasks.Select(t => new { t.TaskKey, Status = t.Status.ToString() });
});
app.MapPost("/internal/v1/tasks/{id:guid}/claim",
    async (Guid id, ClaimRequest req, RelayDbContext db) =>
{
    var token = Guid.NewGuid();

    // only succeeds if the task is still Ready
    var rows = await db.TaskRuns
        .Where(t => t.Id == id && t.Status == TaskRunStatus.Ready)
        .ExecuteUpdateAsync(s => s
            .SetProperty(t => t.Status, TaskRunStatus.Running)
            .SetProperty(t => t.WorkerId, req.WorkerId)
            .SetProperty(t => t.LeaseToken, token));

    if (rows == 0) return Results.NoContent();   // duplicate or already taken

    var task = await db.TaskRuns.AsNoTracking().SingleAsync(t => t.Id == id);
    return Results.Ok(new { task.Id, task.TaskKey, LeaseToken = token });
});

async Task<IResult> Report(Guid id, Guid token, TaskRunStatus result, RelayDbContext db)
{
    var rows = await db.TaskRuns
        .Where(t => t.Id == id && t.Status == TaskRunStatus.Running && t.LeaseToken == token)
        .ExecuteUpdateAsync(s => s.SetProperty(t => t.Status, result));
    return rows == 1 ? Results.Ok() : Results.Conflict();
}

app.MapPost("/internal/v1/tasks/{id:guid}/complete",
    (Guid id, ReportRequest req, RelayDbContext db) =>
        Report(id, req.LeaseToken, TaskRunStatus.Succeeded, db));

app.MapPost("/internal/v1/tasks/{id:guid}/fail",
    (Guid id, ReportRequest req, RelayDbContext db) =>
        Report(id, req.LeaseToken, TaskRunStatus.Failed, db));
app.Run();

record WeatherForecast(DateOnly Date, int TemperatureC, string? Summary)
{
    public int TemperatureF => 32 + (int)(TemperatureC / 0.5556);
}
