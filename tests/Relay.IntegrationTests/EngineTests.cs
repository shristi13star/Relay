using System.Net;
using System.Net.Http.Json;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Relay.Domain;
using Relay.Infrastructure;

namespace Relay.IntegrationTests;

public record Saved(Guid Id);
public record Started(Guid RunId);
public record Claimed(Guid Id, string TaskKey, Guid LeaseToken);

public class EngineTests(WebApplicationFactory<Program> app)
    : IClassFixture<WebApplicationFactory<Program>>
{
    [Fact]
    public async Task Runs_in_order_and_ignores_duplicate_claim()
    {
        var api = app.CreateClient();
        api.DefaultRequestHeaders.Add("X-Api-Key", "shristi-dev-key");
        api.DefaultRequestHeaders.Add("X-Worker-Key", "worker-dev-key");

        // workflow: a -> b
        var res = await api.PostAsJsonAsync("/api/v1/workflows", new
        {
            name = $"it-{Guid.NewGuid()}",
            tasks = new object[]
            {
                new { key = "a", type = "echo" },
                new { key = "b", type = "echo", dependsOn = new[] { "a" } }
            }
        });
        var wf = (await res.Content.ReadFromJsonAsync<Saved>())!;
        res = await api.PostAsync($"/api/v1/workflows/{wf.Id}/runs", null);
        var run = (await res.Content.ReadFromJsonAsync<Started>())!.RunId;

        // a becomes Ready, b must wait
        var a = await WaitForReady(run, "a");
        Assert.Equal(TaskRunStatus.Pending, (await Find(run, "b")).Status);

        // the same claim twice: only the first wins
        var url = $"/internal/v1/tasks/{a.Id}/claim";
        var first = await api.PostAsJsonAsync(url, new { workerId = "w1" });
        var second = await api.PostAsJsonAsync(url, new { workerId = "w2" });
        Assert.Equal(HttpStatusCode.OK, first.StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, second.StatusCode);

        // finishing a unlocks b
        var claim = (await first.Content.ReadFromJsonAsync<Claimed>())!;
        var done = await api.PostAsJsonAsync(
            $"/internal/v1/tasks/{a.Id}/complete", new { claim.LeaseToken });
        done.EnsureSuccessStatusCode();
        await WaitForReady(run, "b");
    }

    private async Task<TaskRun> Find(Guid run, string key)
    {
        using var scope = app.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<RelayDbContext>();
        return await db.TaskRuns.AsNoTracking()
            .SingleAsync(t => t.WorkflowRunId == run && t.TaskKey == key);
    }

    private async Task<TaskRun> WaitForReady(Guid run, string key)
    {
        for (var i = 0; i < 40; i++)
        {
            var task = await Find(run, key);
            if (task.Status == TaskRunStatus.Ready) return task;
            await Task.Delay(500);
        }
        throw new TimeoutException($"{key} never became Ready");
    }
}