# WALLPAPERmanager

**English** | [Deutsch](README.de.md)

WALLPAPERmanager is a small tray app for Windows 11 that plays videos (MP4, M4V, MOV, WMV, MKV, AVI) as your desktop background, behind the desktop icons, or arranges videos and pictures as a pinboard.

## Features

- **Original files:** Videos are read straight from the chosen path. Nothing is copied or cached.
  The only file written is `%APPDATA%\WALLPAPERmanager\settings.json` (path and options).
- **Lightweight:** Media Foundation (MFPlay/EVR) with hardware video decoding on the graphics card.
  Playback pauses automatically while the desktop is covered (maximized or full-screen window), while the PC is locked and, optionally, on battery. Paused means no decoding and 0 % CPU.
- **Folders:** All videos in a folder play one after another (by name or shuffled). New files are picked up on the next pass.
- **Tiles** (Options → Scaling → Tiles): several videos side by side, e.g. portrait videos from a phone.
  - *Count:* automatic (from the aspect ratio, e.g. 3 portrait videos on a 16:9 screen) or fixed 2–6.
  - *Same video* in every tile (default) or *different videos from the folder*: each tile plays the next video in the folder that is not already showing in another tile.
  - Each tile decodes its own video (in hardware), so the load grows with the number of tiles. Sound comes from the first tile only.
  - Rotation metadata of phone videos is respected.

- **Pinboard:** arrange videos, pictures and folders freely – any size (up to the screen size), rotated and overlapping, with a shadow, on a background color or picture.
  - Frame styles: thin, classic, wide, Polaroid, rounded, passe-partout, film strip, outline – in any color; plus a separate fastening (pushpins, tape in several variants, paper clip).
  - Editor with a live preview on the desktop: move, resize, rotate, layers, undo/redo, drag & drop from Explorer.
  - A folder item shows its videos and pictures one after another, by name or shuffled. Several items with the same folder show different files.
  - Everything is drawn with Direct3D/Direct2D into a single window; videos are decoded in hardware (Media Engine). At most 30 frames per second, and nothing is redrawn while nothing moves.

- **Wallpaper collection:** save configurations (pinboard, picture, video, folder) with a name and a preview picture. Left-click activates one, right-click opens its settings.
- **Picture or folder full screen:** a single picture, or the videos and pictures of a folder one after another, across the whole screen.

## Usage

- Left-click the tray icon: pause / resume
- Right-click: wallpaper collection, configuration, choose video, choose folder, show Windows wallpaper, show pinboard, edit pinboard, next video, settings, about, exit
- Settings: general, display (scaling, tiles), pinboard (frame rate), sound (volume), energy saving, info
- Pinboard on the desktop: middle-click a frame to pause it (it then loads nothing new), use the mouse wheel to step the paused frame forward/back (Shift = bigger steps).
- Shift + middle-click: frame menu – loop forward/backward at 0.25× to 4×; the mouse wheel then changes the speed and flips the direction below 0.25×.
- `WALLPAPERmanager.exe --editor` opens the pinboard editor directly, `--settings` the settings window, `--gallery` the wallpaper collection.

The user interface is in German.

## Building

You need the [.NET 8 SDK](https://dotnet.microsoft.com/) (the .NET 8 Desktop Runtime is enough to run it).

```powershell
dotnet publish -c Release -p:PublishSingleFile=true -o publish
```

The program is then at `publish\WALLPAPERmanager.exe`. Error log: `%TEMP%\WALLPAPERmanager.log`.

## Changes

Every change bumps the last digit of the version (1.0.001, 1.0.002, …). What changed in which version is listed in [CHANGELOG.md](CHANGELOG.md) (in German) and in the program under "About".
