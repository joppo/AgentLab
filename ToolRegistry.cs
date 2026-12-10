public class ToolRegistry
{
    private readonly Dictionary<string, ToolMetadata> _tools;

    public ToolRegistry()
        : this([
            new("ListFiles", true, true, false, "files.read", TimeSpan.FromSeconds(5)),
            new("ReadFile", true, true, false, "files.read", TimeSpan.FromSeconds(5)),
            new("SearchCode", true, true, false, "files.read", TimeSpan.FromSeconds(5))
        ])
    {
    }

    // Harness-owned registrations; also supports metadata used in offline checks.
    public ToolRegistry(IEnumerable<ToolMetadata> tools)
    {
        _tools = tools.ToDictionary(tool => tool.Name, StringComparer.Ordinal);
    }

    public ToolMetadata? GetMetadata(string name) =>
        _tools.TryGetValue(name, out var metadata) ? metadata : null;
}
