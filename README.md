# wave cursor

A small Windows tray app that swaps the Windows pointer for a cursor from an osu! skin (or any PNG), with an optional trail. Your original pointers come back when you quit, and also when the app crashes or is ended from Task Manager.

It's the system-cursor feature of osu!wave, split out on its own with no music player attached.

- Changes the **arrow** and **link** (hand) pointers in every app. Turn on **All pointers** to use it for every other pointer too: typing (I-beam), busy, working in background, resize, move, unavailable, crosshair, help, pin and person.
- Reads osu!stable skin folders, `.osk` files and single PNGs.
- Hue shift (−180° to +180°) recolours the cursor, link pointer and trail; the skin's own colours come back at 0 (double-click the slider).
- Cursor size 16–128 px. The hotspot can be the corner, the centre or a point you click.
- Optional trail: plain dots, or the skin's `cursortrail.png`, with adjustable length (50–600 ms, osu!wave's is 145) and width (25–300%). Both change live, without a new trial.
- **Trial first:** a new cursor goes back to your old one after 15 seconds unless you click **Keep**. A broken or invisible cursor can't lock you out.
- The settings window is osu!wave's own cursor editor (same markup, CSS and Manrope font), shown with the Microsoft Edge WebView2 runtime that comes with Windows 11. On a PC without WebView2 a simpler built-in window opens instead.
- No installer, nothing else to download (it uses .NET Framework 4.8, which ships with Windows 10 and 11), no network access, no telemetry.

## Using it

1. Run `wavecursor.exe`. The settings window opens and an icon appears in the tray.
2. Pick a skin from the list, or use **Open…** for a `.osk` or `.png`. Use **Add folder…** if osu! isn't in `%LOCALAPPDATA%\osu!`.
3. Set the size and hotspot. Hover over the box under the preview to try the cursor there.
4. Click **Apply**, then **Keep** before its 15-second countdown runs out. **Revert** puts your Windows pointers back; **Done** closes the window and leaves the cursor on.

Closing the window keeps the cursor on; the app stays in the tray. Right-click the tray icon for:

- **Apply cursor / Restore Windows cursor**
- **Trail** on or off (works live)
- **Launch at startup** and **Apply cursor at startup**, also in the settings window. The second needs Launch at startup and a cursor you've kept once; it skips the Keep countdown at sign-in because that cursor is known to work. Launch at startup shows as off if the app has moved since you turned it on; run the app from its new folder and it points itself there again.
- **Reset Windows pointers**
- **Quit** (puts your pointers back)

The trail pauses while Windows battery saver or energy saver is on.

### osu!lazer skins

lazer keeps skins in its own database, which this app doesn't read. In lazer, open **Settings → Skin → Export** and open the exported `.osk` with **Open…**.

## My cursor is stuck

That only happens if the background helper process (a second `wavecursor.exe`) is killed on its own. To get your pointers back, do any one of these:

- Tray menu → **Reset Windows pointers**.
- Run `wavecursor.exe --restore`.
- **Settings → Bluetooth & devices → Mouse → Additional mouse settings → Pointers → Apply**.
- Sign out and back in.

The app never changes your saved pointer scheme, so any of these restores it exactly.

## Limitations

- Without **All pointers**, only the arrow and link pointers change; text, busy and resize pointers stay as they are. With it, every pointer uses the same image and click point, so a resize or text pointer no longer shows its direction or caret shape.
- Apps and games that draw their own cursor, including osu! itself, ignore it.
- Windows shows custom cursors at their pixel size on every monitor, so a 64 px cursor is 64 physical pixels everywhere, whatever your display scaling.
- The trail isn't drawn over windows running as administrator.
- If osu!wave is showing its own system cursor, this app reports "Another cursor session is already running" and changes nothing. They share a lock on purpose, so neither can save the other's cursor as your "original".

## How it works

`wavecursor.exe` runs in two roles. The UI process (tray and settings) builds the cursor images and starts a second copy as `wavecursor.exe --session`. That helper saves the current pointers, applies the new ones with `SetSystemCursor`, and draws the trail. It reads commands from a pipe; when the pipe closes for any reason, including the UI crashing, it puts the saved pointers back and exits. It never writes the registry and never installs input hooks. The only registry value the app writes is the optional `Run` entry for starting with Windows.

| Command | Does |
|---|---|
| `wavecursor.exe` | Tray and settings (single instance) |
| `wavecursor.exe --signin` | Started by Windows at sign-in |
| `wavecursor.exe --session` | Helper: holds the pointers until its input closes |
| `wavecursor.exe --check` | Helper dry run: checks a payload without touching the pointer |
| `wavecursor.exe --restore` | Reloads your pointer scheme and exits |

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

GitHub Actions (`.github/workflows/build.yml`) builds and tests every push and pull request on Windows, and uploads the portable app as a build artifact. Pushing a tag like `v0.1.0` also publishes a release with `wavecursor-0.1.0.zip`.

To run the tests that change the real system pointer for a moment (run them on a VM or when you don't mind):

```powershell
$env:WAVECURSOR_LIVE = '1'; dotnet test --filter Category=LiveCursor
```

## Licence

MIT. Contains code, styles and art from osu!wave, Copyright (c) 2026 tohrumeow, also MIT. The Manrope font is under the SIL Open Font License 1.1 (`manrope-LICENSE.txt`). osu! is a trademark of ppy Pty Ltd; this project isn't affiliated with it.
