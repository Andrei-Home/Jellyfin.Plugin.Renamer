# Jellyfin Library Renamer Plugin

A metadata-driven media file, parent folder, and sidecar renaming plugin for **Jellyfin Server (.NET 10)** with interactive dry-run diffing, playback & torrent hardlink protection, and an embedded SQLite rollback journal.

---

## Features

- **Configurable Naming Templates** — Standardize Movies, TV Series, Seasons, Episodes, multi-part movies (`cd1`, `part1`, `disc1`), and multi-episode files (`S01E01-E02`) using metadata and media-stream tokens.
- **Coordinated Sidecar & Folder Restructuring** — Automatically moves and renames matching subtitles (`.srt`, `.ass`, `.vtt`, `.sub`, `.idx`), metadata (`.nfo`, `.xml`), and artwork (`-thumb.jpg`, `-poster.jpg`, `-fanart.jpg`, `.tbn`), then safely prunes empty leftover directories within the library root.
- **Opt-In Granular Library Scoping** — Select strictly which Jellyfin libraries are enabled, configure subfolder exclusions (e.g. `_incoming`, `extras`), set per-library template overrides, or lock individual libraries to **Dry-Run Only** mode.
- **Interactive Preview / Dry-Run Diff** — Simulate planned `Source -> Target` moves across enabled libraries in the Jellyfin Dashboard with safety status badges before touching disk.
- **Small Folder Cleanup** — Manually scan one library for subfolders below a configurable size (recursive size in MB), review candidates in dry-run mode (enabled by default), or confirm permanent deletion. Library root folders are always protected.
- **Built-In Safety Guardrails**:
  - **Active Playback Guard** — Skips files currently being streamed or transcoded by active Jellyfin sessions.
  - **Metadata Match Verification** — Optionally skips unmatched media lacking external provider IDs (`IMDb`, `TMDb`, or `TVDb`) so raw release filenames aren't cemented prematurely.
  - **Hardlink & Torrent Seeding Protection** — Detects OS link counts (`nlink > 1`) with configurable policies (`WarnAndSkip`, `Skip`, or `RenameInPlace` with cross-volume move blocking).
  - **Duplicate Year Prevention** — Prevents repeated year tags (e.g. `Pirates 2 (2008) (2008).mkv`) when item or series titles already contain the release year.
  - **Cross-Platform Path Sanitization & Collision Detection** — Enforces UTF-8 255-byte component limits, 260-char path budgets, OS-reserved filename handling, permission pre-checks, and case-insensitive collision checks.
- **ACID SQLite Transaction Journal & One-Click Undo** — Every physical move is logged to `renamer-journal.db`, allowing completed batches to be rolled back in reverse order while syncing item paths in Jellyfin to preserve watch state and favorites.
- **Scheduled & Real-Time Automation** — Run manually from the Dashboard, periodically via Jellyfin's Scheduled Tasks (`Rename Media Library`), or automatically on media ingestion with a configurable debounce window.

---

## Installation

### Option 1: Jellyfin Plugin Repository (Recommended)

1. In Jellyfin, open **Dashboard → Plugins → Repositories**.
2. Click **+** to add a new repository:
   - **Repository Name:** `Jellyfin Library Renamer`
   - **Repository URL:**
     ```text
     https://raw.githubusercontent.com/Andrei-Home/Jellyfin.Plugin.Renamer/main/manifest.json
     ```
3. Go to **Catalog**, locate **Library Renamer** under *General*, and install the latest version.
4. Restart Jellyfin Server when prompted.

### Option 2: Manual Release Archive

1. Download `jellyfin-plugin-renamer_<version>.zip` from [GitHub Releases](https://github.com/Andrei-Home/Jellyfin.Plugin.Renamer/releases).
2. Extract the archive into a folder named `LibraryRenamer` inside your Jellyfin `plugins` directory (e.g. `/var/lib/jellyfin/plugins/LibraryRenamer`).
3. Restart Jellyfin Server.

---

## Quick Start

1. Open **Dashboard → Plugins → Library Renamer** (or **Server → Library Renamer** in the sidebar).
2. **Enable Target Libraries** — Check only the libraries you want the renamer to process, and optionally add excluded subfolders or per-library template overrides.
3. **Customize Templates** — Edit file and folder templates with live syntax validation and sample output previews.
4. **Save Configuration** — Persist your library selection, templates, and safety settings.
5. **Preview / Dry-Run Diff** — Click **Preview / Dry-Run Diff** to audit every planned path change and safety badge across enabled libraries.
6. **Execute or Undo** — Click **Run Now (Execute on Disk)** to apply changes, or use **Undo** under *Transaction Journal* to revert any recorded batch.
7. **Clean Small Folders (Optional)** — Select a library and size threshold under *Remove Small Folders*. Review the results with dry run enabled, then disable dry run and confirm to permanently delete selected folders and their contents. Library roots cannot be deleted.

---

## Naming Templates & Tokens

### Default Templates

| Target | Default Template |
| --- | --- |
| **Movie File** | `{Title} ({Year}) [{Resolution}]` |
| **Movie Folder** | `{Title} ({Year})` |
| **Episode File** | `{SeriesName} - S{SeasonNumber:00}E{EpisodeNumber:00} - {EpisodeTitle} [{Resolution}]` |
| **Series Folder** | `{SeriesName} ({Year})` |
| **Season Folder** | `Season {SeasonNumber:00}` |

> Empty bracketed or parenthesized groups (such as `[{Resolution}]` when resolution metadata is unavailable) are automatically removed cleanly.

### Available Tokens

| Category | Tokens |
| --- | --- |
| **Core Metadata** | `{Title}`, `{OriginalTitle}`, `{Year}`, `{CollectionName}` |
| **TV Hierarchy** | `{SeriesName}`, `{SeriesYear}`, `{SeasonNumber}`, `{Season}`, `{EpisodeNumber}`, `{Episode}`, `{EpisodeTitle}` |
| **Multi-Part Media** | `{PartType}`, `{PartNumber}`, `{PartSuffix}` |
| **Media Streams** | `{Resolution}`, `{VideoCodec}`, `{AudioCodec}`, `{AudioChannels}`, `{DynamicRange}` |
| **Provider IDs** | `{ImdbId}`, `{TmdbId}`, `{TvdbId}` |

### Format Modifiers

- **Zero-Padding:** `{SeasonNumber:00}`, `{EpisodeNumber:000}` (also pads multi-episode ranges such as `01-E02` $\rightarrow$ `001-E002`).
- **Case Conversion:** `{Title:upper}`, `{Title:lower}`, `{Title:title}`.

---

## REST API Endpoints

All endpoints require administrator elevation (`RequiresElevation`) and are rooted at `/Plugins/Renamer`:

| Method | Route | Description |
| --- | --- | --- |
| `GET` | `/Plugins/Renamer/Libraries` | Lists discovered Jellyfin libraries and their per-library renamer settings. |
| `POST` | `/Plugins/Renamer/Libraries` | Updates enabled library IDs and per-library configuration overrides. |
| `POST` | `/Plugins/Renamer/ValidateTemplate` | Validates template syntax and renders a sample output string. |
| `POST` | `/Plugins/Renamer/Preview` | Returns actionable planned rename operations across selected/enabled libraries without disk writes. |
| `POST` | `/Plugins/Renamer/Execute` | Executes a rename batch (supports `DryRun` override and `409 Conflict` run-lock protection). |
| `POST` | `/Plugins/Renamer/CleanupFolders` | Scans a selected library for subfolders recursively smaller than the supplied MB threshold; dry-run defaults to true. |
| `GET` | `/Plugins/Renamer/Status` | Returns live progress percentage, active status, and last run summary. |
| `GET` | `/Plugins/Renamer/Journal` | Lists recent SQLite transaction batches (`?limit=50`). |
| `GET` | `/Plugins/Renamer/Journal/{batchId}` | Lists all recorded file moves within a specific batch. |
| `POST` | `/Plugins/Renamer/Undo` | Rolls back all file moves for a given `BatchId` and syncs restored paths with Jellyfin. |
| `POST` | `/Plugins/Renamer/Journal/Prune` | Prunes journal batches older than the retention window. |

---

## Building & Testing from Source

### Prerequisites

- [.NET 10 SDK](https://dotnet.microsoft.com/download/dotnet/10.0)
- Python 3 (used by [`scripts/build-release.sh`](./scripts/build-release.sh) for deterministic zip packaging and manifest updates)

### Build & Run Unit Tests

```bash
dotnet build Jellyfin.Plugin.Renamer.slnx -c Release
dotnet test Jellyfin.Plugin.Renamer.slnx -c Release
```

### Package a Release Bundle

```bash
./scripts/build-release.sh --version 1.2.3.0 --target-abi 10.10.0.0
```

Release artifacts (`.zip` bundle and `.sha256` checksum) are written to `dist/`. See [`PLAN.md`](./PLAN.md) for architectural details.

The `.sha256` sidecar is for independent archive verification. Jellyfin validates the manifest's `checksum` using MD5, so the release script writes the MD5 digest there.

### Release to GitHub

Releases are published by the `Build, Test & Release Plugin` GitHub Actions workflow when a `v*` tag is pushed. For a release version such as `1.2.3.0`:

1. Update `<Version>`, `<AssemblyVersion>`, and `<FileVersion>` in the project file, the default `VERSION` in `scripts/build-release.sh`, and the version defaults and packaging version in `.github/workflows/ci-release.yml`.
2. Build, test, and prepare the local bundle and manifest entry:
   ```bash
   VERSION=1.2.3.0
   tools/dotnet-quiet build Jellyfin.Plugin.Renamer.slnx -c Release
   tools/dotnet-quiet test Jellyfin.Plugin.Renamer.slnx -c Release
   ./scripts/build-release.sh \
     --version "$VERSION" \
     --target-abi 10.10.0.0 \
     --changelog "Short summary of the release" \
     --update-manifest
   ```
3. Review `git status` and stage only the intended code, version, and manifest changes. Commit them and push to the default branch:
   ```bash
   git add <changed files>
   git commit -m "Release v1.2.3.0"
   git push origin main
   ```
4. Create and push the matching annotated tag:
   ```bash
   git tag -a v1.2.3.0 -m "Release v1.2.3.0"
   git push origin v1.2.3.0
   ```
5. In GitHub Actions, confirm the tag workflow succeeds. It builds and tests the tagged commit, publishes the ZIP and SHA-256 checksum to [GitHub Releases](https://github.com/Andrei-Home/Jellyfin.Plugin.Renamer/releases), and updates `manifest.json` on the default branch with the published package checksum.

Push the commit to the default branch before its tag so the tagged release is based on the published branch history. Running the workflow manually (`workflow_dispatch`) does not publish a GitHub Release; push a `v*` tag for that.

### Versioning Policy

Increment the 4-part plugin version (`Major.Minor.Patch.0`) **every time code changes are made** to the plugin (`src/`):

1. Update `<Version>`, `<AssemblyVersion>`, and `<FileVersion>` in [`src/Jellyfin.Plugin.Renamer/Jellyfin.Plugin.Renamer.csproj`](./src/Jellyfin.Plugin.Renamer/Jellyfin.Plugin.Renamer.csproj).
2. Update the default `VERSION` in [`scripts/build-release.sh`](./scripts/build-release.sh) (and `.github/workflows/ci-release.yml` if present).
3. Rebuild the release package and prepend the new version entry & MD5 checksum to [`manifest.json`](./manifest.json):
   ```bash
   ./scripts/build-release.sh \
     --version <Major.Minor.Patch.0> \
     --changelog "<short summary of changes>" \
     --update-manifest
   ```

