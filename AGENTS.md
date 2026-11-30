# AGENTS.md — Browser Profile Launcher

Standalone Windows desktop & CLI tool to search, pin, create, and launch browser profiles (**Google Chrome**, **Microsoft Edge**, **Brave**, **Vivaldi**, **Arc**, **Mozilla Firefox**) cleanly without debugging or automation flags.

## Project Layout

- `scripts/win/OpenProfileLauncher.cs` — Native C# 5 core (models, `AppSettings`, `UiText`, `WinSqlite3` P/Invoke, `ProfileRepository`, CLI & `Program`).
- `scripts/win/MainForm.cs` — Native C# 5 WinForms UI (owner-draw table, cue banner search, browser filter chips, `★` pinning, right-click menu, VI/EN i18n, 6-column DPI-safe action bar).
- `scripts/win/app.manifest` — PerMonitorV2 DPI manifest.
- `scripts/browser_paths.py` — Shared Python Windows paths, launcher helpers, protected rules, and next Chrome profile allocator.
- `scripts/open_profile.py` — Python Tkinter GUI & CLI counterpart (`--search`, `--open`, `--new-chrome`, `--json`, `--dry-run`).
- `scripts/build_exe.py` — Generates `assets/open-profile.ico` and compiles `open-profile.exe` via `.NET csc.exe` (with optional `--pyinstaller` fallback).
- `build-exe.bat` — One-click Windows compiler script using built-in `csc.exe`.
- `open-profile.bat` — Python launcher wrapper.
- `assets/open-profile.ico` — Multi-size application icon.
- `protected-profiles.example.json` — Sample config for optional `GIỮ` / `LOCK` badges (`protected-profiles.json` is gitignored).

## Development Rules

1. **Keep C# 5 compatibility** in `scripts/win/*.cs` so `C:\Windows\Microsoft.NET\Framework64\v4.0.30319\csc.exe` compiles cleanly on every Windows 10/11 machine without external SDKs (no `$""` string interpolation, no `?.`, no `out var`, no expression-bodied methods).
2. **Never attach debug or automation flags** (`--remote-debugging-port`, `--enable-automation`, etc.) when launching browsers. Always invoke official browser executables normally.
3. **Never mutate live browser `Local State` or `Preferences`:** Profile scanning is strictly read-only; creating a new Chrome profile delegates initialization to `chrome.exe --profile-directory="Profile N"`.
4. **Never commit personal data or build artifacts:** Keep `protected-profiles.json`, `open-profile.exe`, `build/`, `dist/`, and `*.spec` gitignored.
5. **Verify after every UI or core change:**
   ```powershell
   .\build-exe.bat
   .\open-profile.exe --bench
   .\open-profile.exe --new-chrome --dry-run
   python -m py_compile scripts/*.py
   ```
