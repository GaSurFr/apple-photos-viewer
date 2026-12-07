# Apple Photos Viewer

A read-only Windows viewer for an Apple Photos library (`.photoslibrary`) copied from a Mac — no iCloud, no subscription, no re-exporting every photo first. Built for browsing a library from a Windows PC connected to a TV, controlled primarily with an Xbox controller from the couch (keyboard and mouse work too).

## What it does

- Opens a `.photoslibrary` folder and reads its SQLite database directly, strictly read-only — it never writes to, moves, or deletes anything in the original library.
- Detects the Photos/macOS schema version automatically and supports the schema used by macOS 10.15 (Catalina) through 27.3 betas; an unrecognized version fails with a clear error instead of guessing.
- Remembers the last library path used and reopens it automatically next time, waiting (no timeout) for an external drive to finish mounting if it isn't available yet.
- Four views, selectable from the sidebar:
  - **Tous** — every photo and video, sorted by date.
  - **Années** — grouped by year then month.
  - **Au hasard** — slideshow of favorites in random order.
  - **Souvenirs** — a card grid of trip/vacation albums, one card per trip with its cover photo. **Requires a specific library organization**: a top-level folder named after a 4-digit year (e.g. "2021") directly containing one album per trip (e.g. "2021/Alsace", "2021/Barcelone"). A library organized differently will simply show this tab empty.
  - **Lieux** — an interactive map (OpenStreetMap/MapTiler tiles) clustering geolocated photos by proximity; requires internet access and a MapTiler API key (see [Setting up the map](#setting-up-the-map) below).
- Fullscreen single-item viewer: metadata overlay (date, dimensions, camera, GPS), adjustable-duration slideshow, native HEIC/JPEG/PNG decoding (via libheif), embedded video playback.
- Checks GitHub for a newer release on startup and shows a dismissible banner with a download link if one exists.
- English by default, French if the system's UI language is French.

## Gamepad controls (Xbox controller)

| Input | Action |
| --- | --- |
| D-pad / left stick | Move focus |
| A | Confirm / open; hold on a photo to start the slideshow |
| B | Back / close |
| X | *(unused)* |
| Y | Cycle the media filter (All/Photos/Videos/Favorites); open the current video in the system player |
| LB / RB | Jump focus (context-dependent) |
| LT / RT | Thumbnail grid density; zooms the map instead while on "Lieux" |
| Right stick | Pan the map while on "Lieux" |
| Start | Quit (with confirmation) |

Keyboard and mouse remain fully usable as an alternative at any time.

## Known limitations

- **RAW photos are not decoded.** Out of scope for now (the target library is iPhone photos: HEIC/JPEG/MOV/MP4).
- **No UI virtualization yet.** Every thumbnail in the current view is decoded, not just the visible ones. Fine for small/medium libraries; a very large library (many thousands of items) may feel slow to open.

## Requirements

- Windows 10 or 11, 64-bit.
- No .NET installation needed to run a published build — it's self-contained.
- Internet access only if you want the "Lieux" map and the startup update check; everything else works fully offline.

## Installing / running

1. Download the latest release's `.zip` from the [Releases page](https://github.com/GaSurFr/apple-photos-viewer/releases) and extract it, or build it yourself (see [Building from source](#building-from-source)).
2. Copy your `.photoslibrary` folder somewhere Windows can read it (e.g. an exFAT external drive).
3. Run the app with the library's path as an argument:

   ```
   App.exe "D:\Photos Library.photoslibrary"
   ```

   Running it with no argument reopens the last library used, or shows a folder picker if none is remembered yet.

## Setting up the map

The "Lieux" tab needs a free [MapTiler](https://cloud.maptiler.com/account/keys/) API key, entered in the app's own Settings (gear icon, bottom-left) rather than built into the app — a key compiled into a published binary could be extracted by anyone and abused against your free-tier quota. Without a key, the map's tiles simply fail to load — nothing else is affected.

## Building from source

Requires the [.NET 10 SDK](https://dotnet.microsoft.com/download) (development has been done on macOS, cross-compiling for Windows).

```bash
git clone <this repo>
cd apple-photos-viewer
dotnet build ApplePhotosViewer.slnx     # builds everything
dotnet test tests/PhotosEngine.Tests/PhotosEngine.Tests.csproj
dotnet run --project src/App            # runs locally (for dev/testing)
```

To produce a self-contained Windows x64 build:

```bash
./tools/publish-windows.sh              # writes publish/win-x64/App.exe
```

## Project structure

```
src/
  PhotosEngine/   Library-reading engine: SQLite access, schema-version detection,
                  path resolution, HEIC decoding. No UI dependency.
  App/            Avalonia UI (grid, navigation, fullscreen viewer, slideshow, map,
                  gamepad input, update check).
tools/
  FakeLibraryGenerator/  Generates a synthetic .photoslibrary for development/testing
                         (no access to a real library is needed to work on this project).
  HeadlessPreview/       Renders the UI off-screen and saves a PNG — used to visually
                         verify the UI in environments without a usable real display.
  publish-windows.sh     Produces the self-contained Windows build.
tests/
  PhotosEngine.Tests/    Unit tests for the engine and the UI's non-visual logic.
```

## Why these dependencies

- **Avalonia** — cross-platform .NET UI framework, lets development happen on macOS while targeting Windows.
- **Microsoft.Data.Sqlite** — read-only access to the Photos database.
- **LibHeifSharp** + **LibHeif.Native.Runtime** — HEIC/HEIF decoding (libheif, LGPL-3.0; dynamically linked, shipped as a separate `.dll` so it can be replaced, per the license's terms).
- **plist-cil** (MIT) — reads the binary plist embedded in the Photos database that identifies its schema version.

## Background and prior art

The on-disk structure of a Photos library is not documented by Apple. The schema-version detection and path-resolution logic here were derived from reading the source code of [osxphotos](https://github.com/RhetTbull/osxphotos) (MIT license), an actively maintained open-source project that has tracked Photos' database schema across many macOS releases. This project does not use osxphotos's code directly or depend on Python — only its documented, versioned mapping of table/column names was used as a reference.
