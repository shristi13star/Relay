using System.Net;
using System.Net.Http.Json;
using System.Text;
using RabbitMQ.Client;
using RabbitMQ.Client.Events;

namespace Relay.Worker;

public record Claim(Guid Id, string TaskKey, Guid LeaseToken);

public class Worker(ILogger<Worker> log, IConfiguration config) : BackgroundService
{
   private readonly HttpClient api = new()
{
    BaseAddress = new Uri(config["ApiUrl"] ?? "http://localhost:5080"),
    DefaultRequestHeaders = { { "X-Worker-Key", config["WorkerKey"] ?? "worker-dev-key" } }
};
   private readonly string workerId = $"worker-{Environment.MachineName}-{Environment.ProcessId}";

    protected override async Task ExecuteAsync(CancellationToken ct)
    {
        var factory = new ConnectionFactory { HostName = config["Rabbit:Host"] ?? "localhost" };
        await using var connection = await factory.CreateConnectionAsync(ct);
        await using var channel = await connection.CreateChannelAsync(cancellationToken: ct);
        await channel.QueueDeclareAsync("tasks", durable: true,
            exclusive: false, autoDelete: false, cancellationToken: ct);
        await channel.BasicQosAsync(0, 1, false, ct);

        var consumer = new AsyncEventingBasicConsumer(channel);
        consumer.ReceivedAsync += async (_, msg) =>
        {
            try
            {
                var taskId = Guid.Parse(Encoding.UTF8.GetString(msg.Body.ToArray()));
                await RunAsync(taskId, ct);
                await channel.BasicAckAsync(msg.DeliveryTag, false, ct);
            }
            catch (Exception ex) when (!ct.IsCancellationRequested)
            {
                log.LogError("Worker error: {Message}", ex.Message);
                await Task.Delay(2000, ct);
                await channel.BasicNackAsync(msg.DeliveryTag, false, requeue: true, ct);
            }
        };

        await channel.BasicConsumeAsync("tasks", autoAck: false, consumer, ct);
        log.LogInformation("{Worker} waiting for tasks", workerId);
        await Task.Delay(Timeout.Infinite, ct);
    }

    private async Task RunAsync(Guid taskId, CancellationToken ct)
    {
        var res = await api.PostAsJsonAsync(
            $"/internal/v1/tasks/{taskId}/claim", new { workerId }, ct);
        res.EnsureSuccessStatusCode();
        if (res.StatusCode == HttpStatusCode.NoContent) return;

        var claim = (await res.Content.ReadFromJsonAsync<Claim>(ct))!;
        log.LogInformation("{Worker} running {Key}", workerId, claim.TaskKey);

        using var stop = CancellationTokenSource.CreateLinkedTokenSource(ct);
        var heartbeat = HeartbeatAsync(claim, stop);
        string? error = null;
        try
        {
            await Task.Delay(config.GetValue("WorkMs", 20000), stop.Token);
            if (claim.TaskKey.StartsWith("fail")) throw new Exception("Simulated failure");
        }
        catch (Exception ex) when (!stop.IsCancellationRequested)
        {
            error = ex.Message;
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested)
{
    log.LogWarning("{Key} stopped: cancelled or lease lost", claim.TaskKey);
    return;
}
        finally
        {
            stop.Cancel();
            await heartbeat;
        }

        var action = error is null ? "complete" : "fail";
        var report = await api.PostAsJsonAsync(
            $"/internal/v1/tasks/{claim.Id}/{action}", new { claim.LeaseToken, error }, ct);
        if (report.StatusCode != HttpStatusCode.Conflict) report.EnsureSuccessStatusCode();
        log.LogInformation("{Worker} {Key}: {Action} ({Code})",
            workerId, claim.TaskKey, action, (int)report.StatusCode);
    }

    private async Task HeartbeatAsync(Claim claim, CancellationTokenSource stop)
    {
        while (!stop.IsCancellationRequested)
        {
            try
            {
                await Task.Delay(5000, stop.Token);
                var res = await api.PostAsJsonAsync($"/internal/v1/tasks/{claim.Id}/heartbeat",
                    new { claim.LeaseToken }, stop.Token);
                if (res.StatusCode == HttpStatusCode.Conflict) stop.Cancel();   // lease lost
            }
            catch (OperationCanceledException) when (stop.IsCancellationRequested) { }
            catch (Exception ex) { log.LogWarning("Heartbeat failed: {Message}", ex.Message); }
        }
    }
}