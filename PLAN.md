# Jellyfin Library Renamer Plugin - Architecture & Implementation Plan

## 1. Overview
The **Jellyfin Renamer Plugin** is an administrative tool for Jellyfin Server designed to standardize, reorganize, and rename media files (movies, series, seasons, episodes) and their associated sidecar files (subtitles, NFOs, artwork) based on configurable naming templates and metadata retrieved from Jellyfin's internal library database.

> **Note on Versioning & Runtime:** This implementation targets **.NET 10** (C# 14). The plan follows the modern C# Jellyfin plugin architecture and dependency-injection framework, leveraging .NET 10 runtime performance improvements and modern language capabilities for server compatibility.

---

## 2. Dependencies & Technology Stack

### 2.1 Runtimes & SDKs
- **Target Framework:** `net10.0` (.NET 10)
- **Language Version:** C# 14

### 2.2 Jellyfin Core Assemblies
- **`Jellyfin.Controller`**:
  - `ILibraryManager`: Querying media items, paths, and metadata; triggering incremental library scans; subscribing to `ItemAdded` and `ItemUpdated` events.
  - `IServerApplicationPaths`: Accessing server configuration, data, and cache folders.
  - `IFileSystem`: File system abstraction layer utilized across Jellyfin.
- **`Jellyfin.Model`**:
  - Domain models: `BaseItem`, `Movie`, `Series`, `Season`, `Episode`, `MediaStream`, `MediaSourceInfo`.
- **`MediaBrowser.Controller`**:
  - `Plugins.BasePlugin<TConfiguration>`: Base class for plugin lifecycle.
  - `Plugins.IHasWebPages`: Hosting embedded web configuration UI.
  - `IServerEntryPoint`: Startup, background event wiring, and shutdown hooks.
  - `Session.ISessionManager`: Tracking active client playback and transcoding sessions to prevent file locking and stream disruption.
- **`MediaBrowser.Model`**:
  - `Tasks.IScheduledTask`: Background task scheduling framework.
  - `Plugins.PluginConfiguration`: Serializable user settings model.
  - `Logging.ILogger`: Standard logging infrastructure.

### 2.3 Supporting Libraries (Minimal Footprint)
- **Zero Third-Party Core Dependencies (Recommended):** Use a custom token engine to prevent assembly conflicts with Jellyfin's dependency injection container.
- **Database Engine:** `Microsoft.Data.Sqlite` for robust, high-performance ACID transaction journaling and rollback management.
- **Optional Template Parsing:** `SmartFormat.NET` or `Scriban` if advanced conditional templating is required.
- **Testing Frameworks:**
  - `xUnit`: Unit test runner.
  - `Moq` / `NSubstitute`: Mocking Jellyfin interfaces (`ILibraryManager`, `ISessionManager`, `ILogger`).
  - `System.IO.Abstractions.TestingHelpers`: Mock file system for dry-run and rename verification tests.

---

## 3. Core Features

### 3.1 Template & Token Engine
- **Media Types Supported:**
  - **Movies:** Single files, multi-part (`cd1`, `part1`), special features/extras, and dedicated movie parent folders.
  - **TV Shows:** Series folder, Season folder, Episode file, multi-episode files (e.g., `S01E01-E02`), specials (`Season 00`).
- **Template Levels:**
  - *File Templates:* Formatting media files and matching sidecars (e.g., `{Title} ({Year}) [{Resolution}].ext`).
  - *Movie Folder Templates:* Formatting movie directory containers (e.g., `{Title} ({Year}) [imdbid-{ImdbId}]`).
  - *Series & Season Folder Templates:* Structuring show hierarchies (e.g., `{SeriesName} ({Year})/Season {SeasonNumber:00}`).
- **Token Catalog:**
  - *Standard Metadata:* `{Title}`, `{OriginalTitle}`, `{Year}`, `{SeriesName}`, `{SeasonNumber}`, `{EpisodeNumber}`, `{EpisodeTitle}`.
  - *Technical / Media Info:* `{Resolution}` (4K, 1080p, 720p), `{VideoCodec}` (HEVC, H264, AV1), `{AudioCodec}` (TrueHD, DTS-HD MA, AAC), `{AudioChannels}` (5.1, 7.1), `{DynamicRange}` (HDR, HDR10+, Dolby Vision).
  - *External Identifiers:* `{ImdbId}`, `{TmdbId}`, `{TvdbId}` (for metadata preservation).
- **Format Modifiers:**
  - Zero-padding: `{Season:00}`, `{Episode:000}`.
  - Case transformation: lowercase, Title Case, UPPERCASE.
  - Character substitutions: whitespace to dots (`.`), dashes (`-`), or underscores (`_`).

### 3.2 Sidecar & Directory Management
- **Subtitles:** Automatic detection and renaming of external subtitle files matching the media basename (e.g., `.en.srt`, `.forced.default.ass`).
- **Metadata & NFOs:** Renaming accompanying `.nfo` files and XML descriptor files.
- **Artwork & Posters:** Renaming episode-specific thumbnails (`*-thumb.jpg`), season posters, and fanart.
- **Parent Folder Restructuring & Renaming:**
  - Standardizing container folder layouts for Movies and Series/Seasons according to configured folder templates.
  - Safe multi-level folder moving without breaking surrounding directory trees.
  - Pruning orphaned empty directories safely after relocations.

### 3.3 Safety & Guardrails
- **Dry-Run / Preview Mode:** Full simulation producing an audit diff (`Source Path -> Target Path`) without disk mutations.
- **Active Playback & Transcode Guard (`ISessionManager`):**
  - Queries `ISessionManager.Sessions` prior to modifying any file.
  - Skips items currently being streamed or transcoded by any active client (`NowPlayingItem.Id == item.Id`).
  - Logs a clear skip rationale to avoid Windows file locks and prevent playback interruptions on Linux.
- **Unidentified / Unmatched Media Safeguards:**
  - Option to require verified external IDs (`ImdbId`, `TmdbId`, or `TvdbId`) before renaming.
  - Prevents cementing raw scene/torrent release names into the library before metadata scrapers run.
  - Badges items in Preview UI as "Matched", "Unmatched / Missing ID", or "Pending Scrape".
- **Hardlink & Torrent Seeding Awareness:**
  - Inspects file system link count (`nlink > 1` on Linux/macOS or `nNumberOfLinks > 1` on Windows).
  - Configurable actions: Warn/Skip, Rename in-place (preserving the link), or block cross-filesystem moves that would break torrent seeding.
- **Collision Detection:**
  - Prevents overwriting existing files or directories.
  - Identifies case-insensitivity conflicts across different file systems (NTFS/FAT32 vs. ext4/ZFS).
- **Path Sanitization:**
  - Replaces OS-reserved characters (`:`, `*`, `?`, `"`, `<`, `>`, `|`, `/`, `\`) with safe configured alternatives.
  - Path length safety checks (avoiding Windows 260-char path limits or Linux 255-byte name limits).
- **Permission Pre-checks:** Ensures write and delete permissions on source and destination folders before starting execution.

### 3.4 Jellyfin Server Integration
- **Scheduled Tasks:** Integration with `IScheduledTask` (`LibraryRenameTask`) for periodic automated renames.
- **Real-Time Event-Driven Renaming (`IServerEntryPoint`):**
  - Subscribes to `ILibraryManager.ItemAdded` and `ILibraryManager.ItemUpdated`.
  - Configurable debounce delay (e.g., 15–30 seconds) allowing metadata provider plugins to finish scraping before auto-renaming begins.
- **Library Sync:** Automatically updates `ILibraryManager` item paths or triggers an incremental folder refresh to preserve watch history, user favorites, and resume playback positions.
- **Web Administration Dashboard:** Embedded HTML/JavaScript UI in the Jellyfin Dashboard for configuring templates, previewing changes, triggering runs, and reviewing logs.

### 3.5 Settings Page & Library Selection
- **Dedicated Plugin Settings View:** Embedded admin page registered via `IHasWebPages` (`RenamerConfigurationPage`) accessible directly in the Jellyfin Dashboard under Server > Plugins.
- **Dynamic Library Discovery:**
  - Queries `ILibraryManager.GetVirtualFolders()` to dynamically enumerate all media libraries configured on the server.
  - Displays library name, collection type (Movies, TV Shows, Mixed, etc.), and underlying file paths.
- **Granular Library Selection & Targeting:**
  - **Enable/Disable Toggles:** Per-library checkboxes/switches to explicitly specify which libraries the renamer is permitted to process.
  - **Quick Controls:** "Select All" / "Deselect All" actions with instant filtering by collection type (e.g., select all movie libraries).
  - **Subfolder / Path Exclusions:** Option to specify blacklist paths or folder names (e.g., `_incoming`, `extras`, `downloads`) within a selected library.
  - **Per-Library Template Overrides (Optional):** Allows assigning customized naming templates per library (e.g., separate templates for 4K Movies vs. Standard Movies or Anime vs. Standard TV Shows).
  - **Per-Library Safety Mode:** Ability to set individual libraries to "Dry-Run Only" mode to prevent unintended changes to sensitive or shared libraries.
- **Advanced Operational & Safety Preferences:**
  - Toggle for active playback protection (`ISessionManager`).
  - Toggle to require metadata match before renaming.
  - Toggle for real-time event-driven renaming (`ItemAdded`/`ItemUpdated`) with debounce duration slider.
  - Hardlink behavior selector (Skip / In-place rename / Warn).
  - Parent folder renaming toggles for Movies, Series, and Seasons.
  - Journal retention period selector (e.g., 14, 30, 60, 90 days, or Never).
- **Configuration Persistence & Access Control:**
  - Persists enabled library IDs and options directly into `PluginConfiguration` through the standard Jellyfin configuration pipeline.
  - Strict administrator-only authorization required to view and modify settings.

### 3.6 Transaction Journal & Retention Engine
- **Storage Backend:** High-performance, lightweight embedded SQLite database placed at `IServerApplicationPaths.DataPath / renamer-journal.db`.
- **Database Schema:**
  - `Batches`: `BatchId` (GUID), `Timestamp`, `TriggerType` (Manual, Scheduled, EventDriven), `ItemCount`, `Status`.
  - `JournalEntries`: `Id`, `BatchId`, `ItemId`, `SourcePath`, `TargetPath`, `IsDirectory`, `Timestamp`, `RolledBack`.
- **Atomic Operations & Rollback:**
  - Records every individual file and folder move within an ACID transaction.
  - One-click rollback API reverts operations in reverse order, verifying disk status at each step.
- **Automated Retention & Pruning:**
  - Periodic background pruning of journal records exceeding the configured retention window (default: 30 days) during server startup and post-run maintenance.

---

## 4. Component Architecture

```
┌────────────────────────────────────────────────────────────────────────────────────────┐
│                                    Jellyfin Server                                     │
├────────────────────────────────────────┬───────────────────────────────────────────────┤
│ Plugin API / Web Endpoints             │ Trigger Subsystems                            │
│  - ConfigurationPage (Web UI)          │  - Scheduled Task Engine (LibraryRenameTask)  │
│  - RenameApiController                 │  - LibraryEventWatcher (ItemAdded/Updated)    │
│  - LibraryConfigurationController      │                                               │
│  - JournalApiController                │                                               │
└───────────────────┬────────────────────┴───────────────────────┬───────────────────────┘
                    │                                            │
                    ▼                                            ▼
┌────────────────────────────────────────────────────────────────────────────────────────┐
│                                  RenameEngineService                                   │
│                                                                                        │
│  ┌──────────────────────────────┐  ┌────────────────────────────────────────────────┐  │
│  │   MetadataParser & Matcher   │  │             PathSanitizer & Formatter          │  │
│  │ (Validates Provider IDs/IDs) │  │         (File & Parent Folder Templates)       │  │
│  └──────────────────────────────┘  └────────────────────────────────────────────────┘  │
│  ┌──────────────────────────────┐  ┌────────────────────────────────────────────────┐  │
│  │      SidecarFileFinder       │  │                HardlinkDetector                │  │
│  │ (Subtitles, Artwork, NFOs)   │  │        (Detects nlink > 1 / Seeding Locks)     │  │
│  └──────────────────────────────┘  └────────────────────────────────────────────────┘  │
│  ┌──────────────────────────────┐  ┌────────────────────────────────────────────────┐  │
│  │    ActivePlaySessionGuard    │  │               CollisionDetector                │  │
│  │   (Queries ISessionManager)  │  │         (Case, Existing Target, Depth)         │  │
│  └──────────────────────────────┘  └────────────────────────────────────────────────┘  │
│  ┌──────────────────────────────┐  ┌────────────────────────────────────────────────┐  │
│  │       ExecutionEngine        │  │              SqliteJournalManager              │  │
│  │  (Dry-Run & Real Move Ops)   │  │          (SQLite ACID Log & Rollback)          │  │
│  └──────────────────────────────┘  └────────────────────────────────────────────────┘  │
│  ┌──────────────────────────────────────────────────────────────────────────────────┐  │
│  │                           LibraryScopeFilter & Validator                         │  │
│  │              (Filters operations by configured & enabled libraries)              │  │
│  └──────────────────────────────────────────────────────────────────────────────────┘  │
└───────────────────────────────────────────┬────────────────────────────────────────────┘
                                            │
                                            ▼
┌────────────────────────────────────────────────────────────────────────────────────────┐
│                                Filesystem & Library Sync                               │
│  - Physical Media & Sidecar File Moves                                                 │
│  - Parent Directory Restructuring & Orphan Pruning                                     │
│  - Notify ILibraryManager / Refresh Item Paths (Preserves Watch States)                │
└────────────────────────────────────────────────────────────────────────────────────────┘
```

---

## 5. Phased Implementation Roadmap

### Phase 1: Project Scaffolding & Configuration Schema
- [x] Initialize C# Class Library project targeting .NET 10 (`net10.0`).
- [x] Add `Microsoft.Data.Sqlite` dependency for embedded transaction journaling.
- [x] Implement `Plugin.cs` inheriting from `BasePlugin<PluginConfiguration>`.
- [x] Define `PluginConfiguration.cs` schema:
  - `EnabledLibraryIds`: Collection of GUIDs representing libraries selected for processing.
  - `LibrarySettings`: Per-library configuration model (e.g., custom templates, subfolder exclusion lists, dry-run only toggle).
  - File templates: `MovieFileTemplate`, `EpisodeFileTemplate`.
  - Folder templates: `MovieFolderTemplate`, `SeriesFolderTemplate`, `SeasonFolderTemplate`.
  - `RequireMetadataMatch`: Boolean toggle to skip unmapped or unmatched media.
  - `EnableActivePlaybackGuard`: Boolean toggle to skip files currently being streamed or transcoded.
  - `EnableRealtimeRenaming`: Boolean toggle for event-driven renaming upon ingestion.
  - `RealtimeDebounceSeconds`: Integer delay before auto-renaming newly ingested items.
  - `HardlinkAction`: Enum (`Warn`, `Skip`, `RenameInPlace`).
  - `JournalRetentionDays`: Integer (e.g., 14, 30, 60, 90 days).
  - Replacement rules for illegal characters.
  - Sidecar extension whitelist.
  - Dry-run default toggle.

### Phase 2: Metadata & Token Engine
- [x] Implement `ITokenResolver` to extract metadata values from `BaseItem` instances (`Movie`, `Episode`, `MediaStream`).
- [x] Implement `MetadataMatchValidator` to verify presence of external IDs (`TmdbId`, `ImdbId`, `TvdbId`).
- [x] Implement `TemplateFormatter` supporting both file and parent folder templates (padding `{Episode:00}`, case modifiers, substitutions).
- [x] Implement `PathSanitizer` to eliminate illegal OS characters and handle cross-platform path rules.

### Phase 3: Filesystem Operations, Safety Framework & Storage
- [x] Implement `ActivePlaySessionGuard` querying `ISessionManager.Sessions` to prevent I/O locking and stream disruptions.
- [x] Implement `HardlinkDetector` inspecting filesystem link counts (`nlink > 1`) to preserve seeding links.
- [x] Implement `SidecarFileFinder` to discover subtitles, artwork, and NFO files associated with a primary media file.
- [x] Implement `FolderRestructurePlanner` for coordinated parent folder renaming (Movie, Series, Season) and safe orphan folder pruning.
- [x] Implement `CollisionDetector` to validate destination target paths before any disk writes.
- [x] Implement `SqliteJournalManager` using `Microsoft.Data.Sqlite` (`renamer-journal.db`) with atomic transactions, rollback capabilities, and automatic retention pruning.

### Phase 4: Server Integration & API
- [x] Implement `IServerEntryPoint` lifecycle hooks (via modern Jellyfin `IPluginServiceRegistrator` + `IHostedService`):
  - Initialize SQLite journal and run retention pruning job on startup.
  - Implement `LibraryEventWatcher` subscribing to `ILibraryManager.ItemAdded` and `ItemUpdated` with debounced processing queue.
- [x] Implement REST API Controllers:
  - `GET /Plugins/Renamer/Libraries`: Enumerates all Jellyfin virtual folders/libraries with collection type metadata, underlying paths, and active selection status.
  - `POST /Plugins/Renamer/Libraries`: Updates selected libraries and per-library configuration options.
  - `POST /Plugins/Renamer/Preview`: Returns planned rename operations with status badges (Matched, In-Playback, Hardlinked).
  - `POST /Plugins/Renamer/Execute`: Executes renaming on specified or configured libraries/items.
  - `GET /Plugins/Renamer/Journal`: Retrieves transaction batches and history.
  - `POST /Plugins/Renamer/Undo`: Rolls back operations from a specified batch.
  - `POST /Plugins/Renamer/Journal/Prune`: Manually triggers journal retention cleanup.
  - `GET /Plugins/Renamer/Status`: Reports active progress.
- [x] Implement `LibraryScopeFilter` to ensure renamer operations strictly adhere to selected library boundaries.
- [x] Implement `IScheduledTask` (`LibraryRenameTask`) for automated background execution against enabled libraries.
- [x] Wire library updates via `ILibraryManager` to maintain watch status and metadata continuity.

### Phase 5: Settings Page & Web UI
- [x] Implement `IHasWebPages` to register the plugin configuration page (`RenamerConfigurationPage`) in Jellyfin Admin Dashboard.
- [x] Build the embedded configuration UI (`config.html` and `config.js`):
  - **Library Selection Panel:**
    - Dynamic rendering of all Jellyfin media libraries grouped or tagged by type (Movies, TV Shows, Mixed).
    - Multi-select toggles/checkboxes for enabling/disabling individual libraries.
    - "Select All" / "Deselect All" convenience buttons.
    - Display of underlying physical folder paths for each library.
    - Path exclusion input (comma-separated or tag list) to ignore specific subdirectories.
  - **Template Management Panel:**
    - Live template preview and token syntax validation for file and parent folder templates.
    - Global defaults vs. optional per-library template overrides.
  - **Safety & Automation Settings Panel:**
    - Toggles for Active Playback Guard and Metadata Match Requirement.
    - Real-time ingestion renaming toggle with debounce duration slider.
    - Hardlink handling behavior selector (Skip, In-place rename, Warn).
    - Parent folder renaming toggles for Movies, Series, and Seasons.
    - Journal retention period selector.
  - **Operational Dashboard & Diff:**
    - Interactive "Dry Run / Diff" view with status badges (Matched, Playing, Hardlinked).
    - "Run Now" action button with live progress indicator.
    - Transaction history and one-click "Undo" batch rollback actions.

### Phase 6: Edge Case Handling & Testing
- [x] Unit tests for token engine and folder restructuring.
- [x] Test active playback locks (verifying skip logic when an active stream/transcode is detected).
- [x] Test unmatched items (verifying omission from auto-rename when missing external IDs).
- [x] Test hardlink detection and cross-filesystem boundary moves.
- [x] Test multi-part movies (`cd1`/`cd2`, `part1`/`part2`) and multi-episode files (e.g., `S01E01-E02`).
- [x] Test transaction journal rollback under simulated disk errors.
- [x] Test paths exceeding filesystem limits (> 260 characters).
- [x] Test read-only or permission-restricted file structures.

### Phase 7: Packaging, CI/CD & Manifest Distribution
- [x] Create plugin `manifest.json` conforming to the official Jellyfin plugin repository schema (GUID, version, target ABI `10.9.0.0` / `10.10.0.0`, changelog, release zip URL, and SHA-256 checksum).
- [x] Configure build scripts for .NET 10 compilation (`dotnet publish -c Release`).
- [x] Set up GitHub Actions CI/CD workflow:
  - Automated compilation and unit testing on .NET 10.
  - Automated release packaging generating `.zip` bundles and SHA-256 checksums.
  - Auto-updating repository `manifest.json` for seamless Jellyfin plugin updates.
