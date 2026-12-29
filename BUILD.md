# Building PicPaste

## What you need

- Windows 10 or 11 (x64).
- The **.NET 10 SDK**: https://dotnet.microsoft.com/download/dotnet/10.0, or `winget install Microsoft.DotNet.SDK.10`.
  Check it with `dotnet --version` (it should print 10.0.x).
- Optional: Visual Studio 2026 or VS Code with the C# Dev Kit, for editing and debugging.

## Build the exe

Open a terminal (PowerShell or Command Prompt) in the folder that contains `PicPaste.sln`.

1. Run the unit tests:

   ```bash
   dotnet test tests/PicPaste.Tests
   ```

2. Publish the single-file exe:

   ```bash
   dotnet publish src/PicPaste/PicPaste.csproj -c Release -o publish
   ```

3. The result is **`publish\PicPaste.exe`**, about 80 MB. It's self-contained: coworkers don't need .NET installed.
   This is the only file to share (plus `picpaste.defaults.json` if you use office defaults).

The Release settings live in `src/PicPaste/PicPaste.csproj`: win-x64, self-contained, single file, compressed,
ReadyToRun (faster start). Removing `<PublishReadyToRun>` makes the exe ~25 MB smaller and starts a little slower.

## Run while developing

```bash
dotnet run --project src/PicPaste
```

Debug builds aren't single-file; that's fine for development. Quit the published copy first, because only one
copy can run at a time (a second launch just opens Settings in the first one).

## Publishing updates

Every copy of PicPaste checks for a new version at startup and once a day, downloads it quietly, verifies it,
and shows **Update available** in its tray menu. One click swaps the exe and restarts. An update source holds two files:

- `PicPaste.exe`: the new build
- `version.txt`: the version on the first line, and the exe's checksum on the second, for example:
  ```
  1.1.0
  sha256=3f5a…(64 hex characters)
  ```

### Option A (recommended for people who download the app): GitHub Releases

1. Put this project in a **public** GitHub repository.
2. To release a version, tag a commit and push the tag:

   ```bash
   git tag v1.1.0
   ```

   ```bash
   git push origin v1.1.0
   ```

3. `.github/workflows/release.yml` builds `PicPaste.exe` with that version number, writes `version.txt` with the
   checksum, and creates a GitHub Release with both files. It also builds the update address
   (`https://github.com/OWNER/REPO/releases/latest/download`) into the exe, so the exe from **any** release
   updates itself from then on.
4. People download `PicPaste.exe` from the repository's **Releases** page the first time.

Copies built on your PC (not by the workflow) only check for updates if you build them with the address:

```bash
dotnet publish src/PicPaste/PicPaste.csproj -c Release -o publish -p:UpdateUrl=https://github.com/OWNER/REPO/releases/latest/download
```

(or set `<UpdateUrl>` in `Directory.Build.props`).

### Option B: a shared folder (office network or a OneDrive/SharePoint folder everyone syncs)

1. Raise `<Version>` in `Directory.Build.props` (e.g. `1.0.0` to `1.1.0`) and publish.
2. Copy `publish\PicPaste.exe` into the folder, then write `version.txt` with the new version (the sha256 line is
   optional for folders). Copy the exe **before** changing `version.txt`.
3. Point PicPaste at the folder with `"updateFolder"` in `picpaste.defaults.json` (or a web server with `"updateUrl"`).
   The defaults file wins over the address built into the exe.

You can create the checksum line in PowerShell:

```bash
"sha256=" + (Get-FileHash publish\PicPaste.exe -Algorithm SHA256).Hash.ToLower()
```

## Continuous integration (optional)

`.github/workflows/build.yml` runs the tests and publishes the exe on `windows-latest` for every push, and uploads
`PicPaste.exe` as a build artifact.

## Prologue office build: signed MSIX from the network share

At Prologue, PicPaste ships the same way as the other internal apps (Decap Wizard and others): as an MSIX package
signed with the **CN=Prologue Systems** certificate. Coworkers install it from `PicPaste.appinstaller` in the PicPaste
folder on the office share. Windows then updates it from that share on its own, when PicPaste starts and every 8 hours
in the background.

The share's address lives in `packaging\msix\office.json` (`{"installerRoot": "\\\\server\\share\\PicPaste"}`),
which is not committed because this repository is public. Copy `office.sample.json` to start one.

```powershell
# Build and sign only (output in packaging\msix\out):
powershell -ExecutionPolicy Bypass -File packaging\msix\build-msix.ps1 -Version 1.0.3

# Build, sign and publish to the share:
powershell -ExecutionPolicy Bypass -File packaging\msix\build-msix.ps1 -Version 1.0.3 -Publish
```

- Needs the Windows SDK (MakeAppx, SignTool) and the Prologue certificate, with its private key, in
  `Cert:\CurrentUser\My` on the build PC.
- Coworker PCs must trust that certificate (Local Computer → Trusted People). Any PC that can install the other
  Prologue apps already does.
- Each release needs a higher `-Version` than the last. Keep the package name `PrologueSystems.PicPaste` and the
  publisher the same forever, or Windows won't treat a new package as an update.
- The script keeps NuGet's packages in `.packages\` inside the repo (not committed), so the whole build stays in
  this folder.
- Publishing copies the package to `Updates\` and checks the copy's checksum. Only then does it replace
  `PicPaste.appinstaller`. Older packages move to `Updates\Archive`.
- When PicPaste runs as the package, its own updater is off (App Installer does the updating), and "Start with
  Windows" uses the package's startup task (`Interop/PackageInfo.cs`, `Settings/StartupRegistration.cs`).
- Settings for the packaged app are kept by Windows in the package's own data folder, so they don't carry over
  from a portable copy.
- `packaging\msix\make-logos.ps1` redraws the package logos from `assets\PicPaste.ico`.

## Code signing (optional)

To remove the SmartScreen warning, sign the published exe, for example with Azure Trusted Signing
(`Invoke-TrustedSigning` / `signtool sign /dlib Azure.CodeSigning.Dlib.dll …`) or your organisation's
certificate (`signtool sign /fd SHA256 /tr <timestamp-url> /td SHA256 /a publish\PicPaste.exe`).
Sign **after** publishing.

## Project layout

```
src/PicPaste.Core/        Platform-independent logic (unit-tested on any OS)
  Settings/               AppSettings, HotkeySpec, OfficeDefaults, JsonStore
  Wheel/                  WheelLayout (wheel.json model), WheelResolver (slices → images, re-linking),
                          WheelGeometry (angle → slice), WheelInteraction (hold vs. tap), DefaultWheelFactory
  Search/FuzzySearch      Fuzzy matching on folder + file names
  Library/                LibraryItem/LibrarySnapshot, UsageData (Pinned + Recent)
  Layout/ScreenPlacement  Keeping popups on-screen
  Thumbnails/             Thumbnail cache keys
  Paste/ClipboardFormatPlan  WHICH clipboard formats per file type / target app (the one place to tweak)
  Picker/PickerRouter     Hotkey → Wheel or Search, per the setting
  Update/UpdateInfo       version.txt parsing

src/PicPaste/             The Windows app (WPF)
  App.xaml.cs             Startup, single instance, tray menu, wiring (composition root)
  AppPaths.cs             All file/folder locations
  Interop/                Win32 declarations, hidden message window, window placement (DPI-aware)
  Hotkey/                 RegisterHotKey + release polling (no keyboard hooks)
  Wheel/                  WheelView (drawing) + WheelWindow (the popup)
  Search/                 Search popup
  WheelEditor/            Wheel editor window
  Controls/ThumbGrid      Virtualised thumbnail grid (Search + editor)
  Library/                Folder scanning, watching, periodic rescans
  Thumbnails/             Shell thumbnails + disk/memory cache, GIF playback
  Paste/                  Clipboard (raw Win32), format building, focus handling, paste sequence
  Settings/               settings/wheel/usage stores, Settings window, Start with Windows
  Theme/                  Light/dark/high-contrast brushes, follows Windows live
  Tray/                   Tray icon (Shell_NotifyIcon) + balloon
  Update/                 Update-folder check and self-replace
  Welcome/                First-run window
  Logging/                Rolling log

tests/PicPaste.Tests/     xUnit tests for PicPaste.Core
```

Common tweaks:

- **Clipboard formats per app:** `src/PicPaste.Core/Paste/ClipboardFormatPlan.cs`.
- **Wheel look (sizes, glow):** constants at the top of `src/PicPaste/Wheel/WheelView.cs`.
- **Colours:** `src/PicPaste/Theme/ThemeService.cs`.
- **Tap threshold (250 ms):** `src/PicPaste.Core/Wheel/WheelInteraction.cs`.
