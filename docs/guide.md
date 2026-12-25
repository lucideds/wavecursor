# Guide

Every setting in wave cursor. For the basics, start with the [README](../README.md#quick-start).

## Choosing a cursor

wave cursor reads osu!stable skin folders, `.osk` files and single PNGs. It also has a round pink cursor of its own, with a glowing trail, for before you pick one. It looks for osu! in `%LOCALAPPDATA%\osu!`; for any other place, click **Add osu! folder…** next to the search box.

The gallery shows the cursor of every installed skin. Type to search, click one to load it. A dimmed one has a cursor image the app can't read.

- **Size:** 16–128 px.
- **Click point:** the centre, the top left, or any point you click on the image.
- **Cursor trail:** on or off.

A new cursor starts as a 15-second trial and goes back to your old one unless you click **Keep**. **Revert** puts your Windows pointers back. Closing the window during a trial ends it; after **Keep**, the cursor stays on.

## Customise

The palette button opens three tabs. Double-click a slider to reset it.

**Look** changes the cursor itself, so it needs **Apply** and **Keep** again. The skin's own image is kept, so every setting can go back to normal.

- Hue, saturation, brightness and opacity.
- **Colour cycle:** an animated cursor that goes round the colour wheel every 1–20 seconds.
- **Spin:** turns the cursor around its click point, once every 1–20 seconds. A skin starts with what its `skin.ini` says: `CursorRotate: 0` is off, and anything else, including no `CursorRotate` at all, is osu!'s 10 seconds. The skin's `cursormiddle.png` turns too, unlike in osu!. With a colour cycle as well, the faster of the two is adjusted to fit a whole number of times into the slower one. The turn starts over when the pointer changes, such as over a link, because Windows restarts animated pointers then.
- **Edge:** a dark outline, a light outline or a drop shadow.
- **Mirror for left hand**.

**Trail** changes show at once.

- **Style:** the skin's `cursortrail.png` (or the built-in cursor's glow), dots or a smooth ribbon.
- **Colour:** match the cursor's main colour, a hue you pick, or rainbow. A skin's own trail keeps its colours when it matches the cursor.
- **Length:** 50–600 ms (osu!wave's is 145).
- **Width:** 25–300%.
- **Opacity** and **Fade**.

The trail is drawn at the refresh rate of the monitor the pointer is on. Very long trails on fast swipes may run slower, so drawing them never fills a processor core.

**Effects** also show at once.

- **Click effect:** a ring, pulse, burst or double ring where you click, with its own size, length and opacity. It can match the cursor or the trail, or use a colour you pick.
- **While pressed:** makes the pointer smaller or larger around its click point while a button is held. A skin starts with **Grow** at osu!'s 130%, unless its `skin.ini` has `CursorExpand: 0`. If you've chosen **Shrink**, that stays when you change skins.
- **Buttons:** which ones count. Left and right, the primary one only, or left, right and middle.

The trail and effects pause while Windows battery saver or energy saver is on.

## Saved cursors

The floppy disk button saves the current cursor under a name, and shows the saved ones as a gallery. Select one to load, delete or export it; a double-click loads it. You can keep up to 24, and they're also in the tray menu. When you try one from the tray, click **Keep** in the balloon to make it your cursor.

**Export…** writes a saved cursor, with its look, trail and effects, to a `.wavecursor` file. **Import…** adds one from a file and starts its 15-second trial.

## App settings

The gear button opens these.

- **Pointers:** what to replace.
  - **Arrow and link** leaves the text, busy and resize pointers alone.
  - **All pointers** also replaces typing (I-beam), busy, working in background, resize, move, unavailable, crosshair, help, pin and person.
  - **All except text** does the same but keeps the Windows text cursor, so you can still see where you type.
- **Launch at startup:** shows as off if the app has moved since you turned it on. Run the app from its new folder and it points itself there again.
- **Apply cursor at startup:** needs **Launch at startup** and a cursor you've kept once. It skips the trial at sign-in, because that cursor is known to work.
- **Pick a random saved cursor:** with **Apply cursor at startup** on, puts on a different saved cursor each time. It only picks ones you've kept before.
- **Shortcuts:** Ctrl or Alt with a letter, number or F-key. They work in any app.
  - **On and off** turns the cursor on and off.
  - **Next saved cursor** switches to the next one. A cursor you've kept before goes straight on; any other starts its 15-second trial.
- **Show the tour** (at the bottom) repeats the short tour from the first start.

## Tray menu

Right-click the tray icon to apply the cursor or restore the Windows one, turn the trail on or off, try a saved cursor, change the startup options, check for updates, reset the Windows pointers, or quit. Quitting puts your pointers back.

## Updates

With **Check for updates daily** on, the app asks GitHub's public API once a day for this project's latest release. Nothing about you or your PC is sent. **Check now** does the same by hand, as does **Check for updates** in the tray menu.

When a newer version is out, a tray balloon and an **Update** button offer it. Updating:

1. Downloads the release zip and refuses it unless it matches the `.sha256` checksum published with the release.
2. Quits the app, which puts your Windows pointers back.
3. Replaces the files in the app's folder and starts the new version, with the cursor back on if it was.

Settings and saved cursors aren't touched. If the app's folder can't be written without admin rights (such as under Program Files), or a release has no checksum, the release page opens instead so you can download it yourself.

**Channel:**

- **Stable releases** (the default) installs numbered releases like 1.2.0.
- **Nightly builds** installs every change to `main` as soon as it passes its tests. These are numbered with the build run, like 1.2.0.57, and may have bugs. Switching back to Stable keeps the nightly until the next release, which then installs over it.

## Without WebView2

The settings window uses the Microsoft Edge WebView2 runtime, which comes with Windows 11. On a PC without it, a simpler window with only the basic settings opens instead.
