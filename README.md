# Solo Watched Cleanup — Jellyfin plugin

Deletes watched stuff you no longer need, for a **solo** Jellyfin server (one user: Cai).

Once a day at **03:00**, the scheduled task **"Solo Watched Cleanup"** (Dashboard → Scheduled Tasks → Library) finds:

- **Episodes** last watched more than **14 days** ago (default)
- **Movies** last watched more than **30 days** ago (default)

…and for each one, in this order:

1. **Unmonitors** the episode in **Sonarr** (or the movie in **Radarr**), and removes its episode/movie-file record — so it is **never re-downloaded**.
2. **Removes the torrent from qBittorrent** (with its data) — but only once the **seeding rule** is met: seed ratio ≥ the configured minimum **or** seeding time ≥ the configured hours (defaults: ratio 1.0, 72 hours).
3. **Deletes the item from Jellyfin** (and its file, if anything is left).

## Safety rules

- **Never deletes unwatched items.** An item only qualifies if someone actually played it.
- **Never deletes favourited items.** If any user favourited it, it is skipped entirely.
- **Dry-run is ON by default.** With dry-run on, the task only logs what it *would* delete. Turn it off on the config page only after you have checked the list.
- **If an external step fails, the item is skipped.** E.g. if Sonarr can't be reached or the episode can't be unmonitored, the file is left alone — so nothing can be deleted and then re-downloaded. Likewise, if qBittorrent can't be reached, nothing is deleted that run, because the seeding rule can't be verified.
- **If the torrent can't be removed, the file is not deleted.**

## "About to be deleted" list

Three ways to see it (nothing is deleted by looking):

- **Plugin config page** (Dashboard → Plugins → Solo Watched Cleanup): the *"Show items about to be deleted"* button re-scans the library and lists candidates, marked `[READY]` or `[BLOCKED]` with the reason.
- **API** (admin only, needs an admin API key):
  - `GET /Plugins/SoloWatchedCleanup/Pending` — items from the last scan
  - `POST /Plugins/SoloWatchedCleanup/Refresh` — re-scan now and return the fresh list
  - `GET /Plugins/SoloWatchedCleanup/Status` — last scan time, pending count, dry-run flag, last run summary
- **Server log** — every run logs candidates, blocked items with reasons, and (in dry-run) what would have been deleted.

## Settings Cai needs to fill in

Dashboard → Plugins → Solo Watched Cleanup. **No real values are stored in this repo** — only placeholders.

| Setting | What to put in | Placeholder default |
|---|---|---|
| Sonarr URL | Base URL of Sonarr | `http://sonarr:8989` |
| Sonarr API key | Sonarr → Settings → General → API Key | *(empty)* |
| Radarr URL | Base URL of Radarr | `http://radarr:7878` |
| Radarr API key | Radarr → Settings → General → API Key | *(empty)* |
| qBittorrent URL | Web UI base URL | `http://qbittorrent:8080` |
| qBittorrent username | Web UI username | `admin` |
| qBittorrent password | Web UI password | *(empty)* |
| Episode retention (days) | Days after watching an episode | `14` |
| Movie retention (days) | Days after watching a movie | `30` |
| Minimum seed ratio | Torrent passes if ratio reaches this | `1.0` |
| Minimum seeding time (hours) | Torrent passes if seeding time reaches this | `72` |
| Dry-run mode | On = log only, delete nothing | **On** |

The seeding rule is **ratio OR time** — either one passing is enough. Set both to `0` to disable the rule entirely. Each integration can be switched off individually (Sonarr / Radarr / qBittorrent toggles); if qBittorrent is off, no seeding check happens and no torrent is removed.

> **Path matching:** Jellyfin, Sonarr/Radarr and qBittorrent must see the same file paths (same mount layout in the media-stack compose file). Matching is by exact file path first; if that fails it falls back to matching by file name, and the item is flagged in the list when the fallback was used.

## Install (manual)

Built against **Jellyfin 12.4.0 / .NET 10** (target ABI `12.4.0.0`). It will show as unsupported on older Jellyfin versions.

1. Build it (see below) or grab the release zip.
2. Copy `Jellyfin.Plugin.SoloWatchedCleanup.dll` and `meta.json` into a folder named `SoloWatchedCleanup_1.0.0.0` inside Jellyfin's plugins directory (in the Docker setup: the `plugins` folder under Jellyfin's config/data directory — e.g. `/srv/jellyfin/plugins/SoloWatchedCleanup_1.0.0.0/`). The folder name must include the version (`_1.0.0.0`); that is the layout Jellyfin's plugin loader expects.
3. Restart Jellyfin.
4. Go to Dashboard → Plugins → Solo Watched Cleanup, fill in the settings above, and **leave dry-run on** for the first few runs while you check the log / pending list.
5. When happy, turn dry-run off. The task runs daily at 03:00, or press ▶ Run Now on the scheduled task.

## Build from source

Requires the .NET 10 SDK.

```sh
dotnet build -c Release
# DLL lands in:
# Jellyfin.Plugin.SoloWatchedCleanup/bin/Release/net10.0/Jellyfin.Plugin.SoloWatchedCleanup.dll
```

To package a release zip (what `meta.json` points at):

```sh
cd Jellyfin.Plugin.SoloWatchedCleanup/bin/Release/net10.0
zip Jellyfin.Plugin.SoloWatchedCleanup_1.0.0.0.zip Jellyfin.Plugin.SoloWatchedCleanup.dll
# then fill in meta.json: sha256 checksum of the zip + release timestamp
```

## How it works

- `Plugin.cs` — plugin entry point (`BasePlugin<PluginConfiguration>`), GUID `f340750d-8524-43c5-a691-9244856b812a`, config page registration.
- `Configuration/PluginConfiguration.cs` — all settings, with safe defaults.
- `Services/CleanupService.cs` — finds candidates via `ILibraryManager` + `IUserDataManager` (played / last-played / favourite per user), attaches qBittorrent seeding info, and runs the unmonitor → remove-torrent → delete sequence.
- `Services/SonarrClient.cs` / `RadarrClient.cs` — Sonarr/Radarr v3 HTTP APIs (`X-Api-Key` auth).
- `Services/QBittorrentClient.cs` — qBittorrent Web API v2 (login, torrent list + files, delete with data).
- `Tasks/WatchedCleanupTask.cs` — daily 03:00 scheduled task (`IScheduledTask`).
- `Api/CleanupController.cs` — admin-only `Pending` / `Refresh` / `Status` endpoints.
- `PluginServiceRegistrator.cs` — registers everything with Jellyfin's DI container.

## Status / limitations

- **Compile-checked only** (`dotnet build`, Release, .NET 10 SDK 10.0.404). **Not live-tested against a Jellyfin server** — no test server was available in this environment, so install it with dry-run on and check the log before turning dry-run off.
- Jellyfin 12.4 only (`.NET 10`, target ABI `12.4.0.0`). Older servers will refuse it.
- Matching between Jellyfin files and Sonarr/Radarr/qBittorrent relies on file paths agreeing across containers (see note above); the file-name fallback can in theory match the wrong torrent if two torrents contain a same-named file — check the pending list if that worries you.
- The config page's "about to be deleted" button needs the plugin's API controller to be reachable; if it ever fails, the scheduled-task log still lists everything.
- Only episodes and movies are handled (no music, books, or other types).
- Deleting an episode leaves its Series/Season rows in Jellyfin; they disappear on the next library scan if empty.
- `meta.json` ships with placeholder `checksum` / `timestamp` / `sourceUrl` — fill those in when cutting a real release. `build.yaml` is the source of truth for the plugin builder.
