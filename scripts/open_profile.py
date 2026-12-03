#!/usr/bin/env python3
"""
Fast search-and-launch tool for Windows browser profiles (Chrome, Edge, Brave,
Vivaldi, Arc, Firefox) by email, display name, or profile folder.

Launches browsers normally via official flags (e.g. --profile-directory=...)
with zero debugging or automation flags.
"""

from __future__ import annotations

import argparse
from concurrent.futures import ThreadPoolExecutor
import ctypes
import json
import os
import re
import shutil
import sqlite3
import sys
import tempfile
import threading
import time
import unicodedata
from typing import Any

SCRIPT_DIR = os.path.dirname(os.path.abspath(__file__))
if SCRIPT_DIR not in sys.path:
    sys.path.insert(0, SCRIPT_DIR)

from browser_paths import (
    ALL_BROWSER_KEYS,
    CHROMIUM_KEYS,
    DEFAULT_PROTECTED_FILE,
    FIREFOX_ROAMING,
    REPO_ROOT,
    build_launch_command,
    create_new_chrome_profile,
    get_chromium_config,
    launch_browser_profile,
    load_protected_rules,
    match_protected_reason,
    read_chromium_info_cache,
    read_firefox_profile_group_names,
    read_firefox_profiles_ini,
)

EMAIL_RE = re.compile(r"[a-zA-Z0-9._%+-]+@[a-zA-Z0-9.-]+\.[a-zA-Z]{2,}")
IGNORED_EMAIL_SUFFIXES = (".png", ".jpg", ".jpeg", ".webp", ".svg", ".gif", ".css", ".js", ".woff2")
APP_USER_MODEL_ID = "BrowserProfileLauncher.App.1"


def configure_windows_stdout() -> None:
    """Use UTF-8 for Windows console output when stdout is attached."""
    if sys.platform != "win32" or sys.stdout is None:
        return
    try:
        sys.stdout.reconfigure(encoding="utf-8")
        if sys.stderr is not None:
            sys.stderr.reconfigure(encoding="utf-8")
    except Exception:
        pass


def normalize_text(value: str) -> str:
    """Lowercase and strip Vietnamese diacritics for forgiving text matching."""
    if not value:
        return ""
    text = value.replace("đ", "d").replace("Đ", "D")
    nfkd = unicodedata.normalize("NFKD", text)
    stripped = "".join(ch for ch in nfkd if not unicodedata.combining(ch))
    return stripped.lower().strip()


def folder_sort_key(folder: str) -> tuple[int, int, str]:
    """Order Default first, then Profile N numerically, then remaining folders."""
    if folder == "Default":
        return (0, 0, "")
    match = re.fullmatch(r"Profile (\d+)", folder)
    if match:
        return (1, int(match.group(1)), "")
    return (2, 0, folder.lower())


def add_unique_email(target: list[str], seen: set[str], raw: Any) -> None:
    """Append a valid email once while preserving order."""
    if not isinstance(raw, str):
        return
    candidate = raw.strip()
    if "@" not in candidate:
        return
    lower = candidate.lower()
    if lower.endswith(IGNORED_EMAIL_SUFFIXES):
        return
    if not EMAIL_RE.fullmatch(candidate):
        return
    if lower not in seen:
        seen.add(lower)
        target.append(candidate)


def read_chromium_profile_metadata(
    profile_dir: str,
    cache_entry: dict[str, Any] | None,
    deep_email_scan: bool,
) -> tuple[str, str, list[str]]:
    """Extract display name, gaia name, and all signed-in emails for one Chromium profile."""
    cache = cache_entry if isinstance(cache_entry, dict) else {}
    folder = os.path.basename(profile_dir)
    display_name = str(cache.get("name") or "").strip()
    gaia_name = str(cache.get("gaia_name") or "").strip()

    emails: list[str] = []
    seen: set[str] = set()
    add_unique_email(emails, seen, cache.get("user_name"))

    prefs_path = os.path.join(profile_dir, "Preferences")
    raw_prefs = ""
    if os.path.isfile(prefs_path):
        try:
            with open(prefs_path, "r", encoding="utf-8", errors="replace") as fh:
                raw_prefs = fh.read()
            prefs = json.loads(raw_prefs)
        except Exception:
            prefs = {}
        if isinstance(prefs, dict):
            prof_obj = prefs.get("profile")
            if isinstance(prof_obj, dict) and not display_name:
                display_name = str(prof_obj.get("name") or "").strip()

            account_info = prefs.get("account_info")
            if isinstance(account_info, list):
                for acc in account_info:
                    if not isinstance(acc, dict):
                        continue
                    add_unique_email(emails, seen, acc.get("email"))
                    if not gaia_name and isinstance(acc.get("full_name"), str):
                        gaia_name = acc["full_name"].strip()

            google_services = prefs.get("google", {}).get("services", {})
            if isinstance(google_services, dict):
                add_unique_email(emails, seen, google_services.get("username"))
                add_unique_email(emails, seen, google_services.get("last_username"))

        if deep_email_scan and not emails and raw_prefs:
            for found in EMAIL_RE.findall(raw_prefs):
                add_unique_email(emails, seen, found)

    if deep_email_scan and not emails:
        _extract_sqlite_fallback_emails(profile_dir, emails, seen)

    if not display_name:
        display_name = gaia_name or folder
    return display_name, gaia_name, emails


def _read_sqlite_first_column(db_path: str, query: str) -> list[str]:
    """Safely copy a possibly locked Chromium SQLite DB to temp and read column 0."""
    if not os.path.isfile(db_path):
        return []
    tmp_dir = tempfile.mkdtemp(prefix="bpsq_")
    try:
        tmp_db = os.path.join(tmp_dir, "db.sqlite")
        for ext in ("", "-wal", "-shm"):
            src = db_path + ext
            if os.path.isfile(src):
                try:
                    shutil.copy2(src, tmp_db + ext)
                except OSError:
                    if ext == "":
                        return []
        conn = sqlite3.connect(tmp_db)
        try:
            rows = conn.execute(query).fetchall()
            return [str(r[0]) for r in rows if r and r[0]]
        finally:
            conn.close()
    except Exception:
        return []
    finally:
        shutil.rmtree(tmp_dir, ignore_errors=True)


def _extract_sqlite_fallback_emails(profile_dir: str, emails: list[str], seen: set[str]) -> None:
    """Fallback email detection for Edge/Brave/Vivaldi/Arc when browser sync is not enabled."""
    for val in _read_sqlite_first_column(
        os.path.join(profile_dir, "Login Data"),
        "SELECT DISTINCT username_value FROM logins WHERE username_value LIKE '%@%' LIMIT 20",
    ):
        add_unique_email(emails, seen, val)

    for val in _read_sqlite_first_column(
        os.path.join(profile_dir, "Web Data"),
        "SELECT DISTINCT value FROM autofill WHERE value LIKE '%@%' ORDER BY count DESC LIMIT 20",
    ):
        add_unique_email(emails, seen, val)

    if not emails:
        for title in _read_sqlite_first_column(
            os.path.join(profile_dir, "History"),
            "SELECT title FROM urls WHERE title LIKE '%@% - %Mail%' OR title LIKE '%@% - Gmail%' ORDER BY last_visit_time DESC LIMIT 10",
        ):
            for found in EMAIL_RE.findall(title):
                add_unique_email(emails, seen, found)


def read_firefox_signed_in_email(profile_dir: str) -> list[str]:
    """Read signed-in Firefox account email from signedInUser.json if present."""
    signed_in_path = os.path.join(profile_dir, "signedInUser.json")
    if not os.path.isfile(signed_in_path):
        return []
    emails: list[str] = []
    seen: set[str] = set()
    try:
        with open(signed_in_path, "r", encoding="utf-8", errors="replace") as fh:
            data = json.load(fh)
        if isinstance(data, dict):
            add_unique_email(emails, seen, data.get("accountData", {}).get("email"))
    except Exception:
        pass
    return emails


def collect_chromium_profiles(
    browser_key: str,
    cfg: dict[str, Any],
    rules: dict[str, Any],
) -> list[dict[str, Any]]:
    """Collect profile metadata for one Chromium-based browser."""
    user_data = cfg["user_data"]
    if not os.path.isdir(user_data):
        return []

    info_cache = read_chromium_info_cache(user_data)
    candidate_folders: set[str] = set()

    try:
        for entry_name in os.listdir(user_data):
            full_path = os.path.join(user_data, entry_name)
            if not os.path.isdir(full_path):
                continue
            if entry_name == "Default" or re.fullmatch(r"Profile \d+", entry_name) or entry_name in info_cache:
                candidate_folders.add(entry_name)
    except OSError:
        return []

    for cached_folder in info_cache:
        if os.path.isdir(os.path.join(user_data, cached_folder)):
            candidate_folders.add(cached_folder)

    ordered_folders = sorted(candidate_folders, key=folder_sort_key)

    def build_one(folder: str) -> dict[str, Any]:
        prof_dir = os.path.join(user_data, folder)
        display_name, gaia_name, emails = read_chromium_profile_metadata(
            prof_dir,
            info_cache.get(folder),
            bool(cfg.get("deep_email_scan")),
        )
        emails_str = ", ".join(emails)
        protected_reason = match_protected_reason(
            browser_key,
            {"folder": folder, "name": display_name, "emails": emails_str},
            rules,
            live_meta={"name": display_name, "gaia_name": gaia_name, "user_name": emails_str},
        )
        return _build_record(
            browser=browser_key,
            browser_label=cfg["label"],
            browser_short=cfg["short"],
            folder=folder,
            name=display_name,
            gaia_name=gaia_name,
            emails=emails,
            protected_reason=protected_reason,
        )

    if len(ordered_folders) <= 4:
        return [build_one(f) for f in ordered_folders]
    with ThreadPoolExecutor(max_workers=8) as pool:
        return list(pool.map(build_one, ordered_folders))


def collect_firefox_profiles(rules: dict[str, Any]) -> list[dict[str, Any]]:
    """Collect Firefox profile metadata from profiles.ini and Profile Groups SQLite."""
    ini_entries = read_firefox_profiles_ini()
    group_names = read_firefox_profile_group_names()
    seen_folders: set[str] = set()
    records: list[dict[str, Any]] = []

    def add_fx_record(folder: str, prof_path: str, ini_name: str | None) -> None:
        if not os.path.isdir(prof_path) or folder in seen_folders:
            return
        seen_folders.add(folder)
        display_name = group_names.get(folder) or ini_name or folder
        emails = read_firefox_signed_in_email(prof_path)
        emails_str = ", ".join(emails)
        protected_reason = match_protected_reason(
            "firefox",
            {"folder": folder, "name": display_name, "emails": emails_str},
            rules,
            live_meta=display_name,
        )
        records.append(
            _build_record(
                browser="firefox",
                browser_label="Mozilla Firefox",
                browser_short="Firefox",
                folder=folder,
                name=display_name,
                gaia_name="",
                emails=emails,
                protected_reason=protected_reason,
                firefox_ini_name=ini_name,
                firefox_path=prof_path,
            )
        )

    for entry in ini_entries:
        add_fx_record(entry["folder"], entry["path"], entry["ini_name"])

    profiles_root = os.path.join(FIREFOX_ROAMING, "Profiles")
    if os.path.isdir(profiles_root):
        try:
            for folder in sorted(os.listdir(profiles_root)):
                add_fx_record(folder, os.path.join(profiles_root, folder), None)
        except OSError:
            pass

    return records


def _build_record(
    *,
    browser: str,
    browser_label: str,
    browser_short: str,
    folder: str,
    name: str,
    gaia_name: str,
    emails: list[str],
    protected_reason: str | None,
    firefox_ini_name: str | None = None,
    firefox_path: str | None = None,
) -> dict[str, Any]:
    emails_display = "  |  ".join(emails) if emails else "-"
    blob_parts = [
        browser,
        browser_short,
        browser_label,
        folder,
        name,
        gaia_name,
        " ".join(emails),
        firefox_ini_name or "",
    ]
    return {
        "browser": browser,
        "browser_label": browser_label,
        "browser_short": browser_short,
        "folder": folder,
        "name": name,
        "gaia_name": gaia_name,
        "emails": emails,
        "emails_display": emails_display,
        "primary_email": emails[0] if emails else "",
        "firefox_ini_name": firefox_ini_name,
        "firefox_path": firefox_path,
        "protected": bool(protected_reason),
        "protected_reason": protected_reason or "",
        "search_blob": normalize_text(" ".join(p for p in blob_parts if p)),
        "emails_norm": [normalize_text(e) for e in emails],
        "name_norm": normalize_text(name),
        "folder_norm": normalize_text(folder),
    }


def collect_all_profiles(
    browsers: list[str] | None = None,
    protected_file: str | None = None,
) -> list[dict[str, Any]]:
    """Scan local browser profiles quickly using metadata files only."""
    selected = browsers or ALL_BROWSER_KEYS
    rules = load_protected_rules(protected_file or DEFAULT_PROTECTED_FILE)
    chromium_cfg = get_chromium_config()

    profiles: list[dict[str, Any]] = []
    for key in selected:
        if key in CHROMIUM_KEYS:
            profiles.extend(collect_chromium_profiles(key, chromium_cfg[key], rules))
        elif key == "firefox":
            profiles.extend(collect_firefox_profiles(rules))
    return profiles


def score_record(rec: dict[str, Any], tokens: list[str]) -> tuple[int, int, int, tuple[int, int, str]]:
    """Rank matches so exact folder, email prefix, and display name hits come first."""
    best_tier = 4
    first_token = tokens[0]
    joined = " ".join(tokens)

    if rec["folder_norm"] == joined or rec["folder_norm"] == first_token:
        best_tier = 0
    elif any(em == joined or em.startswith(first_token) for em in rec["emails_norm"]):
        best_tier = 1
    elif any(all(tok in em for tok in tokens) for em in rec["emails_norm"]):
        best_tier = 2
    elif rec["name_norm"].startswith(first_token) or all(tok in rec["name_norm"] for tok in tokens):
        best_tier = 3

    browser_order = ALL_BROWSER_KEYS.index(rec["browser"]) if rec["browser"] in ALL_BROWSER_KEYS else 99
    protected_rank = 0 if rec["protected"] else 1
    return (best_tier, browser_order, protected_rank, folder_sort_key(rec["folder"]))


def filter_profiles(
    profiles: list[dict[str, Any]],
    query: str = "",
    browser_filter: str = "all",
) -> list[dict[str, Any]]:
    """Filter and sort profiles by browser chip and accent-insensitive tokens."""
    pool = [p for p in profiles if browser_filter == "all" or p["browser"] == browser_filter]
    tokens = [tok for tok in normalize_text(query).split() if tok]
    if not tokens:
        return pool
    matched = [p for p in pool if all(tok in p["search_blob"] for tok in tokens)]
    matched.sort(key=lambda rec: score_record(rec, tokens))
    return matched


def launch_record(rec: dict[str, Any], dry_run: bool = False) -> tuple[list[str], str]:
    """Build or run the clean native launch command for a profile record."""
    kwargs = {
        "folder": rec["folder"],
        "firefox_profile_name": rec.get("firefox_ini_name"),
        "firefox_profile_path": rec.get("firefox_path"),
    }
    if dry_run:
        return build_launch_command(rec["browser"], **kwargs)
    return launch_browser_profile(rec["browser"], **kwargs)


def resolve_asset(rel_path: str) -> str | None:
    """Find a bundled PyInstaller resource or repository asset if it exists."""
    roots: list[str] = []
    meipass = getattr(sys, "_MEIPASS", None)
    if meipass:
        roots.append(str(meipass))
    roots.append(os.path.dirname(SCRIPT_DIR))
    roots.append(REPO_ROOT)
    for base in roots:
        candidate = os.path.join(base, rel_path)
        if os.path.isfile(candidate):
            return candidate
    return None


def setup_windows_dpi_and_app_id() -> None:
    """Set crisp high-DPI scaling and Windows Taskbar AppUserModelID."""
    if sys.platform != "win32":
        return
    try:
        ctypes.windll.shell32.SetCurrentProcessExplicitAppUserModelID(APP_USER_MODEL_ID)
    except Exception:
        pass
    try:
        ctypes.windll.shcore.SetProcessDpiAwareness(1)
    except Exception:
        try:
            ctypes.windll.user32.SetProcessDPIAware()
        except Exception:
            pass


def print_matches_table(matches: list[dict[str, Any]]) -> None:
    """Render profile search results neatly to stdout."""
    if not matches:
        print("Không tìm thấy profile nào khớp.")
        return
    print(f"Tìm thấy {len(matches)} profile:")
    for idx, rec in enumerate(matches, start=1):
        badge = " [GIỮ]" if rec["protected"] else ""
        print(
            f"{idx:>3}. {rec['browser_short']:<8} | {rec['folder']:<14} | "
            f"{rec['name']}{badge} | {rec['emails_display']}"
        )


def run_cli(args: argparse.Namespace) -> int:
    """Execute CLI search, create, or open modes."""
    configure_windows_stdout()

    if args.new_chrome:
        cmd, label, folder = create_new_chrome_profile(dry_run=args.dry_run)
        prefix = "[DRY-RUN] " if args.dry_run else ""
        print(f"{prefix}Tạo & mở {label} mới | {folder}")
        print(f"Lệnh: {cmd}")
        return 0

    profiles = collect_all_profiles(browsers=args.browsers, protected_file=args.protected_file)

    if args.open_query is not None:
        query = args.open_query.strip()
        matches = filter_profiles(profiles, query=query)
        if not matches:
            print(f"[ERR] Không tìm thấy profile nào khớp với '{query}'.")
            return 1

        chosen: dict[str, Any] | None = None
        if len(matches) == 1:
            chosen = matches[0]
        else:
            q_norm = normalize_text(query)
            exact_folder = [m for m in matches if m["folder_norm"] == q_norm]
            exact_email = [m for m in matches if q_norm in m["emails_norm"]]
            if len(exact_folder) == 1:
                chosen = exact_folder[0]
            elif len(exact_email) == 1:
                chosen = exact_email[0]

        if chosen is None:
            print_matches_table(matches)
            if sys.stdin is not None and sys.stdin.isatty():
                raw = input("\nNhập số thứ tự để mở (Enter để hủy): ").strip()
                if not raw:
                    return 0
                if not raw.isdigit() or not (1 <= int(raw) <= len(matches)):
                    print("[ERR] Số thứ tự không hợp lệ.")
                    return 1
                chosen = matches[int(raw) - 1]
            else:
                print("\nCó nhiều profile khớp. Hãy nhập từ khóa cụ thể hơn (vd: 'chrome Profile 178' hoặc email đầy đủ).")
                return 2

        cmd, label = launch_record(chosen, dry_run=args.dry_run)
        prefix = "[DRY-RUN] " if args.dry_run else ""
        print(f"{prefix}Mở {label} | {chosen['folder']} | {chosen['name']}")
        print(f"Lệnh: {cmd}")
        return 0

    matches = filter_profiles(profiles, query=args.search or "")
    if args.json_output:
        clean = [
            {
                "browser": m["browser"],
                "browser_label": m["browser_label"],
                "folder": m["folder"],
                "name": m["name"],
                "emails": m["emails"],
                "protected": m["protected"],
                "protected_reason": m["protected_reason"],
            }
            for m in matches
        ]
        print(json.dumps(clean, ensure_ascii=False, indent=2))
    else:
        print_matches_table(matches)
    return 0


def launch_gui(browsers: list[str] | None = None, protected_file: str | None = None, initial_query: str = "") -> int:
    """Start the Tkinter fast search-and-launch desktop window."""
    setup_windows_dpi_and_app_id()
    import tkinter as tk
    from tkinter import font as tkfont
    from tkinter import messagebox, ttk

    class ProfileFinderApp:
        """Desktop search-and-launch UI for local browser profiles."""

        def __init__(self, root: tk.Tk) -> None:
            self.root = root
            self.browsers = browsers
            self.protected_file = protected_file
            self.all_profiles: list[dict[str, Any]] = []
            self.filtered_profiles: list[dict[str, Any]] = []
            self.item_to_record: dict[str, dict[str, Any]] = {}
            self.browser_filter = tk.StringVar(value="all")
            self.query_var = tk.StringVar(value=initial_query)
            self.close_after_open = tk.BooleanVar(value=True)
            self.scan_seconds = 0.0
            self._filter_buttons: dict[str, ttk.Button] = {}
            self._after_id: str | None = None
            self._loading = False
            self._next_chrome_reserved = 0

            self._configure_window()
            self._configure_styles()
            self._build_layout()
            self._focus_search_initial()
            self.root.after(10, lambda: self.reload_profiles(initial=True))

        def _configure_window(self) -> None:
            self.root.title("Mở Nhanh Profile Trình Duyệt")
            width, height = 940, 580
            screen_w = self.root.winfo_screenwidth()
            screen_h = self.root.winfo_screenheight()
            pos_x = max(0, (screen_w - width) // 2)
            pos_y = max(0, (screen_h - height) // 3)
            self.root.geometry(f"{width}x{height}+{pos_x}+{pos_y}")
            self.root.minsize(760, 440)
            self.root.configure(bg="#F5F7FA")

            icon_path = resolve_asset(os.path.join("assets", "open-profile.ico"))
            if icon_path:
                try:
                    self.root.iconbitmap(icon_path)
                except Exception:
                    pass

        def _configure_styles(self) -> None:
            style = ttk.Style(self.root)
            try:
                style.theme_use("vista")
            except tk.TclError:
                style.theme_use("clam")

            style.configure("App.TFrame", background="#F5F7FA")
            style.configure("Card.TFrame", background="#FFFFFF")
            style.configure("Title.TLabel", background="#F5F7FA", foreground="#111827", font=("Segoe UI", 13, "bold"))
            style.configure("Meta.TLabel", background="#F5F7FA", foreground="#4B5563", font=("Segoe UI", 9))
            style.configure("Hint.TLabel", background="#F5F7FA", foreground="#6B7280", font=("Segoe UI", 9))
            style.configure("DetailTitle.TLabel", background="#FFFFFF", foreground="#111827", font=("Segoe UI", 10, "bold"))
            style.configure("DetailSub.TLabel", background="#FFFFFF", foreground="#374151", font=("Segoe UI", 9))
            style.configure("App.TCheckbutton", background="#F5F7FA", foreground="#1F2937", font=("Segoe UI", 9))
            style.configure("Filter.TButton", font=("Segoe UI", 9), padding=(8, 4))
            style.configure("ActiveFilter.TButton", font=("Segoe UI", 9, "bold"), padding=(8, 4))
            style.configure("Primary.TButton", font=("Segoe UI", 9, "bold"), padding=(14, 6))
            style.configure("Secondary.TButton", font=("Segoe UI", 9), padding=(10, 6))
            row_font = tkfont.Font(root=self.root, family="Segoe UI", size=9)
            row_height = max(26, row_font.metrics("linespace") + 10)
            style.configure(
                "Profiles.Treeview",
                font=("Segoe UI", 9),
                rowheight=row_height,
                background="#FFFFFF",
                fieldbackground="#FFFFFF",
                foreground="#111827",
                borderwidth=0,
            )
            style.configure(
                "Profiles.Treeview.Heading",
                font=("Segoe UI", 9, "bold"),
                background="#EDF2F7",
                foreground="#1F2937",
                padding=(6, 5),
            )
            style.map(
                "Profiles.Treeview",
                background=[("selected", "#DBEAFE")],
                foreground=[("selected", "#1E3A8A")],
            )

        def _build_layout(self) -> None:
            outer = ttk.Frame(self.root, style="App.TFrame", padding=(14, 12, 14, 10))
            outer.pack(fill=tk.BOTH, expand=True)

            header = ttk.Frame(outer, style="App.TFrame")
            header.pack(fill=tk.X)
            ttk.Label(header, text="Tìm & Mở Profile Trình Duyệt", style="Title.TLabel").pack(side=tk.LEFT)
            self.count_label = ttk.Label(header, text="Đang tải...", style="Meta.TLabel")
            self.count_label.pack(side=tk.RIGHT, pady=(4, 0))

            search_row = ttk.Frame(outer, style="App.TFrame", padding=(0, 10, 0, 6))
            search_row.pack(fill=tk.X)

            search_box = tk.Frame(search_row, bg="#FFFFFF", highlightbackground="#CBD5E1", highlightcolor="#2563EB", highlightthickness=1, bd=0)
            search_box.pack(side=tk.LEFT, fill=tk.X, expand=True)

            self.search_entry = tk.Entry(
                search_box,
                textvariable=self.query_var,
                font=("Segoe UI", 11),
                bg="#FFFFFF",
                fg="#111827",
                insertbackground="#111827",
                relief=tk.FLAT,
                bd=6,
            )
            self.search_entry.pack(side=tk.LEFT, fill=tk.X, expand=True)

            clear_btn = tk.Button(
                search_box,
                text="✕",
                command=self.clear_query,
                font=("Segoe UI", 9),
                bg="#FFFFFF",
                fg="#6B7280",
                activebackground="#F3F4F6",
                relief=tk.FLAT,
                bd=0,
                padx=8,
                cursor="hand2",
            )
            clear_btn.pack(side=tk.RIGHT, fill=tk.Y)

            self.filter_bar = ttk.Frame(outer, style="App.TFrame", padding=(0, 0, 0, 8))
            self.filter_bar.pack(fill=tk.X)

            table_frame = tk.Frame(outer, bg="#FFFFFF", highlightbackground="#D1D5DB", highlightthickness=1)
            table_frame.pack(fill=tk.BOTH, expand=True)

            columns = ("browser", "folder", "name", "email", "guard")
            self.tree = ttk.Treeview(
                table_frame,
                columns=columns,
                show="headings",
                selectmode="browse",
                style="Profiles.Treeview",
            )
            self.tree.heading("browser", text="Trình duyệt", anchor=tk.W)
            self.tree.heading("folder", text="Thư mục", anchor=tk.W)
            self.tree.heading("name", text="Tên hiển thị", anchor=tk.W)
            self.tree.heading("email", text="Email (chính & mail phụ đã đăng nhập)", anchor=tk.W)
            self.tree.heading("guard", text="Bảo vệ", anchor=tk.CENTER)

            self.tree.column("browser", width=82, minwidth=72, stretch=False)
            self.tree.column("folder", width=112, minwidth=85, stretch=False)
            self.tree.column("name", width=190, minwidth=120, stretch=False)
            self.tree.column("email", width=445, minwidth=220, stretch=True)
            self.tree.column("guard", width=72, minwidth=64, anchor=tk.CENTER, stretch=False)

            y_scroll = ttk.Scrollbar(table_frame, orient=tk.VERTICAL, command=self.tree.yview)
            self.tree.configure(yscrollcommand=y_scroll.set)
            self.tree.pack(side=tk.LEFT, fill=tk.BOTH, expand=True)
            y_scroll.pack(side=tk.RIGHT, fill=tk.Y)

            self.tree.tag_configure("odd", background="#FFFFFF")
            self.tree.tag_configure("even", background="#F8FAFC")
            self.tree.tag_configure("protected", foreground="#0F5132")

            detail_card = tk.Frame(outer, bg="#FFFFFF", highlightbackground="#D1D5DB", highlightthickness=1, padx=10, pady=8)
            detail_card.pack(fill=tk.X, pady=(8, 8))

            self.detail_title = ttk.Label(detail_card, text="Chọn một profile để xem đầy đủ email và mở", style="DetailTitle.TLabel")
            self.detail_title.pack(fill=tk.X)
            self.detail_emails = ttk.Label(detail_card, text="Gõ email, tên profile (không cần dấu) hoặc số Profile để lọc ngay.", style="DetailSub.TLabel", wraplength=890)
            self.detail_emails.pack(fill=tk.X, pady=(2, 0))

            actions = ttk.Frame(outer, style="App.TFrame")
            actions.pack(fill=tk.X)

            self.open_btn = ttk.Button(actions, text="Mở Profile (Enter)", style="Primary.TButton", command=lambda: self.open_selected(force_keep=False))
            self.open_btn.pack(side=tk.LEFT)

            self.copy_btn = ttk.Button(actions, text="Copy Email", style="Secondary.TButton", command=self.copy_selected_email)
            self.copy_btn.pack(side=tk.LEFT, padx=(8, 0))

            self.reload_btn = ttk.Button(actions, text="Tải lại (F5)", style="Secondary.TButton", command=lambda: self.reload_profiles(initial=False))
            self.reload_btn.pack(side=tk.LEFT, padx=(8, 0))

            self.new_chrome_btn = ttk.Button(actions, text="+ Tạo Chrome mới (Ctrl+N)", style="Secondary.TButton", command=lambda: self.create_chrome_profile(force_keep=False))
            self.new_chrome_btn.pack(side=tk.LEFT, padx=(8, 0))

            self.keep_check = ttk.Checkbutton(
                actions,
                text="Tự đóng cửa sổ sau khi mở",
                variable=self.close_after_open,
                style="App.TCheckbutton",
            )
            self.keep_check.pack(side=tk.RIGHT)

            self.status_bar = ttk.Label(
                outer,
                text="Enter: Mở ngay  •  Shift+Enter: Mở & giữ  •  Ctrl+N: Tạo Chrome mới  •  Ctrl+C: Copy email  •  Esc: Xóa / Thoát",
                style="Hint.TLabel",
            )
            self.status_bar.pack(fill=tk.X, pady=(6, 0))

            self._bind_events()

        def _bind_events(self) -> None:
            self.query_var.trace_add("write", lambda *_: self._schedule_filter())
            self.tree.bind("<<TreeviewSelect>>", lambda *_: self._update_detail_panel())
            self.tree.bind("<Double-1>", self._on_tree_double_click)
            self.tree.bind("<Return>", lambda _e: self.open_selected(force_keep=False))
            self.tree.bind("<Shift-Return>", lambda _e: self.open_selected(force_keep=True))

            self.search_entry.bind("<Up>", lambda _e: self._move_selection(-1))
            self.search_entry.bind("<Down>", lambda _e: self._move_selection(1))
            self.search_entry.bind("<Prior>", lambda _e: self._move_selection(-10))
            self.search_entry.bind("<Next>", lambda _e: self._move_selection(10))
            self.search_entry.bind("<Return>", lambda _e: self.open_selected(force_keep=False))
            self.search_entry.bind("<Shift-Return>", lambda _e: self.open_selected(force_keep=True))

            self.root.bind("<F5>", lambda _e: self.reload_profiles(initial=False))
            self.root.bind("<Control-n>", lambda _e: self.create_chrome_profile(force_keep=False))
            self.root.bind("<Control-N>", lambda _e: self.create_chrome_profile(force_keep=True))
            self.root.bind("<Control-f>", lambda _e: self._focus_search())
            self.root.bind("<Control-l>", lambda _e: self._focus_search())
            self.root.bind("<Control-c>", self._on_ctrl_c)
            self.root.bind("<Escape>", self._on_escape)

        def _focus_search(self) -> str:
            self.search_entry.focus_set()
            self.search_entry.selection_range(0, tk.END)
            return "break"

        def _on_ctrl_c(self, event: tk.Event) -> str | None:
            if event.widget is self.search_entry:
                try:
                    if self.search_entry.selection_present():
                        return None
                except tk.TclError:
                    pass
            self.copy_selected_email()
            return "break"

        def _on_escape(self, _event: tk.Event) -> str:
            if self.query_var.get().strip():
                self.clear_query()
            else:
                self.root.destroy()
            return "break"

        def clear_query(self) -> None:
            self.query_var.set("")
            self.search_entry.focus_set()

        def _rebuild_filter_chips(self) -> None:
            for child in self.filter_bar.winfo_children():
                child.destroy()
            self._filter_buttons.clear()

            counts: dict[str, int] = {}
            for rec in self.all_profiles:
                counts[rec["browser"]] = counts.get(rec["browser"], 0) + 1

            options: list[tuple[str, str]] = [("all", f"Tất cả ({len(self.all_profiles)})")]
            label_map = {
                "chrome": "Chrome",
                "edge": "Edge",
                "brave": "Brave",
                "vivaldi": "Vivaldi",
                "arc": "Arc",
                "firefox": "Firefox",
            }
            for key in ALL_BROWSER_KEYS:
                if counts.get(key, 0) > 0:
                    options.append((key, f"{label_map[key]} ({counts[key]})"))

            for key, text in options:
                btn = ttk.Button(
                    self.filter_bar,
                    text=text,
                    command=lambda k=key: self._set_browser_filter(k),
                    style="ActiveFilter.TButton" if self.browser_filter.get() == key else "Filter.TButton",
                )
                btn.pack(side=tk.LEFT, padx=(0, 6))
                self._filter_buttons[key] = btn

        def _set_browser_filter(self, browser_key: str) -> None:
            self.browser_filter.set(browser_key)
            for key, btn in self._filter_buttons.items():
                btn.configure(style="ActiveFilter.TButton" if key == browser_key else "Filter.TButton")
            self.apply_filter()
            self.search_entry.focus_set()

        def reload_profiles(self, initial: bool = False) -> None:
            if self._loading:
                return
            self._loading = True
            self.count_label.configure(text="Đang tải...")
            self.reload_btn.state(["disabled"])
            start = time.perf_counter()

            def worker() -> None:
                loaded = collect_all_profiles(browsers=self.browsers, protected_file=self.protected_file)
                elapsed = time.perf_counter() - start
                try:
                    self.root.after(0, lambda: self._finish_reload(loaded, elapsed, initial))
                except tk.TclError:
                    pass

            threading.Thread(target=worker, daemon=True).start()

        def _finish_reload(self, loaded: list[dict[str, Any]], elapsed: float, initial: bool) -> None:
            self.all_profiles = loaded
            self.scan_seconds = elapsed
            self._loading = False
            self.reload_btn.state(["!disabled"])
            self._rebuild_filter_chips()
            self.apply_filter()
            if initial:
                self.search_entry.focus_set()

        def _focus_search_initial(self) -> None:
            self.root.lift()
            try:
                self.root.focus_force()
            except tk.TclError:
                pass
            self.search_entry.focus_set()

        def _schedule_filter(self) -> None:
            if self._after_id is not None:
                self.root.after_cancel(self._after_id)
            self._after_id = self.root.after(25, self.apply_filter)

        def apply_filter(self) -> None:
            self._after_id = None
            self.filtered_profiles = filter_profiles(
                self.all_profiles,
                query=self.query_var.get(),
                browser_filter=self.browser_filter.get(),
            )
            self.tree.delete(*self.tree.get_children())
            self.item_to_record.clear()

            for idx, rec in enumerate(self.filtered_profiles):
                tags = ["even" if idx % 2 else "odd"]
                guard_text = "GIỮ" if rec["protected"] else ""
                if rec["protected"]:
                    tags.append("protected")
                item_id = self.tree.insert(
                    "",
                    tk.END,
                    values=(
                        rec["browser_short"],
                        rec["folder"],
                        rec["name"],
                        rec["emails_display"],
                        guard_text,
                    ),
                    tags=tuple(tags),
                )
                self.item_to_record[item_id] = rec

            self.count_label.configure(
                text=f"Hiển thị {len(self.filtered_profiles)} / {len(self.all_profiles)} profile ({self.scan_seconds:.2f}s)"
            )
            children = self.tree.get_children()
            if children:
                self.tree.selection_set(children[0])
                self.tree.focus(children[0])
                self.tree.see(children[0])
            self._update_detail_panel()

        def _get_selected_record(self) -> dict[str, Any] | None:
            sel = self.tree.selection()
            if not sel:
                return None
            return self.item_to_record.get(sel[0])

        def _move_selection(self, delta: int) -> str:
            children = self.tree.get_children()
            if not children:
                return "break"
            sel = self.tree.selection()
            cur_idx = children.index(sel[0]) if sel and sel[0] in children else 0
            new_idx = max(0, min(len(children) - 1, cur_idx + delta))
            target = children[new_idx]
            self.tree.selection_set(target)
            self.tree.focus(target)
            self.tree.see(target)
            self._update_detail_panel()
            return "break"

        def _update_detail_panel(self) -> None:
            rec = self._get_selected_record()
            if not rec:
                self.detail_title.configure(text="Không có profile nào khớp với từ khóa hiện tại")
                self.detail_emails.configure(text="Hãy thử rút gọn từ khóa hoặc chuyển bộ lọc sang 'Tất cả'.")
                self.open_btn.state(["disabled"])
                self.copy_btn.state(["disabled"])
                return

            guard = f"  •  [BẢO VỆ: {rec['protected_reason']}]" if rec["protected"] else ""
            self.detail_title.configure(
                text=f"{rec['browser_label']}  |  {rec['folder']}  |  {rec['name']}{guard}"
            )
            email_text = ", ".join(rec["emails"]) if rec["emails"] else "(Chưa phát hiện email đăng nhập trong profile này)"
            try:
                cmd, _ = build_launch_command(
                    rec["browser"],
                    folder=rec["folder"],
                    firefox_profile_name=rec.get("firefox_ini_name"),
                    firefox_profile_path=rec.get("firefox_path"),
                )
                cmd_preview = " ".join(f'"{part}"' if " " in part else part for part in cmd)
            except Exception as exc:
                cmd_preview = f"(Không dựng được lệnh mở: {exc})"
            self.detail_emails.configure(text=f"Email: {email_text}\nLệnh mở: {cmd_preview}")

            self.open_btn.state(["!disabled"])
            if rec["emails"]:
                self.copy_btn.state(["!disabled"])
            else:
                self.copy_btn.state(["disabled"])

        def _on_tree_double_click(self, event: tk.Event) -> None:
            if self.tree.identify_region(event.x, event.y) not in ("cell", "tree"):
                return
            self.open_selected(force_keep=False)

        def copy_selected_email(self) -> None:
            rec = self._get_selected_record()
            if not rec or not rec["emails"]:
                self.status_bar.configure(text="Profile đang chọn chưa có email để copy.")
                return
            text = rec["primary_email"]
            self.root.clipboard_clear()
            self.root.clipboard_append(text)
            self.status_bar.configure(text=f"Đã copy email: {text}")

        def open_selected(self, force_keep: bool = False) -> None:
            rec = self._get_selected_record()
            if not rec:
                return
            try:
                _, label = launch_record(rec, dry_run=False)
            except Exception as exc:
                messagebox.showerror("Không thể mở profile", str(exc), parent=self.root)
                return

            if self.close_after_open.get() and not force_keep:
                self.root.destroy()
            else:
                self.status_bar.configure(text=f"Đã mở {label} ({rec['folder']} - {rec['name']}).")

        def create_chrome_profile(self, force_keep: bool = False) -> None:
            try:
                _, label, folder = create_new_chrome_profile(
                    dry_run=False,
                    min_reserved=self._next_chrome_reserved,
                )
            except Exception as exc:
                messagebox.showerror("Không thể tạo profile Chrome mới", str(exc), parent=self.root)
                return

            m = re.fullmatch(r"Profile (\d+)", folder)
            if m:
                self._next_chrome_reserved = int(m.group(1)) + 1

            if self.close_after_open.get() and not force_keep:
                self.root.destroy()
            else:
                self.status_bar.configure(text=f"Đã tạo & mở {label} mới ({folder}). Đang cập nhật danh sách...")
                self.root.after(1400, lambda: self.reload_profiles(initial=False))

    root = tk.Tk()
    ProfileFinderApp(root)
    root.mainloop()
    return 0


def parse_args(argv: list[str] | None = None) -> argparse.Namespace:
    parser = argparse.ArgumentParser(
        description="Tìm nhanh profile trình duyệt theo email/tên và mở bằng trình duyệt bình thường."
    )
    parser.add_argument("--search", type=str, default=None, help="Tìm trên terminal theo email, tên profile hoặc thư mục.")
    parser.add_argument("--open", dest="open_query", type=str, default=None, help="Mở nhanh profile khớp trên terminal.")
    parser.add_argument(
        "--browsers",
        nargs="+",
        choices=ALL_BROWSER_KEYS,
        default=ALL_BROWSER_KEYS,
        help="Giới hạn trình duyệt cần quét (mặc định: tất cả).",
    )
    parser.add_argument(
        "--protected-file",
        default=DEFAULT_PROTECTED_FILE,
        help=f"File quy tắc bảo vệ (mặc định: {DEFAULT_PROTECTED_FILE}).",
    )
    parser.add_argument("--json", dest="json_output", action="store_true", help="Xuất JSON khi dùng --search.")
    parser.add_argument("--dry-run", action="store_true", help="Chỉ in lệnh mở profile khi dùng --open hoặc --new-chrome, không mở thật.")
    parser.add_argument("--new-chrome", action="store_true", help="Tạo và mở một profile Google Chrome mới tinh.")
    parser.add_argument("--gui", action="store_true", help="Mở giao diện tìm & mở nhanh (mặc định nếu không truyền --search/--open/--new-chrome).")
    return parser.parse_args(argv)


def main(argv: list[str] | None = None) -> int:
    args = parse_args(argv)
    if args.new_chrome or args.search is not None or args.open_query is not None:
        return run_cli(args)
    return launch_gui(browsers=args.browsers, protected_file=args.protected_file)


if __name__ == "__main__":
    raise SystemExit(main())
