using System.Text;
using RabbitMQ.Client;

public class TaskPublisher(IConfiguration config) : IAsyncDisposable
{
    private IConnection? connection;
    private IChannel? channel;

    public async Task PublishAsync(Guid taskId, CancellationToken ct)
    {
        if (channel is null)
        {
            var factory = new ConnectionFactory { HostName = config["Rabbit:Host"] ?? "localhost" };
            connection = await factory.CreateConnectionAsync(ct);
            channel = await connection.CreateChannelAsync(
    new CreateChannelOptions(true, true), cancellationToken: ct);
            await channel.QueueDeclareAsync("tasks", durable: true,
                exclusive: false, autoDelete: false, cancellationToken: ct);
        }

        await channel.BasicPublishAsync(
            exchange: "", routingKey: "tasks", mandatory: false,
            basicProperties: new BasicProperties { Persistent = true },
            body: Encoding.UTF8.GetBytes(taskId.ToString()),
            cancellationToken: ct);
    }

    public async ValueTask DisposeAsync()
    {
        if (channel is not null) await channel.DisposeAsync();
        if (connection is not null) await connection.DisposeAsync();
    }
}