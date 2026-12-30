namespace Relay.Domain;

public enum RunStatus { Running, Succeeded, Failed, Cancelled }

public class WorkflowVersion
{
    public Guid Id { get; set; }
    public required string Name { get; set; }
    public int Version { get; set; }
    public required string DefinitionJson { get; set; }
    public string OwnerId { get; set; } = "";
}

public class WorkflowRun
{
    public Guid Id { get; set; }
    public Guid WorkflowVersionId { get; set; }
    public RunStatus Status { get; set; }
    public DateTime StartedAt { get; set; }
    public DateTime? FinishedAt { get; set; }
}

public class TaskRun
{
    public Guid Id { get; set; }
    public Guid WorkflowRunId { get; set; }
    public required string TaskKey { get; set; }
    public TaskRunStatus Status { get; set; }
    public DateTime? AvailableAt { get; set; }
    public string? WorkerId { get; set; }
    public Guid? LeaseToken { get; set; }
    public DateTime? LeaseExpiresAt { get; set; }
    public int AttemptCount { get; set; }
}

public class TaskAttempt
{
    public Guid Id { get; set; }
    public Guid TaskRunId { get; set; }
    public int AttemptNumber { get; set; }
    public DateTime StartedAt { get; set; }
    public DateTime? FinishedAt { get; set; }
    public string? Error { get; set; }
}
public class OutboxEvent
{
    public Guid Id { get; set; }
    public Guid TaskRunId { get; set; }
    public DateTime CreatedAt { get; set; }
    public DateTime? PublishedAt { get; set; }   // null = not sent yet
}