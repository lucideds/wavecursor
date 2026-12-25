# wave cursor

A small Windows tray app that swaps the Windows pointer for a cursor from an osu! skin (or any PNG), with an optional trail. Your original pointers come back when you quit, and also when the app crashes or is ended from Task Manager.

It's the system-cursor feature of osu!wave, split out on its own with no music player attached.

- Changes the **arrow** and **link** (hand) pointers in every app. Under App settings, set **Pointers** to **All pointers** to use it for every other pointer too: typing (I-beam), busy, working in background, resize, move, unavailable, crosshair, help, pin and person. **All except text** does the same but keeps the Windows text cursor, so you can still see where you type.
- Reads osu!stable skin folders, `.osk` files and single PNGs.
- Cursor size 16–128 px. The hotspot can be the corner, the centre or a point you click.
- Optional trail: the skin's `cursortrail.png`, plain dots or a smooth ribbon, with adjustable length (50–600 ms, osu!wave's is 145), width (25–300%), opacity and fade.
- **Customise** menu in the settings window:
  - **Look:** hue, saturation, brightness, opacity, a dark or light outline or a drop shadow, mirroring for left-handed use, and a colour cycle (an animated cursor that goes round the colour wheel every 1–20 s). The skin's own image is kept, so every setting can go back to normal; double-click a slider to reset it.
  - **Trail:** style, colour (match the cursor, pick a hue, or rainbow), length, width, opacity and fade. These change live, without a new trial.
  - **Effects:** a **click effect** where you click (ring, pulse, burst or double ring) with its own size, length and opacity, in the cursor's own colour, the trail's, or one you pick; and **shrink while pressed**, which makes the pointer smaller around its click point while a button is held. You choose which buttons count (left and right, the primary one only, or all three). Also live.
- **Saved cursors** (the floppy disk next to the gear): save the current cursor under a name, load or delete one. Up to 24, also in the tray menu. **Export…** writes one, with its look, trail and effects, to a `.wavecursor` file; **Import…** adds one from a file on another PC and starts its 15-second trial.
- **App settings** (the gear next to close): which **pointers** to replace, **Launch at startup**, **Apply cursor at startup**, and a **shortcut** (Ctrl or Alt with a letter, number or F-key) that turns the cursor on and off from any app.
- **Trial first:** a new cursor goes back to your old one after 15 seconds unless you click **Keep**. A broken or invisible cursor can't lock you out.
- The settings window is osu!wave's own cursor editor (same markup, CSS and Manrope font), shown with the Microsoft Edge WebView2 runtime that comes with Windows 11. On a PC without WebView2 a simpler built-in window opens instead.
- No installer, nothing else to download (it uses .NET Framework 4.8, which ships with Windows 10 and 11), no telemetry, and no network access unless you turn on update checks.

## Using it

1. Run `wavecursor.exe`. The settings window opens and an icon appears in the tray.
2. Pick a skin from the list, or use **Choose cursor** for a `.osk` or `.png`, or drop one on the window. Use **Add folder…** if osu! isn't in `%LOCALAPPDATA%\osu!`.
3. Set the size and hotspot. Hover over the box under the preview to try the cursor there.
4. Click **Apply**, then **Keep** before its 15-second countdown runs out. **Revert** puts your Windows pointers back; **Done** closes the window and leaves the cursor on.

Closing the window keeps the cursor on; the app stays in the tray. Right-click the tray icon for:

- **Apply cursor / Restore Windows cursor**
- **Trail** on or off (works live)
- **Saved cursors:** try one; click **Keep** in the balloon to make it your cursor
- **Launch at startup** and **Apply cursor at startup**, also under App settings in the settings window. The second needs Launch at startup and a cursor you've kept once; it skips the Keep countdown at sign-in because that cursor is known to work. Launch at startup shows as off if the app has moved since you turned it on; run the app from its new folder and it points itself there again.
- **Reset Windows pointers**
- **Quit** (puts your pointers back)

The trail is drawn at the refresh rate of the monitor the pointer is on. Very long trails on fast swipes may run slower, so drawing them never fills a processor core.

The trail pauses while Windows battery saver or energy saver is on.

### osu!lazer skins

lazer keeps skins in its own database, which this app doesn't read. In lazer, open **Settings → Skin → Export** and open the exported `.osk` with **Open…**.

## Updates

Off until you turn on **Check for updates daily** under App settings (the gear). Then, once a day, the app asks GitHub's public API for this project's latest release; nothing about you or your PC is sent. You can also use **Check now** there, or **Check for updates** in the tray menu.

When a newer version is out, a tray balloon and an **Update** button offer it. Updating downloads the release zip, refuses it unless it matches the `.sha256` checksum published with the release, and unpacks it to `%TEMP%`. The app then quits (your Windows pointers go back), the new copy replaces the files in the app's folder and starts again, with the cursor back on if it was. Settings and saved cursors are in `%APPDATA%` and aren't touched.

If the app's folder can't be written without admin rights (such as under Program Files), or a release has no checksum, the release page opens instead so you can download it yourself.

**Channel:** *Stable releases* (the default) installs numbered releases like 1.2.0. *Nightly builds* installs every change to `main` as soon as it passes its tests, from the `nightly` pre-release; those are numbered with the build run, like 1.2.0.57, and may have bugs. Switching back to Stable keeps the nightly until the next release, which then installs over it.

## My cursor is stuck

That only happens if the background helper process (a second `wavecursor.exe`) is killed on its own. To get your pointers back, do any one of these:

- Tray menu → **Reset Windows pointers**.
- Run `wavecursor.exe --restore`.
- **Settings → Bluetooth & devices → Mouse → Additional mouse settings → Pointers → Apply**.
- Sign out and back in.

If the helper is still running, `--restore` also tells it to stop.

The app never changes your saved pointer scheme, so any of these restores it exactly.

## Limitations

- Without **All pointers**, only the arrow and link pointers change; text, busy and resize pointers stay as they are. With it, every pointer uses the same image and click point, so a resize or text pointer no longer shows its direction or caret shape.
- Apps and games that draw their own cursor, including osu! itself, ignore it.
- Windows shows custom cursors at their pixel size on every monitor, so a 64 px cursor is 64 physical pixels everywhere, whatever your display scaling.
- The trail isn't drawn over windows running as administrator.
- If osu!wave is showing its own system cursor, this app reports "Another cursor session is already running" and changes nothing. They share a lock on purpose, so neither can save the other's cursor as your "original".

## How it works

`wavecursor.exe` runs in two roles. The UI process (tray and settings) builds the cursor images and starts a second copy as `wavecursor.exe --session`. That helper saves the current pointers, applies the new ones with `SetSystemCursor`, and draws the trail. It reads commands from a pipe; when the pipe closes for any reason, including the UI crashing, it puts the saved pointers back and exits. Once a second it checks that its pointers are still in place and sets them again if Windows or another app replaced them; if that happens more than five times in a minute, it gives up, puts your pointers back and the app says so. It never writes the registry and never installs input hooks. With a click effect or shrinking on, it checks the mouse buttons (`GetAsyncKeyState`) at least 60 times a second, and Windows also reports a click that fell between two checks; nothing is recorded. Shrinking steps the pointer on screen down through smaller copies with `SetSystemCursor` over a tenth of a second while the button is held, and back up when you let go. The shortcut uses `RegisterHotKey`. The only registry value the app writes is the optional `Run` entry for starting with Windows.

| Command | Does |
|---|---|
| `wavecursor.exe` | Tray and settings (single instance) |
| `wavecursor.exe --signin` | Started by Windows at sign-in |
| `wavecursor.exe --session` | Helper: holds the pointers until its input closes |
| `wavecursor.exe --check` | Helper dry run: checks a payload without touching the pointer |
| `wavecursor.exe --restore` | Reloads your pointer scheme, stops a running helper and exits |
| `wavecursor.exe --update <folder> <pid>` | Run by the updater from `%TEMP%`: waits for the app to quit, copies the new version into its folder, starts it |

The settings window's page is built into the exe and served to WebView2 from there; it can't load anything else. WebView2 keeps its cache in `%LOCALAPPDATA%\wavecursor\WebView2`.

Settings live in `%APPDATA%\wavecursor\settings.json`. They store the rendered cursor images, not skin paths, so a kept cursor keeps working after the skin is moved or deleted.

## Building

Needs the .NET SDK (any recent version; the project targets `net48`).

```powershell
dotnet build -c Release
```

```powershell
dotnet test --filter "Category!=LiveCursor"
```

GitHub Actions (`.github/workflows/build.yml`) builds and tests every push and pull request on Windows, and uploads the portable app as a build artifact. Pushing a tag like `v1.2.0` also publishes a release with `wavecursor-1.2.0.zip` and its `.sha256` checksum. Every push to `main` that passes also replaces the `nightly` pre-release with that build (versioned with the run number) for the Nightly update channel.

To run the tests that change the real system pointer for a moment (run them on a VM or when you don't mind):

```powershell
$env:WAVECURSOR_LIVE = '1'; dotnet test --filter Category=LiveCursor
```

## Licence

MIT. Contains code, styles and art from osu!wave, Copyright (c) 2026 tohrumeow, also MIT. The Manrope font is under the SIL Open Font License 1.1 (`manrope-LICENSE.txt`). osu! is a trademark of ppy Pty Ltd; this project isn't affiliated with it.
