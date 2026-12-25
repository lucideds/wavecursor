![wave cursor: your osu! skin cursor, on your desktop](docs/banner.png)

Use the cursor from your osu! skin as your Windows pointer, in every app, with an optional trail and click effects. Any PNG works too.

**[Download the latest release](https://github.com/lucideds/wavecursor/releases/latest)** for Windows 10 or 11: unzip it and run `wavecursor.exe`. The zip is about 600 KB and there's no installer.

![The pink wave cursor with a ribbon trail: swiping, clicking, then switching the trail to rainbow](docs/demo.gif)

## Features

- Reads osu!stable skin folders, `.osk` files and single PNGs, with a searchable gallery of your installed skins.
- Any size from 16 to 128 px, with the click point wherever you want it.
- Trails: the skin's own, dots or a smooth ribbon, in the cursor's colour, a colour you pick or rainbow.
- Click effects (ring, pulse, burst, double ring), and a pointer that shrinks or grows while you hold a button.
- Spins and grows as the skin's `skin.ini` says, like in osu!.
- Recolouring, outlines, a drop shadow, mirroring for left-handed use and an animated colour cycle.
- Replaces just the arrow and link pointers, or all of them.
- Saved cursors you can switch from the tray and share as files, and keyboard shortcuts to turn the cursor on and off or go to the next one.

Every option is described in the [guide](https://github.com/lucideds/wavecursor/blob/main/docs/guide.md).

## Is it safe?

- **A bad cursor can't lock you out.** A new one goes back to your old pointer after 15 seconds unless you click **Keep**.
- **Your pointers come back** when you quit, and also if the app crashes or is ended from Task Manager. Your saved Windows pointer scheme is never changed.
- **No telemetry**, and no network access unless you check for updates or turn on daily checks.
- **No input hooks.** The only registry value it writes is the startup entry, if you turn on **Launch at startup**.

[How it works](https://github.com/lucideds/wavecursor/blob/main/docs/how-it-works.md) has the details.

## Quick start

1. Run `wavecursor.exe`. The settings window opens with a short tour, and an icon appears in the tray.
2. Pick a skin from the gallery, click **Choose cursor** to open an `.osk` or `.png`, or drop one on the window. If osu! isn't in its usual folder, click **Add osu! folder…**.
3. Set the size and click point. Move your mouse over the preview box to try it.
4. Click **Apply**, then **Keep** within 15 seconds.

![The settings window: choosing a cursor on the left, trail options on the right](docs/settings.png)

**Done** closes the window and leaves the cursor on. The app stays in the tray; right-click its icon to turn the cursor off, switch to a saved one or quit.

**osu!lazer skins:** lazer keeps skins in its own database, which this app doesn't read. In lazer, use **Settings → Skin → Export**, then open the exported `.osk` with **Choose cursor**.

## My cursor is stuck

This only happens if the background helper (a second `wavecursor.exe`) is killed on its own. Any one of these brings your pointers back:

- Right-click the tray icon and choose **Reset Windows pointers**.
- Run `wavecursor.exe --restore`.
- In Windows, open **Settings → Bluetooth & devices → Mouse → Additional mouse settings → Pointers** and click **Apply**.
- Sign out and back in.

## Limitations

- Apps and games that draw their own cursor, including osu! itself, ignore it.
- With **All pointers**, every pointer uses the same image, so resize and text pointers lose their usual shapes. **All except text** keeps the text cursor.
- The cursor is the same number of pixels on every monitor, whatever your display scaling.
- The trail isn't drawn over windows running as administrator, and it pauses in battery saver.
- It can't run at the same time as osu!wave's own system cursor.

## Updates

Update checks are off until you turn on **Check for updates daily** in App settings (the gear). You can also check by hand from there or the tray menu. A download is only installed if it matches the checksum published with the release. There's a nightly channel too; see the [guide](https://github.com/lucideds/wavecursor/blob/main/docs/guide.md#updates).

## Building

Needs Windows and a recent .NET SDK.

```powershell
dotnet build wavecursor.sln -c Release
```

```powershell
dotnet test wavecursor.sln -c Release --no-build --filter "Category!=LiveCursor"
```

Keep that filter: the `LiveCursor` tests change your real pointer. [How it works](https://github.com/lucideds/wavecursor/blob/main/docs/how-it-works.md#tests-and-releases) covers those and the release builds.

## Licence and credits

MIT; see [LICENSE](LICENSE). wave cursor is the system-cursor feature of [osu!wave](https://github.com/tohrumeow/osu-wave), a music player for osu! beatmaps, split out as its own app. It contains code, styles and art from osu!wave, Copyright (c) 2026 tohrumeow, also MIT.

The Manrope font is Copyright 2019 The Manrope Project Authors, under the SIL Open Font License 1.1 (`manrope-LICENSE.txt`).

osu! is a trademark of ppy Pty Ltd. This project isn't affiliated with it.
