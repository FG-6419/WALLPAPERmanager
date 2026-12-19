# WALLPAPERmanager

**English** | [Deutsch](README.de.md)

WALLPAPERmanager is a small tray app for Windows 11 that plays videos (MP4, M4V, MOV, WMV, MKV, AVI) as your desktop background, behind the desktop icons, or arranges videos and pictures as a pinboard.

## Features

- **Original files:** Videos are read straight from the chosen path. Nothing is copied or cached.
  The only files written are in `%APPDATA%\WALLPAPERmanager\`: `settings.json` (paths and options), `notes.json` (desktop notes) and `previews\` (preview pictures of the wallpaper collection).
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
  - Frame shapes: rectangle, circle, oval, star (adjustable number and depth of points), heart and polygon – the video is cut out in the shape, border and shadow follow the outline.
  - Frame materials: gold, silver, chrome, copper, brass, oak, walnut, cherry or glossy lacquer in the frame color – lit from the top left, with a selectable profile (rounded, flat with bevel, flat). The wood grain runs along the moulding, with mitre joints at the corners.
  - Frame width adjustable per element (25 % to 400 % of the style's default width).
  - Editor with a live preview on the desktop: move, resize, rotate, layers, undo/redo, drag & drop from Explorer.
  - A folder item shows its videos and pictures one after another, by name or shuffled. Several items with the same folder show different files.
  - The source of a frame (video, picture or folder) can be swapped without creating a new frame – in the editor and directly in the frame menu on the desktop.
  - **A/B markers** for individually chosen videos: the video then loops between the two markers only. Set them in a slider window (drag the handles or click the bar, mouse wheel/arrow keys for fine steps) or right on the desktop with the mouse wheel. The marker times are shown in the top-left corner of the frame.
  - Everything is drawn with Direct3D/Direct2D into a single window; videos are decoded in hardware (Media Engine). At most 30 frames per second, and nothing is redrawn while nothing moves.

- **Wallpaper collection:** save configurations (pinboard, picture, video, folder) with a name and a preview picture. Left-click activates one, right-click opens its settings.
- **Multiple Windows desktops** (Win + Tab): the app detects the active virtual desktop and shows what you chose for it – a configuration, the Windows wallpaper or nothing at all ("App hier nicht aktiv"). Notes on/off, Christmas figures, paused frames and slow motion are remembered per desktop, too. Overview under settings → Desktops; can be turned off.
- **Picture or folder full screen:** a single picture, or the videos and pictures of a folder one after another, across the whole screen.
- **Scenes:** animated backgrounds rendered live on the graphics card – aurora over a lake, misty mountains, ocean, cloudy sky, color flow. No files, no download.
  - Time of day: light and colors follow the position of the sun – dawn, day, sunset, night with moon and stars. Or a fixed morning, day, evening or night.
  - Full screen or as the moving background of a pinboard. At most 30 frames per second; the scene stands still while the desktop is covered.
- **Desktop notes:** double-click a free spot on the desktop to create a note – a replacement for sticky notes on the edge of the monitor. Notes sit above the desktop icons, apply whatever background is chosen and can be turned off in the tray menu.
  - Text plus attached files or folders (paper clip button or drag & drop) that open with a click; missing files are shown in grey.
  - Font, style (bold, italic, underline, strikethrough), size and text color per note ("Aa" button while editing, Ctrl + B/I/U, Ctrl + plus/minus, or right-click → Schrift).
  - Paragraphs left-aligned, centered or right-aligned, plus bullet lists (bar at the bottom while editing, Ctrl + L/E/R, Ctrl + Shift + L; for the whole note: right-click → Absatz).
  - Six colors, move by the header, resize at any edge or corner (also while editing, with the grip at the bottom right), + adds a new note next to it, × deletes.
  - Stored in a separate file, `notes.json`.
- **Christmas figures** (optional, off by default): small animated Santas and Christmas women wander randomly across the desktop, stop and wave; now and then a sleigh with reindeer flies past. The three different Christmas women also twirl and hop, optionally with names on their hats. Figures, number, size and names are adjustable. They walk over any background, behind all windows, and clicks pass through them.
- **Autostart:** the autostart entry always points to the program version started last.

## Usage

- Left-click the tray icon: pause / resume
- Right-click: menu with what is showing (pinboard name or file) in the first line, wallpaper collection, configuration, choose video, choose folder, show/edit pinboard, scenes (with time of day), notes, Christmas figures, settings, show Windows wallpaper, about, exit. "Next video" appears only for a folder without a pinboard, "show current file in Explorer" only without a pinboard.
- Settings: general, desktops, display (scaling, tiles), pinboard (frame rate), scenes, Christmas, sound (volume), energy saving, info
- Pinboard on the desktop: middle-click a frame to pause it (it then loads nothing new), use the mouse wheel to step the paused frame forward/back (Shift = bigger steps).
- Alt + left-click (on a spot without a desktop icon; Alt + left-click again closes it) or Shift + middle-click: frame menu – change source, move and zoom the visible part of the picture (drag or mouse wheel, middle-click = done), next video (for folders), loop forward/backward at 0.1× to 4× (in 0.1 steps below 0.5×; the mouse wheel then changes the speed and flips the direction below 0.1×), set A/B markers with the slider or the mouse wheel, play only between A and B, clear markers.
- Double-click a free spot on the desktop: new note. Click a note to edit it, right-click for its menu (color, font, paragraph, new note, delete, hide all).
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
