namespace Relay.Domain;

using S = TaskRunStatus;

public static class TaskStateMachine
{
    public static bool CanMove(S from, S to) => from switch
    {
        S.Pending   => to is S.Ready or S.Blocked or S.Cancelled,
        S.Ready     => to is S.Running or S.Cancelled,
        S.Running   => to is S.Succeeded or S.Failed or S.RetryWait or S.Ready or S.Cancelled,
        S.RetryWait => to is S.Ready or S.Cancelled,
        S.Failed    => to is S.Ready,   // manual retry
        _           => false            // Succeeded, Blocked, Cancelled are final
    };

    public static void MoveTo(this TaskRun task, S next)
    {
        if (!CanMove(task.Status, next))
            throw new InvalidOperationException($"{task.TaskKey}: {task.Status} -> {next} not allowed");
        task.Status = next;
    }
}