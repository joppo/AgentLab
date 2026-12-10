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

                "SearchCode" => SearchCode(args),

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

    private string SearchCode(JsonElement args)
    {
        if (args.ValueKind != JsonValueKind.Object)
            throw new ArgumentException("SearchCode arguments must be an object.");

        var properties = args.EnumerateObject().Select(property => property.Name).ToArray();
        if (properties.Length != 2 || !properties.Contains("query") || !properties.Contains("page"))
            throw new ArgumentException("SearchCode requires exactly query and page.");

        var queryElement = args.GetProperty("query");
        if (queryElement.ValueKind != JsonValueKind.String)
            throw new ArgumentException("query must be a string.");
        var query = queryElement.GetString()!;
        if (string.IsNullOrWhiteSpace(query) || query.Length > 200)
            throw new ArgumentException("query must contain non-whitespace text and be at most 200 characters.");

        var pageElement = args.GetProperty("page");
        if (pageElement.ValueKind != JsonValueKind.Number || !pageElement.TryGetInt32(out var page)
            || page < 1 || page > 100)
            throw new ArgumentException("page must be an integer between 1 and 100.");

        const int pageSize = 20;
        var skip = (page - 1) * pageSize;
        var matches = new List<object>(pageSize);
        var hasMore = false;

        // Rescan in allowlist/line order on each call; files must remain unchanged
        // between pages. Stop at one extra match, without computing a total.
        foreach (var fileName in _allowedFiles)
        {
            var path = GetAllowedFilePath(fileName);
            using var reader = File.OpenText(path);
            var lineNumber = 0;
            while (reader.ReadLine() is { } line)
            {
                lineNumber++;
                if (!line.Contains(query, StringComparison.OrdinalIgnoreCase))
                    continue;
                if (skip > 0)
                {
                    skip--;
                    continue;
                }
                if (matches.Count == pageSize)
                {
                    hasMore = true;
                    break;
                }
                matches.Add(new
                {
                    fileName,
                    lineNumber,
                    text = line.Length > 500 ? line[..500] : line,
                    textTruncated = line.Length > 500
                });
            }
            if (hasMore)
                break;
        }

        return JsonSerializer.Serialize(new
        {
            query,
            page,
            pageSize,
            returnedMatches = matches.Count,
            hasMore,
            nextPage = hasMore && page < 100 ? (int?)(page + 1) : null,
            matches
        });
    }

    private string ReadFile(string fileName) => File.ReadAllText(GetAllowedFilePath(fileName));

    private string GetAllowedFilePath(string fileName)
    {
        if (!_allowedFiles.Contains(fileName))
            throw new UnauthorizedAccessException(
                "File is not allowed.");

        // Reject linked workspace directories as well as linked files.
        for (var directory = new DirectoryInfo(_workspace); directory is not null; directory = directory.Parent)
        {
            if (directory.Attributes.HasFlag(FileAttributes.ReparsePoint))
                throw new UnauthorizedAccessException("Symbolic links are not allowed.");
        }

        var path = Path.Combine(_workspace, fileName);

        if (File.GetAttributes(path)
            .HasFlag(FileAttributes.ReparsePoint))
        {
            throw new UnauthorizedAccessException(
                "Symbolic links are not allowed.");
        }

        return path;
    }
}
