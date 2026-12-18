# PicPaste test checklist

PicPaste was written and compiled on Linux, where the unit tests also pass (102 tests). **Nothing below has been
run on Windows yet.** Items marked ⚠ are the riskiest; test them first.

Before you start, set up a test library under `Pictures\PicPaste` with:
- `reactions\` holding 3+ PNGs (one with transparency), 2 JPGs, 1 animated GIF, 1 WEBP, 1 BMP;
- `logos\` holding 2 PNGs;
- 1 image directly in the root;
- ideally ~300+ images in total for the performance checks (copy a folder of photos).

Log file: `%LOCALAPPDATA%\PicPaste\logs\picpaste.log`. It records open times ("Wheel opened in N ms") and errors.

## A. First run and install

- [ ] The tray icon (dark circle with coloured slices) appears in the taskbar's hidden-icons area (^). Left- or
      right-click opens the menu with Settings. Windows 11: Settings > Personalization > Taskbar > Other system tray
      icons > PicPaste "On" pins it next to the clock.

- [ ] Delete `%APPDATA%\PicPaste` and `%LOCALAPPDATA%\PicPaste`, then run the exe. SmartScreen "More info > Run
      anyway" works.
- [ ] `Pictures\PicPaste` is created and opens in Explorer; the welcome screen shows once with the right hotkey.
- [ ] Quit and start again: no welcome, no Explorer window, nothing pops up.
- [ ] The first-run wheel has `logos`, `reactions`, Recent, Pinned, and "Add images" placeholders.
- [ ] Empty library (fresh profile, empty folder): the wheel shows placeholder slices; clicking one opens the editor.
- [ ] Launch the exe again while it's running: Settings opens in the running copy and no second tray icon appears.
- [ ] Start with Windows (tray checkbox): sign out and in, and PicPaste is in the tray. Untick it: the entry is gone
      from `HKCU\...\Run`.
- [ ] Office defaults: put `picpaste.defaults.json` (from the sample) next to the exe, delete `%APPDATA%\PicPaste`,
      and start. Folders, hotkey, style and wheel come from the file. Changing them afterwards sticks.
- [ ] Hotkey conflict: have another app take Ctrl+Alt+Space (or set the same hotkey in another tool). Start
      PicPaste: Settings opens with a yellow message. Pick another hotkey: it works.

## B. Wheel ⚠

- [ ] Appears centred on the cursor within 100 ms (check the "Wheel opened in" log lines), including the first open.
- [ ] Near each screen edge and corner it is shifted so it's fully visible.
- [ ] **Hold:** hold the hotkey, flick to a slice, scroll to change the image (the hub preview, "2 / 7" and the dots
      update), release: it pastes. Release in the middle: nothing happens.
- [ ] While holding, the mouse can't leave the wheel; after release (or tap) it moves freely again.
- [ ] **Tap:** quick press: the wheel stays open. Click a slice: it pastes. 1–8, ↑/↓, ←/→, Enter, Esc all work.
      Clicking outside closes it.
- [ ] The pasted app gets **Ctrl+V, not Ctrl+Alt+V** (Word: no Paste Special dialog). Try releasing the keys in a
      different order (Space last, Ctrl last).
- [ ] After pasting, Alt does **not** activate the target app's menu or ribbon key tips.
- [ ] Right-click a slice > Edit wheel… opens the editor.
- [ ] The animated GIF plays in the hub when highlighted.
- [ ] Windows Settings > Accessibility > Visual effects > Animation effects **off**: no open animation.
- [ ] Light theme, dark theme, and switching while running: the wheel colours follow. High-contrast theme: readable,
      no glow.
- [ ] Alt+F4 while the wheel is focused, then press the hotkey again: still works.

## C. Search ⚠

- [ ] Settings > Picker style > Search. Without restarting, the hotkey now opens Search. "Edit wheel…" is gone from
      the tray menu and Settings.
- [ ] Opens beside the cursor, fully on-screen, within 150 ms with 300+ images. Typing goes straight into the box.
- [ ] Empty query: Pinned, then Recent, then All images. Typing "react" or "thup" filters by folder and file name.
- [ ] Arrow keys move, Enter pastes, Esc closes, clicking outside closes, hover highlights, click pastes.
- [ ] Shift+Enter and Shift+click copy without pasting (Ctrl+V afterwards pastes the image).
- [ ] Right-click: Copy, Show in folder (Explorer selects the file), Pin to top (it appears first, and in the wheel's
      Pinned slice after switching back), Add to wheel slice ▸ (Wheel style only).
- [ ] Only the selected GIF animates. Scrolling a 300+ image grid is smooth.
- [ ] Thumbnail size Small/Medium/Large gives 5/4/3 columns.
- [ ] Empty library: "No images yet" and the Open library folder button.

## D. Wheel editor

- [ ] Change slice count 4–8. Lowering then raising it brings the old slices back.
- [ ] Drag images from the library onto preview slices and into the list; reorder in the list; Delete and ✕ remove.
- [ ] Drag a slice onto another position on the preview.
- [ ] Change type to Folder / Recent / Pinned / Manual; Folder sort by name vs. most recently used.
- [ ] Set as cover / Use first.
- [ ] Undo (button and Ctrl+Z) reverses each step. Reset to office default works.
- [ ] Changes are in `%APPDATA%\PicPaste\wheel.json` immediately, with no Save button.
- [ ] Export, then Import on another PC (or after moving the images): the images are found again.
- [ ] Delete an image file: it's greyed out in the editor and skipped on the wheel. Move one to another library
      subfolder: it's re-linked automatically.

## E. Paste targets ⚠ (each with PNG + transparency, JPG, animated GIF, WEBP)

| Target | Expected | PNG | JPG | GIF | WEBP |
|---|---|---|---|---|---|
| New Teams (chat box) | Image inserted; GIF animates | | | | |
| Outlook desktop (new email) | **Inline** image, not an attachment; GIF arrives as a still | | | | |
| New Outlook (olk.exe) | Inline image | | | | |
| Slack desktop | Image uploaded; GIF animates | | | | |
| Word | Inline image; transparency kept for PNG | | | | |
| Chrome / Edge web chat (Teams web, Slack web, WhatsApp web) | Image inserted | | | | |
| Paint / Paint 3D | Bitmap pasted | | | | |
| File Explorer folder | File copied (not moved) | | | | |

If a target behaves badly (e.g. pastes a file icon instead of the image, or attaches instead of inlining),
adjust that app in `src/PicPaste.Core/Paste/ClipboardFormatPlan.cs` (match by process name) and note it here.

## F. Clipboard

- [ ] Copy some text, then paste an image: about 1 s later Ctrl+V pastes the **text** again.
- [ ] Copy an Excel range or a file in Explorer, paste an image, then paste again: the original content is back
      (formats that can't be copied safely may be missing; this is expected).
- [ ] Copy something new within 1 s of pasting: it is **not** overwritten by the restore.
- [ ] Settings > untick "Restore previous clipboard": the image stays on the clipboard.
- [ ] Win+V clipboard history (turn it on in Windows Settings) does **not** list pasted images.
- [ ] Clipboard manager apps (Ditto etc.) ignore pasted images.

## G. Focus and admin

- [ ] Paste into an app running **as administrator** (e.g. Notepad > Run as administrator): no paste, the image
      stays on the clipboard, and one balloon says "Image copied - press Ctrl+V". Ctrl+V works.
- [ ] Open the picker, then close the target window before choosing: you get the balloon, no crash.
- [ ] Hotkey pressed with the desktop or taskbar focused: you get the balloon.

## H. Library ⚠

- [ ] Add an image to the folder: it appears in Search within a few seconds.
- [ ] Add a network folder in Settings: its images appear and its subfolders become tags.
- [ ] **OneDrive Files On-Demand:** a synced folder with cloud-only files ("Free up space"). Thumbnails show
      **without** the files downloading (the cloud icon stays in Explorer). Pasting one downloads it and pastes it.
- [ ] A corrupt image file (rename a .txt to .png): it's skipped and logged, with no crash.
- [ ] Changes made on another PC to a shared/OneDrive folder show up within about 5 minutes (periodic rescan) or when
      the picker opens.

## I. Multi-monitor / DPI ⚠

- [ ] Two monitors at different scaling (100% and 150%): the wheel and search open on the monitor with the cursor,
      at the right size, crisp, and fully on-screen, including on a monitor left of or above the main one.
- [ ] Hold-flick works on both monitors (direction matches the slice under the mouse).
- [ ] Change the display scaling while PicPaste runs: the popups adjust.

## J. Updates

- [ ] Set `updateFolder` in the defaults file to a folder with a newer `PicPaste.exe` and `version.txt`. Start
      the old exe: the tray menu shows "Update available (x.y.z)". Click it: the app restarts as the new version
      (Settings shows the version) and `PicPaste.exe.old` is deleted at the next start.
- [ ] No update folder or same version: no menu item and no messages.
- [ ] GitHub: push tag `v1.0.1` and check the release has PicPaste.exe + version.txt. Run the v1.0.0 exe from the
      release: within a minute, "Update available (1.0.1)" appears in the tray menu; installing works.
- [ ] Edit a staged version.txt to a wrong sha256 (web source): the update is refused and logged.

## K. Robustness

- [ ] Delete or corrupt `settings.json`, `wheel.json` and `usage.json` (write garbage into them): the app starts
      with defaults.
- [ ] Explorer restart (Task Manager > Windows Explorer > Restart): the tray icon comes back.
- [ ] Logs stay under ~4 MB (picpaste.log + .1/.2/.3).
- [ ] Antivirus/Defender: no detections when running and pasting.

## What could not be verified here

Built and unit-tested on Linux only (WPF can be compiled there but not run). Specifically unverified:

- Every runtime behaviour above: the UI, rendering, timing (100 ms / 150 ms targets), hotkey, polling, paste,
  focus, clipboard, and tray.
- How each target app chooses between the PNG / DIBV5 / file-drop formats (GIF animation in Teams and Slack,
  Outlook inline vs. attachment).
- Shell thumbnails for OneDrive cloud-only files, and WebP decoding (needs the Windows WebP codec, which is
  normally preinstalled).
- The Fluent (light/dark) theme's look on Windows 10 vs. 11, high contrast, and mixed-DPI placement.
- The self-update rename/copy/restart sequence.
