---
name: token-minimizer
description: Minimize LLM input and output token consumption during .NET / Jellyfin development using compact CLI tools, bounded file reads, surgical searches, and quiet builds/tests. WHEN: building, testing, inspecting .NET/NuGet types, exploring codebase or markdown plans, or optimizing token usage.
---

# Token Minimizer Skill

Follow these workflows and rules strictly to minimize context bloat and output token usage.

## 1. Use Workspace Token-Saving CLI Tools (`tools/`)

Prefer the repository's compact helpers over raw verbose commands or temporary test files:

1. **Quiet Build, Test & Package Install (`tools/dotnet-quiet`)**
   - `tools/dotnet-quiet build` — Returns `BUILD OK` (1 line) or compiler errors only (no NuGet/MSBuild chatter).
   - `tools/dotnet-quiet test [csproj] [filter]` — Returns `TEST OK` (1 line) or failed assertions/stack lines only.
   - `tools/dotnet-quiet add <csproj> <package> [version]` — Returns 1-line package confirmation.
   - **Never** run `dotnet test --logger "console;verbosity=detailed"` or raw `dotnet add package` unless diagnosing a runner failure that `tools/dotnet-quiet` does not show.

2. **Instant .NET / Jellyfin Assembly Inspection (`tools/asm-inspect`)**
   - `tools/asm-inspect search <Keyword>` — Lists matching public types across `Jellyfin.*` / `MediaBrowser.*` DLLs.
   - `tools/asm-inspect type <TypeName> [memberFilter]` — Prints exact enum values, constructors, properties, events, and method signatures (including inherited members when `memberFilter` is supplied).
   - **Never** create temporary xUnit reflection test files (`*InspectionTests.cs`), rebuild the test project, and delete them just to inspect NuGet types or APIs.

3. **Codebase & Markdown Structure Map (`tools/code-map`)**
   - `tools/code-map` — Lists all C# files in `src/` and `tests/` (excluding `bin/` and `obj/`) with line counts and declared types + line numbers.
   - `tools/code-map <path/to/File.cs>` — Prints compact public/protected signatures and line numbers so you can read only the exact `view_range` needed.
   - `tools/code-map --find <Symbol>` — Finds type/member declarations with `file:line`.
   - `tools/code-map --md PLAN.md` — Prints heading hierarchy with exact `Lstart-end` line ranges so you never re-read an entire large Markdown document.

## 2. File Reading & Search Discipline

- **Exclude build artifacts:** Never run unscoped `glob "**/*"` at the repo root (it dumps hundreds of `bin/` and `obj/` DLL paths). Always scope `glob` and `grep` to `src/` or `tests/` or filter with `glob: "*.cs"`.
- **Bounded reads (`view_range`):** Check line ranges first with `tools/code-map <file>` or `grep -n`, then call `view` with a narrow `view_range` (e.g., 30–80 lines) instead of reading whole large files repeatedly.
- **No redundant post-edit full reads:** Trust `edit` tool confirmation; do not `view` an entire 250-line file after every edit. Verify compilation via `tools/dotnet-quiet build`.

## 3. Tool Call & Response Efficiency

- **Batch parallel calls:** Issue independent `view`, `edit`, `grep`, and `create` calls in a single turn to avoid repeating full conversation context across extra round-trips.
- **Concise responses:** Keep progress updates to 1–2 sentences and final summaries focused on concrete changes and verification status.
