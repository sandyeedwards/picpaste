# PicPaste

Paste your favourite images into any chat or email with one hotkey.

PicPaste runs quietly in the system tray. Press **Ctrl+Alt+Z** in Teams, Outlook, Slack, Word or a
browser, pick an image, and it's pasted right where you were typing.

---

## 1. Download and run

1. Get **PicPaste.exe** from the shared folder (or wherever it was sent to you). Copy it somewhere permanent, for
   example `C:\Users\<you>\Apps\PicPaste\PicPaste.exe`. Don't run it from Downloads if you plan to keep it.
2. Double-click it. It doesn't need an installer or admin rights.
3. **Windows SmartScreen** may say "Windows protected your PC", because the app isn't digitally signed.
   Click **More info**, then **Run anyway**. You only have to do this once.
4. On the first run, PicPaste opens your library folder in File Explorer and shows a short welcome screen.
   After that it only lives in the tray (the ^ area next to the clock).

## 2. Add images

Put images in your library folder: **`Pictures\PicPaste`** in your user folder (right-click the tray icon >
**Open library folder**).

- Supported types: PNG, JPG/JPEG, GIF (animated is fine), WEBP and BMP.
- **Subfolders become wheel slices and search tags.** For example, a folder called `reactions` gives you
  a "reactions" slice, and typing "reactions" in Search finds everything in it.
- PicPaste never changes, moves or deletes your image files.
- The office may also have set up a **shared library** (a network or OneDrive/SharePoint folder). Its images show
  up automatically.

## 3. Choose Wheel or Search

Right-click the tray icon > **Settings** > **Picker style**:

- **Wheel** (default): a round menu of slices that you organise yourself. Fastest for your favourites.
- **Search**: a search box and a grid of thumbnails of your whole library. Best if you have lots of images.

The hotkey opens only the style you chose. You can switch at any time; it takes effect immediately.

## 4. Using the wheel

The wheel opens around your mouse pointer. Each slice holds one or more images. The middle shows a big preview
of the highlighted image.

**Hold (fastest):**
1. Press and **keep holding** Ctrl+Alt+Z.
2. Move the mouse toward a slice.
3. Roll the **mouse scroll wheel** to cycle through the images in that slice (the dots show how many there are).
4. **Let go** of the keys to paste. Let go with the mouse in the middle to cancel.

**Tap:**
1. Press Ctrl+Alt+Z and let go quickly. The wheel stays open.
2. **Click** a slice to paste its image. Or press **1–8** to pick a slice, **← / →** to change the image,
   and **Enter** to paste. You can also use **↑ / ↓** to move around the wheel.
3. **Esc** or clicking outside closes it.

## 5. Editing the wheel

Right-click the tray icon > **Edit wheel…** (or right-click a slice on the wheel).

- Left: a live preview. **Click a slice** to edit it. **Drag a slice onto another** to move it.
- Right: your library. **Drag images onto a slice** (on the preview or into the list), or select one and click
  **Add to slice**.
- Middle: the selected slice. Change its **label** and **type**:
  - **Manual**: images you pick. Drag in the list to reorder them; press Delete or ✕ to remove one.
  - **Folder**: everything in one library subfolder. It updates by itself when the folder changes.
  - **Recent**: the last 10 images you pasted.
  - **Pinned**: images you pinned (right-click an image in Search or in the editor's library > **Pin to top**).
- **Cover:** right-click an image > **Set as cover** to choose which image the slice shows first.
- **Slices:** 4 to 8.
- Changes save automatically. **Undo** (Ctrl+Z) goes back one step. **Reset to office default** restores the
  office's standard wheel.
- **Export…** saves your wheel as a file you can send to a coworker; they use **Import…** to load it.

If an image is moved or deleted, it shows greyed out in the editor and is skipped on the wheel. If it was only moved
to another folder in the library, PicPaste finds it again automatically.

## 6. Using Search

- Press the hotkey and start typing. Search matches file names **and folder names**. Typing a few letters is
  enough ("thup" finds "thumbs-up").
- With nothing typed, you see your **Pinned** images first, then **Recent**, then everything.
- **Click** or press **Enter** to paste. Use the **arrow keys** to move.
- **Shift+Enter** or **Shift+click** copies the image without pasting.
- **Right-click** an image: Copy, Show in folder, Pin to top, or (Wheel style) Add to wheel slice.
- **Esc** or clicking outside closes it.

## 7. Change the hotkey

Settings > **Hotkey**: click the box and press the combination you want (it must include Ctrl, Alt or Win).
If another app already uses it, PicPaste tells you and keeps the old one.

The default, **Ctrl+Alt+Z**, isn't used by common apps. If you pick your own, avoid combinations your other
programs use, such as Ctrl+Shift+Z (Redo) or Ctrl+Alt+V (Paste Special).

## 8. Start with Windows

Right-click the tray icon > tick **Start with Windows** (also in Settings).

## 9. Updates

PicPaste checks for a new version when it starts and once a day. When one is ready, the tray menu shows
**Update available**. Click it: PicPaste replaces itself and restarts in a couple of seconds. Nothing pops up on
its own, and your settings and wheel are kept.

## 10. Good to know

- After pasting, PicPaste puts back whatever was on your clipboard before (about a second later). You can turn this
  off in Settings ("Restore previous clipboard").
- Pasted images aren't added to Windows clipboard history (Win+V).
- If PicPaste can't paste into a window (for example an app running as administrator), it leaves the image on the
  clipboard and shows **"Image copied - press Ctrl+V"**.
- In Outlook and Word, images are pasted inline (not as attachments). Animated GIFs paste as still images there.
- Running the exe a second time just opens Settings.

## 11. Uninstall

1. Right-click the tray icon and **untick Start with Windows**, then click **Quit**.
2. Delete **PicPaste.exe**.
3. Delete these two folders (paste each path into File Explorer's address bar):
   - `%APPDATA%\PicPaste` (your settings, wheel, pinned/recent)
   - `%LOCALAPPDATA%\PicPaste` (thumbnail cache, logs, temporary files)

Your images in `Pictures\PicPaste` are yours. Delete them only if you want to.

## Problems?

Logs are in `%LOCALAPPDATA%\PicPaste\logs`. Send `picpaste.log` to whoever looks after PicPaste in your office.

---

## Note for IT

- **Unsigned executable.** PicPaste.exe is a self-contained .NET 10 single-file app (x64) that isn't code-signed.
  SmartScreen warns on first launch, and company antivirus or app-blocking rules (AppLocker, WDAC, Defender ASR
  "block executable files unless they meet a prevalence, age, or trusted list criterion") may block it.
  **Code signing** (e.g. Azure Trusted Signing, or your organisation's certificate) removes the SmartScreen warning
  and makes allow-listing easier. Alternatively, allow it by file hash or path.
- **What it does on the system:**
  - Runs as the user, never elevated. No installer, no services, no drivers.
  - Registers one global hotkey with `RegisterHotKey`. It does **not** install keyboard or mouse hooks; while the
    wheel is open it polls key state with `GetAsyncKeyState`.
  - Uses `SendInput` to send Ctrl+V to the window that was active when the hotkey was pressed.
  - Reads and writes the clipboard; temporary content is marked with `ExcludeClipboardContentFromMonitorProcessing`,
    `CanIncludeInClipboardHistory=0` and `CanUploadToCloudClipboard=0`.
  - Start with Windows: `HKCU\Software\Microsoft\Windows\CurrentVersion\Run\PicPaste`.
  - Files: `%APPDATA%\PicPaste` (settings.json, wheel.json, usage.json), `%LOCALAPPDATA%\PicPaste` (thumbs, temp,
    logs, max ~4 MB of logs).
  - Library folders are read-only to PicPaste. Thumbnails come from the Windows Shell, so OneDrive Files On-Demand
    placeholders are not downloaded just to show a thumbnail.
  - Network: only the update check, if one is configured: it reads `version.txt` and downloads `PicPaste.exe` from
    the configured address (GitHub Releases or a shared folder). Web downloads are rejected unless their SHA-256
    matches the checksum line in `version.txt`.
- **Office defaults:** put `picpaste.defaults.json` next to the exe to pre-fill the shared library folders, the
  hotkey, the picker style, a default wheel, and the update folder. See `picpaste.defaults.sample.json`.
- **Updates:** see "Publishing updates" in `BUILD.md`. Either GitHub Releases (automatic via the release workflow)
  or a shared `updateFolder` holding the new `PicPaste.exe` and a `version.txt`.
