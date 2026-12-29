using Microsoft.EntityFrameworkCore;
using Relay.Infrastructure;

public class OutboxPublisherService(IServiceScopeFactory scopes, TaskPublisher publisher,
    ILogger<OutboxPublisherService> log) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken ct)
    {
        while (!ct.IsCancellationRequested)
        {
            try
            {
                using var scope = scopes.CreateScope();
                var db = scope.ServiceProvider.GetRequiredService<RelayDbContext>();

                var pending = await db.OutboxEvents
                    .Where(e => e.PublishedAt == null)
                    .OrderBy(e => e.CreatedAt).Take(50).ToListAsync(ct);

                foreach (var e in pending)
                {
                    await publisher.PublishAsync(e.TaskRunId, ct);
                    e.PublishedAt = DateTime.UtcNow;
                    await db.SaveChangesAsync(ct);
                    log.LogInformation("Published task {Id}", e.TaskRunId);
                }
            }
            catch (Exception ex) when (!ct.IsCancellationRequested)
            {
                log.LogWarning("Publish failed, will retry: {Message}", ex.Message);
            }
            await Task.Delay(1000, ct);
        }
    }
}