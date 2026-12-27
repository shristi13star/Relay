namespace Relay.Domain;

public enum TaskRunStatus
{
    Pending, Ready, Running, RetryWait,
    Succeeded, Failed, Blocked, Cancelled
}