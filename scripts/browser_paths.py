#!/usr/bin/env python3
"""
Shared Windows browser paths, process names, launcher discovery,
and permanent protected-profile rules for Chrome, Edge, Brave, Vivaldi, Arc, and Firefox.
"""

from __future__ import annotations

import configparser
import glob
import json
import os
import re
import shutil
import sqlite3
import subprocess
import sys
import tempfile
from typing import Any

ALL_BROWSER_KEYS = ["chrome", "edge", "brave", "vivaldi", "arc", "firefox"]
CHROMIUM_KEYS = ["chrome", "edge", "brave", "vivaldi", "arc"]

if getattr(sys, "frozen", False):
    REPO_ROOT = os.path.dirname(os.path.abspath(sys.executable))
else:
    REPO_ROOT = os.path.dirname(os.path.dirname(os.path.abspath(__file__)))
DEFAULT_PROTECTED_FILE = os.path.join(REPO_ROOT, "protected-profiles.json")

FIREFOX_ROAMING = os.path.expandvars(r"%APPDATA%\Mozilla\Firefox")
FIREFOX_LOCAL = os.path.expandvars(r"%LOCALAPPDATA%\Mozilla\Firefox")
FIREFOX_EXE_CANDIDATES = [
    os.path.expandvars(r"%ProgramFiles%\Mozilla Firefox\firefox.exe"),
    os.path.expandvars(r"%ProgramFiles(x86)%\Mozilla Firefox\firefox.exe"),
    os.path.expandvars(r"%LOCALAPPDATA%\Mozilla Firefox\firefox.exe"),
]


def resolve_arc_user_data() -> str:
    """Locate Arc's Chromium User Data folder (MSIX package path first, then Win32 fallback)."""
    pkg_matches = sorted(
        glob.glob(os.path.expandvars(r"%LOCALAPPDATA%\Packages\TheBrowserCompany.Arc_*\LocalCache\Local\Arc\User Data"))
    )
    for path in pkg_matches:
        if os.path.exists(os.path.join(path, "Local State")):
            return path
    if pkg_matches:
        return pkg_matches[0]

    win32_path = os.path.expandvars(r"%LOCALAPPDATA%\Arc\User Data")
    if os.path.isdir(win32_path):
        return win32_path

    return os.path.expandvars(r"%LOCALAPPDATA%\Packages\TheBrowserCompany.Arc_ttt1ap7aakyb4\LocalCache\Local\Arc\User Data")


def resolve_arc_package_family() -> str | None:
    """Return Arc's Windows PackageFamilyName (e.g., TheBrowserCompany.Arc_ttt1ap7aakyb4) if installed."""
    pkgs = sorted(glob.glob(os.path.expandvars(r"%LOCALAPPDATA%\Packages\TheBrowserCompany.Arc_*")))
    if pkgs:
        return os.path.basename(pkgs[0])
    return None


def get_chromium_config() -> dict[str, dict[str, Any]]:
    return {
        "chrome": {
            "label": "Google Chrome",
            "short": "Chrome",
            "user_data": os.path.expandvars(r"%LOCALAPPDATA%\Google\Chrome\User Data"),
            "deep_email_scan": False,
            "process": "chrome.exe",
            "backup_name": "Chrome_Local_State",
            "exe_candidates": [
                os.path.expandvars(r"%ProgramFiles%\Google\Chrome\Application\chrome.exe"),
                os.path.expandvars(r"%ProgramFiles(x86)%\Google\Chrome\Application\chrome.exe"),
                os.path.expandvars(r"%LOCALAPPDATA%\Google\Chrome\Application\chrome.exe"),
            ],
        },
        "edge": {
            "label": "Microsoft Edge",
            "short": "Edge",
            "user_data": os.path.expandvars(r"%LOCALAPPDATA%\Microsoft\Edge\User Data"),
            "deep_email_scan": True,
            "process": "msedge.exe",
            "backup_name": "Edge_Local_State",
            "exe_candidates": [
                os.path.expandvars(r"%ProgramFiles(x86)%\Microsoft\Edge\Application\msedge.exe"),
                os.path.expandvars(r"%ProgramFiles%\Microsoft\Edge\Application\msedge.exe"),
            ],
        },
        "brave": {
            "label": "Brave Browser",
            "short": "Brave",
            "user_data": os.path.expandvars(r"%LOCALAPPDATA%\BraveSoftware\Brave-Browser\User Data"),
            "deep_email_scan": True,
            "process": "brave.exe",
            "backup_name": "Brave_Local_State",
            "exe_candidates": [
                os.path.expandvars(r"%ProgramFiles%\BraveSoftware\Brave-Browser\Application\brave.exe"),
                os.path.expandvars(r"%ProgramFiles(x86)%\BraveSoftware\Brave-Browser\Application\brave.exe"),
                os.path.expandvars(r"%LOCALAPPDATA%\BraveSoftware\Brave-Browser\Application\brave.exe"),
            ],
        },
        "vivaldi": {
            "label": "Vivaldi",
            "short": "Vivaldi",
            "user_data": os.path.expandvars(r"%LOCALAPPDATA%\Vivaldi\User Data"),
            "deep_email_scan": True,
            "process": "vivaldi.exe",
            "backup_name": "Vivaldi_Local_State",
            "exe_candidates": [
                os.path.expandvars(r"%LOCALAPPDATA%\Vivaldi\Application\vivaldi.exe"),
                os.path.expandvars(r"%ProgramFiles%\Vivaldi\Application\vivaldi.exe"),
                os.path.expandvars(r"%ProgramFiles(x86)%\Vivaldi\Application\vivaldi.exe"),
            ],
        },
        "arc": {
            "label": "Arc Browser",
            "short": "Arc",
            "user_data": resolve_arc_user_data(),
            "deep_email_scan": True,
            "process": "Arc.exe",
            "backup_name": "Arc_Local_State",
            "exe_candidates": [
                os.path.expandvars(r"%LOCALAPPDATA%\Programs\Arc\Arc.exe"),
            ],
            "app_family": resolve_arc_package_family(),
        },
    }


def read_chromium_info_cache(user_data_dir: str) -> dict[str, Any]:
    """Read profile.info_cache from a Chromium browser's Local State file."""
    ls_path = os.path.join(user_data_dir, "Local State")
    if not os.path.exists(ls_path):
        return {}
    try:
        with open(ls_path, "r", encoding="utf-8") as f:
            data = json.load(f)
        return data.get("profile", {}).get("info_cache", {}) or {}
    except Exception:
        return {}


def read_firefox_profile_group_names() -> dict[str, str]:
    """Read profile display names from Firefox Profile Groups SQLite DB(s)."""
    mapping: dict[str, str] = {}
    pg_dir = os.path.join(FIREFOX_ROAMING, "Profile Groups")
    if not os.path.isdir(pg_dir):
        return mapping

    for db_path in glob.glob(os.path.join(pg_dir, "*.sqlite")):
        tmp_dir = tempfile.mkdtemp()
        try:
            for ext in ("", "-wal", "-shm"):
                src = db_path + ext
                if os.path.exists(src):
                    shutil.copy2(src, os.path.join(tmp_dir, "pg.sqlite" + ext))
            conn = sqlite3.connect(os.path.join(tmp_dir, "pg.sqlite"))
            cur = conn.cursor()
            cur.execute("SELECT path, name FROM Profiles")
            for rel_path, display_name in cur.fetchall():
                folder = os.path.basename(rel_path.replace("\\", "/"))
                mapping[folder] = display_name or ""
            conn.close()
        except Exception:
            pass
        finally:
            shutil.rmtree(tmp_dir, ignore_errors=True)
    return mapping


def load_protected_rules(path: str | None = None) -> dict[str, Any]:
    """Load permanent exclusion rules from protected-profiles.json if present."""
    target = path or DEFAULT_PROTECTED_FILE
    empty = {"email_prefixes": [], "keywords": [], "folders": {k: set() for k in ALL_BROWSER_KEYS}}
    if not os.path.exists(target):
        return empty
    try:
        with open(target, "r", encoding="utf-8") as f:
            data = json.load(f)
    except Exception:
        return empty

    email_prefixes = [str(p).strip().lower() for p in (data.get("email_prefixes") or []) if str(p).strip()]
    keywords = [str(kw).strip().lower() for kw in (data.get("keywords") or []) if str(kw).strip()]
    folders: dict[str, set[str]] = {k: set() for k in ALL_BROWSER_KEYS}
    raw_folders = data.get("folders") or {}
    if isinstance(raw_folders, dict):
        for key in ALL_BROWSER_KEYS:
            items = raw_folders.get(key) or []
            folders[key] = {str(item).strip().lower() for item in items if str(item).strip()}
    return {"email_prefixes": email_prefixes, "keywords": keywords, "folders": folders}


def match_protected_reason(
    browser_key: str,
    entry: dict[str, Any],
    rules: dict[str, Any],
    live_meta: dict[str, Any] | str | None = None,
) -> str | None:
    """Return a non-empty protection reason if the profile is permanently protected, else None."""
    folder = str(entry.get("folder") or "").strip()
    if folder and folder.lower() in rules.get("folders", {}).get(browser_key, set()):
        return f"protected folder '{folder}'"

    haystack_parts: list[str] = [
        folder,
        str(entry.get("display_name") or ""),
        str(entry.get("profile_name") or ""),
        str(entry.get("email") or ""),
    ]
    if isinstance(live_meta, dict):
        for field in ("name", "gaia_name", "user_name", "hosted_domain", "shortcut_name"):
            val = live_meta.get(field)
            if val:
                haystack_parts.append(str(val))
    elif isinstance(live_meta, str) and live_meta:
        haystack_parts.append(live_meta)

    haystack = " ".join(haystack_parts).lower()
    for prefix in rules.get("email_prefixes", []):
        if re.search(rf"(?<![a-z0-9._+-]){re.escape(prefix)}", haystack):
            return f"protected email prefix '{prefix}'"

    for kw in rules.get("keywords", []):
        if kw.endswith("@"):
            if re.search(rf"(?<![a-z0-9._+-]){re.escape(kw)}", haystack):
                return f"protected keyword '{kw}'"
        elif kw in haystack:
            return f"protected keyword '{kw}'"
    return None


def find_executable(candidates: list[str]) -> str | None:
    """Return the first existing browser executable path from candidates."""
    for path in candidates:
        if os.path.exists(path):
            return path
    return None


def launch_detached(cmd: list[str]) -> None:
    """Spawn a normal detached browser process independent of this script."""
    flags = subprocess.DETACHED_PROCESS | subprocess.CREATE_NEW_PROCESS_GROUP
    subprocess.Popen(
        cmd,
        stdin=subprocess.DEVNULL,
        stdout=subprocess.DEVNULL,
        stderr=subprocess.DEVNULL,
        close_fds=True,
        creationflags=flags,
    )


def read_firefox_profiles_ini() -> list[dict[str, Any]]:
    """Parse Firefox profiles.ini into normalized profile metadata dicts."""
    ini_path = os.path.join(FIREFOX_ROAMING, "profiles.ini")
    if not os.path.exists(ini_path):
        return []
    parser = configparser.RawConfigParser()
    with open(ini_path, "r", encoding="utf-8", errors="replace") as fh:
        parser.read_file(fh)
    profiles: list[dict[str, Any]] = []
    for section in parser.sections():
        if not section.startswith("Profile"):
            continue
        raw_path = parser.get(section, "Path", fallback="").strip()
        if not raw_path:
            continue
        is_relative = parser.get(section, "IsRelative", fallback="1").strip() == "1"
        abs_path = (
            os.path.normpath(os.path.join(FIREFOX_ROAMING, raw_path))
            if is_relative
            else os.path.normpath(raw_path)
        )
        folder = os.path.basename(abs_path)
        profiles.append(
            {
                "section": section,
                "ini_name": parser.get(section, "Name", fallback=folder).strip() or folder,
                "folder": folder,
                "path": abs_path,
                "is_default": parser.get(section, "Default", fallback="0").strip() == "1",
            }
        )
    return profiles


def build_launch_command(
    browser_key: str,
    folder: str | None = None,
    firefox_profile_name: str | None = None,
    firefox_profile_path: str | None = None,
) -> tuple[list[str], str]:
    """Build a standard official browser launch command with no debug or automation flags."""
    if browser_key == "firefox":
        exe = find_executable(FIREFOX_EXE_CANDIDATES)
        if not exe:
            raise FileNotFoundError("Không tìm thấy file chạy Mozilla Firefox.")
        if firefox_profile_name:
            return [exe, "-P", firefox_profile_name], "Mozilla Firefox"
        if firefox_profile_path:
            return [exe, "-profile", firefox_profile_path], "Mozilla Firefox"
        if folder:
            return [exe, "-profile", os.path.join(FIREFOX_ROAMING, "Profiles", folder)], "Mozilla Firefox"
        return [exe], "Mozilla Firefox"

    cfg = get_chromium_config().get(browser_key)
    if not cfg:
        raise ValueError(f"Trình duyệt không được hỗ trợ: {browser_key}")
    exe = find_executable(cfg["exe_candidates"])
    if exe:
        cmd = [exe, f"--profile-directory={folder}"] if folder else [exe]
        return cmd, cfg["label"]
    app_family = cfg.get("app_family")
    if app_family:
        if folder and folder != "Default":
            raise RuntimeError(
                f"{cfg['label']} bản Store (MSIX) không hỗ trợ mở thẳng profile '{folder}' qua dòng lệnh."
            )
        return ["explorer.exe", f"shell:AppsFolder\\{app_family}!Arc"], cfg["label"]
    raise FileNotFoundError(f"Không tìm thấy file chạy {cfg['label']}.")


def launch_browser_profile(
    browser_key: str,
    folder: str | None = None,
    firefox_profile_name: str | None = None,
    firefox_profile_path: str | None = None,
) -> tuple[list[str], str]:
    """Launch a browser profile as a normal detached desktop process."""
    cmd, label = build_launch_command(
        browser_key,
        folder=folder,
        firefox_profile_name=firefox_profile_name,
        firefox_profile_path=firefox_profile_path,
    )
    launch_detached(cmd)
    return cmd, label


def get_next_chrome_profile_folder(min_reserved: int = 0) -> str:
    """Compute the next unused Chrome 'Profile N' folder without mutating Local State."""
    user_data = get_chromium_config()["chrome"]["user_data"]
    existing: set[str] = set()
    max_num = 0

    if os.path.isdir(user_data):
        try:
            for name in os.listdir(user_data):
                existing.add(name)
                m = re.fullmatch(r"Profile (\d+)", name)
                if m:
                    max_num = max(max_num, int(m.group(1)))
        except OSError:
            pass

    info_cache: dict[str, Any] = {}
    profiles_created = 0
    ls_path = os.path.join(user_data, "Local State")
    if os.path.exists(ls_path):
        try:
            with open(ls_path, "r", encoding="utf-8") as fh:
                prof_sec = (json.load(fh) or {}).get("profile") or {}
            info_cache = prof_sec.get("info_cache") or {}
            raw_created = prof_sec.get("profiles_created")
            if isinstance(raw_created, int) and raw_created > 0:
                profiles_created = raw_created
        except Exception:
            pass

    for key in info_cache:
        m = re.fullmatch(r"Profile (\d+)", str(key))
        if m:
            max_num = max(max_num, int(m.group(1)))

    next_num = max(1, max_num + 1, profiles_created, min_reserved)
    while f"Profile {next_num}" in existing or f"Profile {next_num}" in info_cache:
        next_num += 1
    return f"Profile {next_num}"


def create_new_chrome_profile(
    dry_run: bool = False,
    min_reserved: int = 0,
) -> tuple[list[str], str, str]:
    """Allocate the next Profile N name and let Chrome create & open it normally."""
    folder = get_next_chrome_profile_folder(min_reserved=min_reserved)
    if dry_run:
        cmd, label = build_launch_command("chrome", folder=folder)
    else:
        cmd, label = launch_browser_profile("chrome", folder=folder)
    return cmd, label, folder
