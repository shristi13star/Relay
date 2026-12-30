using Microsoft.EntityFrameworkCore;
using Relay.Domain;

namespace Relay.Infrastructure;

public class RelayDbContext(DbContextOptions<RelayDbContext> options) : DbContext(options)
{
    public DbSet<WorkflowVersion> WorkflowVersions => Set<WorkflowVersion>();
    public DbSet<WorkflowRun> WorkflowRuns => Set<WorkflowRun>();
    public DbSet<TaskRun> TaskRuns => Set<TaskRun>();
    public DbSet<TaskAttempt> TaskAttempts => Set<TaskAttempt>();

    public DbSet<OutboxEvent> OutboxEvents => Set<OutboxEvent>();
    protected override void OnModelCreating(ModelBuilder b)
    {
        b.Entity<OutboxEvent>().HasIndex(x => new { x.PublishedAt, x.CreatedAt });
        b.Entity<WorkflowVersion>(e =>
        {
            e.HasIndex(x => new { x.OwnerId, x.Name, x.Version }).IsUnique();
            e.Property(x => x.DefinitionJson).HasColumnType("jsonb");
        });
        b.Entity<TaskRun>().Property<uint>("RowVersion").IsRowVersion();
        b.Entity<WorkflowRun>().Property<uint>("RowVersion").IsRowVersion();
        b.Entity<WorkflowRun>(e =>
        {
            e.Property(x => x.Status).HasConversion<string>();
            e.HasOne<WorkflowVersion>().WithMany().HasForeignKey(x => x.WorkflowVersionId);
        });
        b.Entity<TaskRun>(e =>
        {
            e.Property(x => x.Status).HasConversion<string>();
            e.HasIndex(x => new { x.WorkflowRunId, x.TaskKey }).IsUnique();
            e.HasIndex(x => new { x.Status, x.AvailableAt });
            e.HasIndex(x => new { x.WorkerId, x.LeaseExpiresAt });
            e.HasOne<WorkflowRun>().WithMany().HasForeignKey(x => x.WorkflowRunId);
        });
        b.Entity<TaskAttempt>(e =>
        {
            e.HasIndex(x => new { x.TaskRunId, x.AttemptNumber }).IsUnique();
            e.HasOne<TaskRun>().WithMany().HasForeignKey(x => x.TaskRunId);
        });
    }
}