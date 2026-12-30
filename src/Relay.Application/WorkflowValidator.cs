namespace Relay.Application;

public record TaskSpec(string Key, string Type, List<string>? DependsOn);
public record WorkflowDefinition(string Name, List<TaskSpec>? Tasks);

public static class WorkflowValidator
{
    public static string? Validate(WorkflowDefinition def)
    {
        var tasks = def.Tasks ?? [];
        if (string.IsNullOrWhiteSpace(def.Name)) return "Name is required";
        if (tasks.Count == 0) return "Add at least one task";
        if (def.Name.Length > 100) return "Name is too long";
        if (tasks.Count > 100) return "At most 100 tasks";
        if (tasks.Any(t => t is null || string.IsNullOrWhiteSpace(t.Key) || string.IsNullOrWhiteSpace(t.Type)))
            return "Every task needs a key and a type";

        var keys = tasks.Select(t => t.Key).ToHashSet();
        if (keys.Count != tasks.Count) return "Duplicate task key";

        // task -> the tasks it is still waiting for
        var waiting = tasks.ToDictionary(t => t.Key, t => (t.DependsOn ?? []).ToHashSet());
        if (waiting.Values.Any(d => !d.IsSubsetOf(keys))) return "Unknown dependency";

        // Kahn's algorithm: keep finishing tasks that wait for nothing
        var ready = new Queue<string>(waiting.Where(x => x.Value.Count == 0).Select(x => x.Key));
        var done = 0;
        while (ready.TryDequeue(out var key))
        {
            done++;
            foreach (var (other, deps) in waiting)
                if (deps.Remove(key) && deps.Count == 0) ready.Enqueue(other);
        }
        return done == tasks.Count ? null : "Workflow has a cycle";
    }
}