public record ToolExecutionDecision(bool Permitted, string? Reason);

public class ToolExecutionPolicy
{
    public ToolExecutionDecision Evaluate(ToolMetadata tool, AgentExecutionContext context)
    {
        if (context.ReadOnlyMode && !tool.ReadOnly)
            return new(false, "Write operations are not permitted in read-only mode.");

        if (tool.RequiredPermission is not null &&
            !context.HasPermission(tool.RequiredPermission))
            return new(false, $"Missing required permission '{tool.RequiredPermission}'.");

        if (tool.RequiresApproval)
            return new(false, "Human approval is required but is not implemented.");

        return new(true, null);
    }
}
