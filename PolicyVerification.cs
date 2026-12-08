using System.Text.Json;

// Run with: dotnet run -- --verify-policy (no API key or network required).
public static class PolicyVerification
{
    public static void Run()
    {
        var registry = new ToolRegistry();
        var policy = new ToolExecutionPolicy();
        var context = new AgentExecutionContext("offline-verification", true, ["files.read"]);
        var dispatcher = new ToolDispatcher("./Workspace", registry, policy);
        var read = registry.GetMetadata("ReadFile")
            ?? throw new Exception("ReadFile registration is missing.");

        Check(policy.Evaluate(read, context) == new ToolExecutionDecision(true, null),
            "Registered read-only tool is permitted");
        Check(dispatcher.Execute("Unknown", "invalid JSON", context)
                .Contains("Unknown tool 'Unknown'"),
            "Unknown tool is rejected before argument parsing");

        VerifyRejection(read with { ReadOnly = false }, context, "read-only mode");
        VerifyRejection(read with { RequiredPermission = "missing.permission" },
            context, "Missing required permission");
        VerifyRejection(read with { RequiresApproval = true },
            new AgentExecutionContext("approval-verification", false, ["files.read"]),
            "Human approval is required");

        using var files = JsonDocument.Parse(dispatcher.Execute("ListFiles", "{}", context));
        var names = files.RootElement.EnumerateArray().Select(file => file.GetString()).ToArray();
        Check(names.SequenceEqual(new[] { "README.md", "requirements.txt", "architecture.md" }),
            "The three investigation files are listed");
        foreach (var name in names)
        {
            var result = dispatcher.Execute("ReadFile", JsonSerializer.Serialize(new { fileName = name }), context);
            Check(result == File.ReadAllText(Path.Combine("./Workspace", name!)),
                $"Investigation file {name} is readable");
        }

        Check(dispatcher.Execute("ReadFile", """{"fileName":"../Program.cs"}""", context)
                .Contains("File is not allowed"),
            "Filesystem allowlist still rejects traversal");

        var temporaryWorkspace = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString());
        Directory.CreateDirectory(temporaryWorkspace);
        try
        {
            File.CreateSymbolicLink(Path.Combine(temporaryWorkspace, "README.md"),
                Path.GetFullPath("./Workspace/README.md"));
            var linkDispatcher = new ToolDispatcher(temporaryWorkspace, registry, policy);
            Check(linkDispatcher.Execute("ReadFile", """{"fileName":"README.md"}""", context)
                    .Contains("Symbolic links are not allowed"),
                "Symbolic links are still rejected");
        }
        finally
        {
            Directory.Delete(temporaryWorkspace, recursive: true);
        }

        Console.WriteLine("[VERIFY] All offline checks passed.");

        void VerifyRejection(ToolMetadata metadata, AgentExecutionContext executionContext, string reason)
        {
            var decision = policy.Evaluate(metadata, executionContext);
            Check(!decision.Permitted && decision.Reason!.Contains(reason), reason);
            Check(policy.Evaluate(metadata, executionContext) == decision,
                "Repeated policy evaluation returns the same decision");

            // Override a real tool's metadata to prove rejection precedes dispatch.
            var restrictedDispatcher = new ToolDispatcher("./Workspace",
                new ToolRegistry([metadata]), policy);
            Check(restrictedDispatcher.Execute(metadata.Name, "invalid JSON", executionContext)
                    .Contains(reason),
                "Dispatcher rejects before parsing arguments or executing the tool");
        }
    }

    private static void Check(bool condition, string description)
    {
        if (!condition)
            throw new Exception($"Verification failed: {description}");
        Console.WriteLine($"[PASS] {description}");
    }
}
