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

        VerifySearch(registry, policy, context);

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

    private static void VerifySearch(
        ToolRegistry registry, ToolExecutionPolicy policy, AgentExecutionContext context)
    {
        Check(registry.GetMetadata("SearchCode") ==
            new ToolMetadata("SearchCode", true, true, false, "files.read", TimeSpan.FromSeconds(5)),
            "SearchCode metadata matches the execution policy contract");

        var workspace = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString());
        Directory.CreateDirectory(workspace);
        try
        {
            var dispatcher = new ToolDispatcher(workspace, registry, policy);
            Write("README.md", "Heading\nLiteral [a.*] AUTHentication\n");
            Write("requirements.txt", "Requirement\nauthentication required\n");
            Write("architecture.md", "Design\n\nAUTHENTICATION missing\n");
            Write("outside.txt", "outside-only authentication");

            var literal = Search("[a.*]");
            Check(literal.GetProperty("returnedMatches").GetInt32() == 1 &&
                literal.GetProperty("matches")[0].GetProperty("text").GetString() == "Literal [a.*] AUTHentication",
                "Search is literal, not a regular expression");
            var found = Search("authentication");
            Check(Locations(found).SequenceEqual(new[] { "README.md:2", "requirements.txt:2", "architecture.md:3" }),
                "Case-insensitive matches have correct filenames, line numbers and allowlist order");
            Check(found.GetProperty("query").GetString() == "authentication" &&
                found.GetProperty("page").GetInt32() == 1 &&
                found.GetProperty("pageSize").GetInt32() == 20,
                "Search response includes query and pagination metadata");
            Check(!found.GetProperty("hasMore").GetBoolean() &&
                found.GetProperty("nextPage").ValueKind == JsonValueKind.Null,
                "Last page has no continuation");
            foreach (var query in new[] { "absent", "outside-only" })
            {
                var empty = Search(query);
                Check(empty.GetProperty("returnedMatches").GetInt32() == 0 &&
                    !empty.GetProperty("hasMore").GetBoolean() &&
                    empty.GetProperty("nextPage").ValueKind == JsonValueKind.Null,
                    $"No results for {query}; files outside allowlist are excluded");
            }

            foreach (var query in new[] { "", " \t\n", new string('x', 201) })
                Reject(JsonSerializer.Serialize(new { query, page = 1 }));
            foreach (var page in new[] { int.MinValue, -1, 0, 101, int.MaxValue })
                Reject(JsonSerializer.Serialize(new { query = "authentication", page }));
            foreach (var arguments in new[]
            {
                "{}", "[]", "null", "invalid JSON",
                """{"query":"x"}""", """{"page":1}""",
                """{"query":null,"page":1}""", """{"query":42,"page":1}""",
                """{"query":[],"page":1}""", """{"query":{},"page":1}""",
                """{"query":true,"page":1}""", """{"query":"x","page":"1"}""",
                """{"query":"x","page":null}""", """{"query":"x","page":1.5}""",
                """{"query":"x","page":true}""", """{"query":"x","page":[]}""",
                """{"query":"x","page":2147483648}""",
                """{"query":"x","page":1,"extra":false}""",
                """{"query":"x","query":"y","page":1}""",
                """{"query":"x","page":1,"page":2}"""
            })
                Reject(arguments);
            Check(dispatcher.Execute("SearchCode", "invalid JSON",
                    new AgentExecutionContext("no-read", true, []))
                    .Contains("Missing required permission 'files.read'"),
                "SearchCode permission rejection precedes argument parsing");

            Write("README.md", string.Join('\n', Enumerable.Range(1, 13).Select(i => $"hit {i}")));
            Write("requirements.txt", string.Join('\n', Enumerable.Range(1, 13).Select(i => $"hit {i}")));
            Write("architecture.md", string.Join('\n', Enumerable.Range(1, 19).Select(i => $"hit {i}")));
            var all = new List<string>();
            for (var page = 1; page <= 3; page++)
            {
                var result = Search("hit", page);
                var count = page < 3 ? 20 : 5;
                Check(result.GetProperty("returnedMatches").GetInt32() == count &&
                    result.GetProperty("matches").GetArrayLength() == count &&
                    result.GetProperty("hasMore").GetBoolean() == (page < 3) &&
                    (page < 3 ? result.GetProperty("nextPage").GetInt32() == page + 1
                        : result.GetProperty("nextPage").ValueKind == JsonValueKind.Null),
                    $"Page {page} enforces page size and correct continuation");
                all.AddRange(Locations(result));
            }
            var expected = new[] { ("README.md", 13), ("requirements.txt", 13), ("architecture.md", 19) }
                .SelectMany(file => Enumerable.Range(1, file.Item2).Select(line => $"{file.Item1}:{line}"));
            Check(all.SequenceEqual(expected), "Successive pages have no duplicate or missing results");
            Check(Search("hit", 4).GetProperty("returnedMatches").GetInt32() == 0,
                "Page beyond results is empty");

            Write("README.md", string.Join('\n', Enumerable.Repeat("boundary", 2001)));
            var capped = Search("boundary", 100);
            Check(capped.GetProperty("returnedMatches").GetInt32() == 20 &&
                capped.GetProperty("hasMore").GetBoolean() &&
                capped.GetProperty("nextPage").ValueKind == JsonValueKind.Null,
                "Page 100 reports more results but requires query refinement");
            Write("README.md", string.Join('\n', Enumerable.Repeat("boundary", 20)));
            var exact = Search("boundary");
            Check(exact.GetProperty("returnedMatches").GetInt32() == 20 &&
                !exact.GetProperty("hasMore").GetBoolean() &&
                exact.GetProperty("nextPage").ValueKind == JsonValueKind.Null,
                "Exactly a full page does not imply more results");

            Write("README.md", new string('x', 500) + "needle\n" + new string('x', 500));
            var truncated = Search("needle").GetProperty("matches")[0];
            Check(truncated.GetProperty("text").GetString() == new string('x', 500) &&
                truncated.GetProperty("textTruncated").GetBoolean(),
                "Search checks full lines and explicitly marks text truncated to 500 characters");
            var boundary = Search(new string('x', 200));
            Check(boundary.GetProperty("returnedMatches").GetInt32() == 2 &&
                !boundary.GetProperty("matches")[1].GetProperty("textTruncated").GetBoolean(),
                "200-character queries are accepted and 500-character lines are not truncated");

            var linkedWorkspace = Path.Combine(workspace, "linked-workspace");
            Directory.CreateSymbolicLink(linkedWorkspace, workspace);
            try
            {
                var linkedDispatcher = new ToolDispatcher(linkedWorkspace, registry, policy);
                Check(linkedDispatcher.Execute("SearchCode", """{"query":"x","page":1}""", context)
                    .Contains("Symbolic links are not allowed"), "Linked workspace directories are rejected");
            }
            finally
            {
                Directory.Delete(linkedWorkspace);
            }

            File.Delete(Path.Combine(workspace, "README.md"));
            File.CreateSymbolicLink(Path.Combine(workspace, "README.md"), Path.Combine(workspace, "outside.txt"));
            Check(dispatcher.Execute("SearchCode", """{"query":"authentication","page":1}""", context)
                .Contains("Symbolic links are not allowed"), "SearchCode rejects symbolic links");
            File.Delete(Path.Combine(workspace, "README.md"));
            Reject("""{"query":"authentication","page":1}""");
            Write("README.md", "authentication");
            File.Delete(Path.Combine(workspace, "architecture.md"));
            Directory.CreateDirectory(Path.Combine(workspace, "architecture.md"));
            Reject("""{"query":"authentication","page":1}""");
            Check(true, "Missing and inaccessible files surface errors instead of partial success");

            void Write(string name, string content) => File.WriteAllText(Path.Combine(workspace, name), content);
            JsonElement Search(string query, int page = 1)
            {
                using var result = JsonDocument.Parse(dispatcher.Execute("SearchCode",
                    JsonSerializer.Serialize(new { query, page }), context));
                return result.RootElement.Clone();
            }
            void Reject(string arguments) => Check(
                dispatcher.Execute("SearchCode", arguments, context).StartsWith("Tool execution failed:"),
                "Invalid arguments or file access errors are rejected");
            static IEnumerable<string> Locations(JsonElement result) =>
                result.GetProperty("matches").EnumerateArray().Select(match =>
                    $"{match.GetProperty("fileName").GetString()}:{match.GetProperty("lineNumber").GetInt32()}");
        }
        finally
        {
            Directory.Delete(workspace, recursive: true);
        }
    }

    private static void Check(bool condition, string description)
    {
        if (!condition)
            throw new Exception($"Verification failed: {description}");
        Console.WriteLine($"[PASS] {description}");
    }
}
