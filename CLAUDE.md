# CLAUDE.md

This file provides guidance to Claude Code (claude.ai/code) when working with code in this repository.

wave cursor is a Windows tray app (C#, .NET Framework 4.8, WinForms + WebView2) that replaces the Windows pointers with an osu! skin cursor, with an optional trail and click effects. It's the system-cursor feature of osu!wave split out; several files are ports of osu!wave code and say so in their headers.

## Commands

```powershell
dotnet build wavecursor.sln -c Release -nologo
dotnet test wavecursor.sln -c Release --no-build --filter "Category!=LiveCursor" -nologo
dotnet test wavecursor.sln -c Release --no-build --filter "FullyQualifiedName~UpdaterTests"   # one class
dotnet test wavecursor.sln -c Release --no-build --filter "FullyQualifiedName~UpdaterTests.ChecksumMustMatch"  # one test
```

- Output: `src/WaveCursor/bin/Release/net48/wavecursor.exe`. If a copy of the app started from there is running, the build fails to replace the exe ("file is locked"); close that copy first.
- Never run `Category=LiveCursor` tests casually: they change the real system pointer. They need `$env:WAVECURSOR_LIVE = '1'` and are meant for a VM.
- `HelperIntegrationTests` start the real exe with `--check`, which validates a payload without calling `SetSystemCursor`; safe on a dev machine.
- `-p:Version=1.2.0.57` builds a nightly-style version (CI does this for pushes to main).

## Architecture

**One exe, several roles** (`Program.cs`): no args/`--signin` is the single-instance tray UI; `--session` is the helper that owns the system pointers; `--check` is its dry run; `--restore` reloads the user's pointer scheme; `--update <dir> <pid>` is the self-updater run from %TEMP%; `--updated` is the UI relaunched after an update.

**UI process vs helper process.** The UI (`TrayApp`, settings windows) never touches the system pointers. `SessionController` starts `wavecursor.exe --session` and talks to it over stdin. The helper (`CursorSession`) saves the current pointers, applies new ones with `SetSystemCursor`, draws the trail and click effects (`CursorTrail`, a layered window), and restores everything when stdin closes for any reason, including a UI crash. A new cursor runs as a 15-second trial until the UI sends `keep`. The helper shares a mutex with osu!wave so two apps never both own the pointers. No registry writes (except the optional Run key in `Startup.cs`) and no input hooks; the click effect only polls `GetAsyncKeyState`, the shortcut uses `RegisterHotKey`.

**Replaced pointers.** Once a second the helper compares each full-size pointer's pixels with what it set (`PointerPrint`, `Pointer.Replaced`) and sets it again if they differ. Handles can't be compared: replacing a pointer may keep its handle. Shrunk pointers are skipped. After 5 repairs in a minute (`RepairLimit`) it exits with code 3. Anything new that sets a pointer must refresh `print` or it will be taken for another app. `--restore` signals `AppInfo.RestoreEvent` so a live helper stops instead of undoing the reset.

**Helper protocol** (`CursorPayload.Serialize`, parsed in `CursorSession.Run`): owner pid, arrow RT_CURSOR blob, hand blob, tail texture or `dot`, `trail`/`plain`, the tune line, roles (`two`/`most`/`all`), colour-cycle ms, spin ms. Live commands afterwards: `keep`, `trail`, `plain`, `tune <line>`; anything else means restore. The tune line is `TrailTune` (15 integers: trail, click effect, buttons, pressed size (over 100 grows) and trail colour); changing its field count means updating `TrailTune.Parse`/`ToString` and the tests that hard-code tune strings.

**What needs a trial vs what is live.** `CursorShape.SameShape` decides: image, size, hotspot, look (hue/saturation/brightness/opacity/edge/mirror/colour cycle/spin) and pointer roles change the pointer and need a new trial; trail, click and while-pressed (shrink/grow) options (`SameTrail`/`CopyTrailFrom`) go to the running helper as `tune` with no trial. New fields must be added to the right one of these, to `IsValid`, and to `[OnDeserializing]` defaults if non-zero (DataContract skips field initialisers).

**Animated cursors** (`CursorMotion.cs`): `Motion` turns colour cycle and spin into one loop of frames, as an `.ani` file in %TEMP% (`LoadImage` only takes those from a file). `motionOf` in editor.js plays the same loop. A spinning blob is first put on a canvas centred on its click point (`CursorResource.Room`), so the helper's canvases go up to 256 px while the payload's stay within 128. `Face` holds one image's animation and press steps, `Pointer` one role. Windows starts an animation at the first entry of its `seq ` chunk, so `Face.Load` rewrites that before loading, or the cursor would jump back to its first frame at every click.

**Kept cursors.** `SavedCursor.Kept` marks a saved cursor whose pointer was kept once, so the next-cursor shortcut and the random one at startup may skip the trial. Only `AppSettings.MarkKept` and `TrayApp.Save` set it, and it is never exported.

**Settings** (`Settings.cs`): `AppSettings` in `%APPDATA%\wavecursor\settings.json`, written atomically. Invalid parts load as defaults (invalid saved cursors are dropped), and the first save after that keeps the old file as `settings.json.<time>.bad`. `CursorShape` stores rendered images (128 px cursor, 64 px tail as base64 PNG), never skin paths. The look is applied at render time (`CursorRenderer.Render(art, size, look)`), so stored images stay unshifted.

**Built-in cursor.** `BuiltinArt` (`CursorArt.cs`) draws it, its trail and the tray icon; `web/assets/cursor.svg` (preview), `assets/app.ico` and `docs/banner.png` show the same drawing, so change them together. A `CursorShape` with a null `Image` uses it, and `TrailTexture()` gives its trail. `CursorShape.ReplaceArrow` converts cursors saved with the arrow the app had up to 1.3.2. Exports include the images (`WithImages`), because older versions draw the arrow for a null image.

**Cursor files** (`CursorFile.cs`, `.wavecursor`): one saved cursor as JSON, `format`, `version`, `name` and the same `cursor` object as in `settings.json`. The version is the file format's own, not `AppSettings.Version`. It is read before the rest, and a newer one is refused with a message to update. Raise `CursorFile.Version` when an older app would show a new file wrongly, and keep reading older versions. Imported files are untrusted: size cap, `IsValid`, then a full render; they never replace a saved cursor and always start as a trial (`TrayApp.Import`).

**The settings page is duplicated logic.** `web/editor.html|css|js` is osu!wave's cursor editor, embedded as resources and served to WebView2 by `WebSettingsForm` at `https://wavecursor.example/` (not `.local`: mDNS stalls loads). The page only draws and reports; `WebSettingsForm.Received`/`Change` validate every value from it. The preview reimplements the app's pixel maths in JS so it matches Windows: look pipeline (`render`/`adjustPixel`/`edgeUnder` vs `CursorRenderer.Render`/`Adjust`/`Edge`), hotspot with padding and mirroring (`hotX`/`hotY` vs `Look.HotX`/`HotY`), main colour (`mainColour` vs `MainColour`), visual centre (`visualCentre` vs `VisualCentre`) and the trail curves (`drawTrail` vs `CursorTrail`). Change one side, change the other, and keep rounding as `Math.Floor(x + .5)` in C# to match JS `Math.round`. `ClassicSettingsForm` is a plain WinForms fallback for PCs without WebView2 and only exposes the basics.

**Galleries** (`gallery()` in editor.js): installed skins and saved cursors. A tile asks for its picture when it scrolls into view, at `thumb/<skin|saved>/<list>/<index>`, which `WebSettingsForm.ServeThumbnail` draws off the UI thread. `<list>` is the number of the list the page was sent; every message with an index carries it too, so an index is never looked up in a newer list.

**Tour** (`steps` in editor.js): shown when `AppSettings.Tour` is set, which only a missing settings file does. It points at elements of the main screen by selector, so keep it in step with the layout.

**Animations** (`enter`, `reveal`, `say` in editor.js): show and hide page elements with `reveal` and set changing texts with `say`; both animate only a real change. Only what appears is animated, with opacity and transform: what goes is hidden at once, so the height the window follows changes once and no logic waits for an animation. Only the tour and the drop hint, which take no space, also fade out. Times come from `--fast`/`--normal`/`--slow` in editor.css, which reduced motion shortens to 1 ms. The cursor preview keeps fixed times, so never use the variables there. To measure an element that may be moving, use `placeOf`, not `getBoundingClientRect`.

**Page screens** (`show()` in editor.js): main and Customise (Look / Trail / Effects tabs), which the title-bar palette button toggles, plus Saved cursors and App settings, which open from their title-bar buttons over either and return to it. The preview (`.cursorStage`) comes first on every screen but App settings, so it stays in one place and is never animated between them.

**Updates** (`Updater.cs`, opt-in, off by default): stable reads `releases/latest`, nightly reads the `nightly` pre-release (version from its `wavecursor-x.y.z.N.zip` name). Downloads must come from this repo's release URLs and match the published `.sha256`. Nightly versions (1.2.0.N) sort between releases.

**Frame timing.** The helper's loop (`CursorSession.Run`) waits with `FrameTimer`, a high-resolution waitable timer; `WaitOne(10)` really takes a 15.6 ms system tick. `CursorTrail.Tick` returns the time to the next frame: the monitor's refresh interval (`MonitorRate`) while drawing, 8 or 16 ms when idle. Trail stamps are spaced by distance along the path (`Sample.along`, `along` in `drawTrail`), never per sample, or the refresh rate would change how dense the trail looks. `ButtonWatch.Poll` runs once per loop for both the click effect and the pressed size: reading `GetAsyncKeyState` clears its "pressed since the last call" flag, so don't read the buttons anywhere else.

## Releases and CI

`.github/workflows/build.yml`: every push/PR builds, tests and uploads the zip as an artifact (artifacts can't be downloaded without a GitHub login, so the updater never uses them). Pushes to `main` also replace the `nightly` pre-release (version = project `<Version>` + run number). A `v*` tag publishes a release with `wavecursor-<version>.zip` and `.sha256`. Before tagging, set `<Version>` in `src/WaveCursor/WaveCursor.csproj` to match. The app's single version source is that `<Version>`; `AppSettings.Version` is the settings file format, not the app version.

## Testing the page without the app

`editor.js` talks to the app only through `window.chrome.webview`. To try the page in a browser, serve a copy of `web/` from 127.0.0.1 with a small stub script loaded before `editor.js` that defines `chrome.webview` (`postMessage`, `addEventListener`) and replies to `ready` with `draft`, `skins`, `status`, `startup`, `saved`, `hotkey`, `nextHotkey`, `update` and `about` messages, shaped as `WebSettingsForm` sends them. The page's CSP only allows same-origin scripts, so the stub must be a file, not inline.
