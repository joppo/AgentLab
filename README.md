# AgentLab

An educational .NET 10 agent harness with policy-controlled `ListFiles`, `ReadFile`,
and `SearchCode` tools. Run commands from the repository directory.

```sh
dotnet build
dotnet run -- --verify-policy
```

Offline verification uses temporary fixtures and requires neither an API key nor
model requests. It leaves the three investigation files unchanged.

Live runs require `OPENAI_API_KEY` and `OPENAI_MODEL`:

```sh
dotnet run                               # Original three-file investigation
dotnet run -- --investigate-authentication
```

The second command asks the agent to locate authentication evidence with
`SearchCode`, read additional context when necessary, and report requirements
inconsistencies with filenames and line numbers. Both use the existing loop,
cancellation, iteration limit, and token budget.

`SearchCode` accepts exactly `query` (nonblank, at most 200 characters) and `page`
(an integer from 1 to 100). It searches literal substrings with
`StringComparison.OrdinalIgnoreCase`, in allowlist order and then line order.
Each matching line is one result, even if the query occurs multiple times.
It skips earlier pages, retains at most 20 results, and stops after one additional
match establishes `hasMore`. It does not compute a total. Returned text contains
at most the first 500 characters, with `textTruncated` indicating shortening;
the matching substring may occur beyond that excerpt.

`nextPage` is the next page when accessible, otherwise null. At page 100,
`hasMore: true` with `nextPage: null` means the query must be refined. Pagination
assumes unchanged files between calls; there is no snapshot isolation or index,
and each page rescans from the beginning.

All calls pass through the existing execution policy. Search requires
`files.read`, is read-only, and needs no approval. Its five-second timeout and
concurrency support remain declarative. Search and ReadFile share allowlist and
symbolic-link checks, including workspace directory ancestors. Encountered file
access errors are returned through the existing dispatcher error handling.
Search does not inspect files beyond the extra match needed for pagination.

This simple harness assumes a trusted, stable workspace during execution: path
validation and file opening are separate operations, so concurrent filesystem
replacement is not prevented. Reading is line-by-line, but a single very long
line is still allocated in full; truncation bounds output, not input line size.
