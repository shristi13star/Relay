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
app.Run();

record WeatherForecast(DateOnly Date, int TemperatureC, string? Summary)
{
    public int TemperatureF => 32 + (int)(TemperatureC / 0.5556);
}
