# Workspace Token Efficiency Instructions

To keep context small and minimize token consumption in this repository:

1. **Builds, Tests & Packages:** Use `tools/dotnet-quiet build`, `tools/dotnet-quiet test [proj] [filter]`, and `tools/dotnet-quiet add <proj> <pkg> [ver]` instead of verbose `dotnet` commands.
2. **Jellyfin / NuGet API Lookup:** Use `tools/asm-inspect search <Pattern>` and `tools/asm-inspect type <TypeName> [memberFilter]` to inspect types, enums, constructors, and methods. Never create temporary reflection xUnit test files.
3. **Code & Plan Navigation:** Use `tools/code-map`, `tools/code-map <file.cs>`, `tools/code-map --find <Symbol>`, and `tools/code-map --md PLAN.md` to get exact line ranges before calling `view` with `view_range`.
4. **Search Scoping:** Always scope `glob` and `grep` to `src/` or `tests/` (or `glob: "*.cs"`) to avoid scanning `bin/` and `obj/`.
5. **Parallelism:** Batch independent reads/edits into a single turn and avoid full-file re-reads after `edit`.
