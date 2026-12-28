using System.Net;
using System.Net.Http.Json;

namespace Relay.Worker;

public record Claim(Guid Id, string TaskKey, Guid LeaseToken);

public class Worker(ILogger<Worker> log) : BackgroundService
{
    private readonly HttpClient api = new() { BaseAddress = new Uri("http://localhost:5080") };
    private readonly string workerId = $"worker-{Environment.ProcessId}";

    protected override async Task ExecuteAsync(CancellationToken ct)
    {
        while (!ct.IsCancellationRequested)
        {
            try
            {
                // 1. ask for a task
                var res = await api.PostAsJsonAsync("/internal/v1/tasks/claim", new { workerId }, ct);
                res.EnsureSuccessStatusCode();
                if (res.StatusCode == HttpStatusCode.NoContent)
                {
                    await Task.Delay(1000, ct);
                    continue;
                }
                var claim = (await res.Content.ReadFromJsonAsync<Claim>(ct))!;

                // 2. do the work (dummy)
                log.LogInformation("{Worker} running {Key}", workerId, claim.TaskKey);
                await Task.Delay(5000, ct);

                // 3. report
                var done = await api.PostAsJsonAsync(
                    $"/internal/v1/tasks/{claim.Id}/complete", new { claim.LeaseToken }, ct);
                done.EnsureSuccessStatusCode();
                log.LogInformation("{Worker} finished {Key}", workerId, claim.TaskKey);
            }
            catch (Exception ex) when (!ct.IsCancellationRequested)
            {
                log.LogError("Worker error: {Message}", ex.Message);
                await Task.Delay(2000, ct);
            }
        }
    }
}