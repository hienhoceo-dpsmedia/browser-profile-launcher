# Browser Profile Launcher (Windows)

Ultra-fast, lightweight (~110 KB) native Windows launcher to **search, pin, create, and open browser profiles** across **Google Chrome**, **Microsoft Edge**, **Brave**, **Vivaldi**, **Arc**, and **Mozilla Firefox** — by primary email, secondary signed-in Google emails, display name, or folder name.

> **100% Native & Safe:** Opens profiles using official browser commands (`chrome.exe --profile-directory="Profile N"`, `firefox.exe -P "..."`) with **zero remote debugging or automation flags**, and never modifies your browser profile files.

## Key Features

- **Instant Startup (~0.15s) & Tiny Footprint (~110 KB):** Native C# WinForms executable compiled with Windows' built-in `.NET Framework 4.x` (`csc.exe`) — no runtime downloads, no temp unpacking.
- **Pin Directly to Windows Taskbar:** Drag `open-profile.exe` onto your Taskbar for one-click profile switching.
- **Deep Multi-Email Search:** Reads both primary profile email (`Local State`) and all secondary signed-in accounts (`Preferences -> account_info`), plus Firefox `profiles.ini` & `Profile Groups\*.sqlite`.
- **Vietnamese & Accent-Insensitive Search:** Typing `chau` matches `Châu`, typing multi-word queries (`chrome sora`) filters instantly across all fields.
- **6 Browsers Supported:** Chrome, Edge, Brave, Vivaldi, Arc (MSIX & Win32), and Firefox with color-coded browser dots and filter chips.
- **Pin Favorites (`★`):** Press `Ctrl+P` or right-click to pin daily profiles to the top of the list (persisted automatically).
- **1-Click New Profile (`Ctrl+N` & `Ctrl+Click` Taskbar):** Choose your preferred quick-create browser (**Chrome**, **Edge**, **Brave**, or **Vivaldi**) via the **`▾`** picker next to the `+ New` button (saved automatically). Press `Ctrl+N` inside the app or **`Ctrl + Click`** the pinned Taskbar icon to allocate the next unused `Profile N` and launch a fresh browser profile instantly.
- **Right-Click Context Menu:** Open, Open & Keep Window, Pin/Unpin, Copy Primary Email, Copy All Emails, Copy Launch Command, or Open Profile Folder in Explorer.
- **Bilingual UI (`VI / EN`):** Switch between Vietnamese and English directly from the top-right button.
- **Optional Protected Badges:** Copy [protected-profiles.example.json](protected-profiles.example.json) to `protected-profiles.json` to highlight protected profiles with a `GIỮ` / `LOCK` badge.

## Quick Start

### 1. Build `open-profile.exe` (Zero Dependencies on Windows 10/11)

Double-click **[build-exe.bat](build-exe.bat)** — it compiles `open-profile.exe` directly using Windows' built-in `.NET csc.exe` (no Python or SDK installation required).

Or via Python:
```powershell
python scripts/build_exe.py
```

### 2. Pin to Taskbar & Use

1. Drag `open-profile.exe` onto your Windows Taskbar (or right-click -> **Pin to taskbar**).
2. **Click** the icon, start typing any email, display name, or folder name (`Profile 178`), and press **Enter**.
3. **`Ctrl + Click`** the Taskbar icon (when launcher is closed) to instantly create & open a new profile in your selected quick-create browser (choose Chrome / Edge / Brave / Vivaldi via the **`▾`** button in the UI).

### Keyboard Shortcuts

| Shortcut | Action |
|---|---|
| `Enter` / Double-click | Open selected profile (auto-closes launcher if enabled) |
| `Shift + Enter` | Open profile and keep launcher open |
| `↑` / `↓` / `PgUp` / `PgDn` | Navigate results without leaving the search box |
| `Ctrl + P` | Pin / Unpin (`★`) selected profile to top |
| `Ctrl + N` | Create & open a new profile in your chosen quick-create browser (`Ctrl + Shift + N` to keep window open) |
| `Ctrl + Click` (Taskbar) | Instantly create & open a new profile in your chosen quick-create browser without opening the UI |
| `Ctrl + C` | Copy primary email of selected profile |
| `Ctrl + F` / `Ctrl + L` | Focus & select search box |
| `F5` | Rescan all browser profiles |
| `Esc` | Clear search query, or close window if empty |

### CLI Usage (Both `open-profile.exe` and `scripts/open_profile.py`)

```powershell
# Search profiles by email, name, or folder
.\open-profile.exe --search "example@gmail.com"

# Open a matching profile (add --dry-run to preview command only)
.\open-profile.exe --open "Profile 1" --browsers chrome --dry-run

# Create & launch the next unused profile (Edge, Chrome, Brave, Vivaldi, or your saved default)
.\open-profile.exe --new-quick --dry-run
.\open-profile.exe --new-edge --dry-run
.\open-profile.exe --new-chrome --dry-run
.\open-profile.exe --new-profile brave --dry-run

# Python alternative (supports --json output)
python scripts/open_profile.py --search "work" --json
```

## Project Structure

- `build-exe.bat` — One-click Windows build script using built-in `.NET csc.exe`.
- `open-profile.bat` — Python launcher wrapper for `scripts/open_profile.py`.
- `scripts/win/OpenProfileLauncher.cs` — Native C# core (multi-threaded 6-browser scanner, `winsqlite3` Firefox group reader, settings persistence, CLI & `Program`).
- `scripts/win/MainForm.cs` — Native WinForms UI (owner-draw table, search cue banner, pinning, context menu, VI/EN i18n).
- `scripts/win/app.manifest` — Windows PerMonitorV2 DPI manifest.
- `scripts/open_profile.py` & `scripts/browser_paths.py` — Cross-script Python GUI (Tkinter) and CLI implementation.
- `scripts/build_exe.py` — Generates `assets/open-profile.ico` and compiles `open-profile.exe` (supports `--regen-icon` and `--pyinstaller`).
- `assets/open-profile.ico` — Multi-resolution application icon.
- `protected-profiles.example.json` — Example local badge config (`protected-profiles.json` is gitignored).

## Privacy & Settings

- **100% Local & Read-Only:** Never sends data over the network and never modifies browser `Local State` or `Preferences`.
- User UI preferences (language, window size, close-after-open, pinned profiles) are stored locally in `%LOCALAPPDATA%\BrowserProfileLauncher\settings.json`.

## License

MIT License — see [LICENSE](LICENSE).
