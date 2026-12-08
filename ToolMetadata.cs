// Harness-only information; never included in the model's tool definitions.
public record ToolMetadata(
    string Name,
    bool ReadOnly,
    bool SupportsConcurrency,
    bool RequiresApproval,
    string? RequiredPermission,
    TimeSpan Timeout);
