# How it works

## Two processes

`wavecursor.exe` runs in two roles. The UI process (tray and settings) builds the cursor images and starts a second copy as `wavecursor.exe --session`. That helper saves the current pointers, applies the new ones with `SetSystemCursor`, and draws the trail and click effects.

The helper reads commands from a pipe. When the pipe closes for any reason, including the UI crashing, it puts the saved pointers back and exits.

Once a second it checks that its pointers are still in place, and sets them again if Windows or another app replaced them. If that happens more than five times in a minute, it gives up and puts your pointers back, and the app says so.

The helper shares a lock with osu!wave. If osu!wave is showing its own system cursor, wave cursor reports "Another cursor session is already running" and changes nothing, so neither can save the other's cursor as your original.

## Input and the registry

There are no input hooks. With a click effect or a size change while pressed on, the helper checks the mouse buttons with `GetAsyncKeyState` at least 60 times a second. Windows also reports a click that fell between two checks. Nothing is recorded.

While a button is held, the pointer steps through smaller or larger copies with `SetSystemCursor` over a tenth of a second, and back when you let go. The keyboard shortcuts use `RegisterHotKey`.

A spinning or colour-cycling cursor is an ordinary Windows animated cursor (`.ani`), written to `%TEMP%` while it is on, because Windows only loads those from a file. It has up to 240 frames; large cursors get fewer, since Windows keeps every frame in memory.

The helper never writes the registry. The UI process writes one value, the `Run` entry for starting with Windows, and only if you turn on **Launch at startup**.

## Files

| Where | What |
|---|---|
| `%APPDATA%\wavecursor\settings.json` | Settings and saved cursors |
| `%LOCALAPPDATA%\wavecursor\WebView2` | WebView2's cache |

Settings store the cursor images, not skin paths, so a kept cursor keeps working after the skin is moved or deleted.

The settings window is osu!wave's cursor editor (same markup, CSS and font). Its page is built into the exe and served to WebView2 from there; it can't load anything else.

## Command line

| Command | Does |
|---|---|
| `wavecursor.exe` | Tray and settings (single instance) |
| `wavecursor.exe --restore` | Reloads your pointer scheme, stops a running helper and exits |
| `wavecursor.exe --signin` | Started by Windows at sign-in |
| `wavecursor.exe --session` | Helper: holds the pointers until its input closes |
| `wavecursor.exe --check` | Helper dry run: checks a payload without touching the pointer |
| `wavecursor.exe --update <folder> <pid>` | Run by the updater from `%TEMP%`: waits for the app to quit, copies the new version into its folder and starts it |

`--restore` is the only one you'd run by hand.

## Tests and releases

The project targets .NET Framework 4.8, which comes with current versions of Windows 10 and 11.

The `LiveCursor` tests change the real system pointer for a moment. Run them on a VM, or when you don't mind:

```powershell
$env:WAVECURSOR_LIVE = '1'; dotnet test wavecursor.sln -c Release --filter Category=LiveCursor
```

GitHub Actions ([build.yml](../.github/workflows/build.yml)) builds and tests every push and pull request on Windows, and uploads the portable app as a build artifact.

- Pushing a tag like `v1.2.0` publishes a release with `wavecursor-1.2.0.zip` and its `.sha256` checksum.
- Every push to `main` that passes replaces the `nightly` pre-release, versioned with the run number.
