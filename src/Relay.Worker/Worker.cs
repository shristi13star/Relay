using System.Net;
using System.Net.Http.Json;
using System.Text;
using RabbitMQ.Client;
using RabbitMQ.Client.Events;

namespace Relay.Worker;

public record Claim(Guid Id, string TaskKey, Guid LeaseToken);

public class Worker(ILogger<Worker> log) : BackgroundService
{
    private readonly HttpClient api = new() { BaseAddress = new Uri("http://localhost:5080") };
    private readonly string workerId = $"worker-{Environment.ProcessId}";

    protected override async Task ExecuteAsync(CancellationToken ct)
    {
        var factory = new ConnectionFactory { HostName = "localhost" };
        await using var connection = await factory.CreateConnectionAsync(ct);
        await using var channel = await connection.CreateChannelAsync(cancellationToken: ct);
        await channel.QueueDeclareAsync("tasks", durable: true,
            exclusive: false, autoDelete: false, cancellationToken: ct);
        await channel.BasicQosAsync(0, 1, false, ct);   // one message at a time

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
        if (res.StatusCode == HttpStatusCode.NoContent) return;   // already taken

        var claim = (await res.Content.ReadFromJsonAsync<Claim>(ct))!;
        log.LogInformation("{Worker} running {Key}", workerId, claim.TaskKey);
        await Task.Delay(5000, ct);   // dummy work

        var done = await api.PostAsJsonAsync(
            $"/internal/v1/tasks/{claim.Id}/complete", new { claim.LeaseToken }, ct);
        done.EnsureSuccessStatusCode();
        log.LogInformation("{Worker} finished {Key}", workerId, claim.TaskKey);
    }
}