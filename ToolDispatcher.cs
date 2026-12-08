using System.Text.Json;

public class ToolDispatcher
{
    private readonly string _workspace;
    private readonly ToolRegistry _registry;
    private readonly ToolExecutionPolicy _policy;

    private readonly string[] _allowedFiles =
    [
        "README.md",
        "requirements.txt",
        "architecture.md"
    ];

    public ToolDispatcher(string workspace, ToolRegistry registry, ToolExecutionPolicy policy)
    {
        _workspace = Path.GetFullPath(workspace);
        _registry = registry;
        _policy = policy;
    }

    public string Execute(string name, string arguments, AgentExecutionContext context)
    {
        Console.WriteLine($"[TOOL] {name}({arguments})");

        var metadata = _registry.GetMetadata(name);
        var decision = metadata is null
            ? new ToolExecutionDecision(false, $"Unknown tool '{name}'.")
            : _policy.Evaluate(metadata, context);

        Console.WriteLine(
            $"[POLICY] Session={context.SessionId} Tool={name} " +
            $"Permitted={decision.Permitted} Reason={decision.Reason ?? "Allowed"}");

        if (!decision.Permitted)
            return $"Error: Tool '{name}' rejected: {decision.Reason}";

        try
        {
            using var document = JsonDocument.Parse(arguments);
            var args = document.RootElement;

            return name switch
            {
                "ListFiles" => JsonSerializer.Serialize(ListFiles()),

                "ReadFile" => ReadFile(
                    args.GetProperty("fileName").GetString()!
                ),

                _ => $"Error: Unknown tool '{name}'"
            };
        }
        catch (Exception ex)
        {
            return $"Tool execution failed: {ex.Message}";
        }
    }

    private string[] ListFiles()
    {
        return _allowedFiles
            .Where(name => File.Exists(
                Path.Combine(_workspace, name)))
            .ToArray();
    }

    private string ReadFile(string fileName)
    {
        if (!_allowedFiles.Contains(fileName))
            throw new UnauthorizedAccessException(
                "File is not allowed.");

        var path = Path.Combine(_workspace, fileName);

        if (File.GetAttributes(path)
            .HasFlag(FileAttributes.ReparsePoint))
        {
            throw new UnauthorizedAccessException(
                "Symbolic links are not allowed.");
        }

        return File.ReadAllText(path);
    }
}
