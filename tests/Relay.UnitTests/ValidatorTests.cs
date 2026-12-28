using Relay.Application;

public class ValidatorTests
{
    [Fact]
    public void Rejects_cycle()
    {
        var def = new WorkflowDefinition("x",
            [new("a", "echo", ["b"]), new("b", "echo", ["a"])]);

        Assert.Equal("Workflow has a cycle", WorkflowValidator.Validate(def));
    }

        [Fact]
    public void Rejects_duplicate_key()
    {
        // two tasks, both called "a"
        var def = new WorkflowDefinition("x",
            [new("a", "echo", null), new("a", "echo", null)]);

        Assert.Equal("Duplicate task key", WorkflowValidator.Validate(def));
    }
        [Fact]
    public void ______()          // 1. new test name
    {
        var def = new WorkflowDefinition("x",
            [new("a", "echo", ["zzz"])]);            // 2. ONE task that depends on "zzz"

        Assert.Equal("Unknown dependency", WorkflowValidator.Validate(def));   // 3. expected message
    }
}