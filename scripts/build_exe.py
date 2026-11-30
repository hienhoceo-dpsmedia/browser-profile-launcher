#!/usr/bin/env python3
"""
Generate assets/open-profile.ico and compile standalone open-profile.exe
at repository root so it can be pinned directly to the Windows Taskbar.

Defaults to compiling the native C# WinForms launcher via Windows' built-in
.NET Framework csc.exe (~60 KB, instant startup without temp extraction).
Pass --pyinstaller only if you explicitly need the Python bundle fallback.
"""

from __future__ import annotations

import argparse
import os
import shutil
import subprocess
import sys

SCRIPT_DIR = os.path.dirname(os.path.abspath(__file__))
REPO_ROOT = os.path.dirname(SCRIPT_DIR)
ASSETS_DIR = os.path.join(REPO_ROOT, "assets")
ICON_PATH = os.path.join(ASSETS_DIR, "open-profile.ico")
CS_SOURCES = [
    os.path.join(SCRIPT_DIR, "win", "OpenProfileLauncher.cs"),
    os.path.join(SCRIPT_DIR, "win", "MainForm.cs"),
]
MANIFEST_PATH = os.path.join(SCRIPT_DIR, "win", "app.manifest")

CSC_CANDIDATES = [
    os.path.expandvars(r"%WINDIR%\Microsoft.NET\Framework64\v4.0.30319\csc.exe"),
    os.path.expandvars(r"%WINDIR%\Microsoft.NET\Framework\v4.0.30319\csc.exe"),
]

EXCLUDED_MODULES = [
    "PIL",
    "numpy",
    "pandas",
    "matplotlib",
    "scipy",
    "torch",
    "tensorflow",
    "cv2",
    "sklearn",
    "IPython",
    "jupyter",
    "notebook",
    "pytest",
    "PyQt5",
    "PyQt6",
    "PySide2",
    "PySide6",
    "wx",
    "setuptools",
    "pip",
]


def generate_icon(path: str) -> None:
    """Create a crisp multi-resolution Windows .ico badge with Pillow."""
    from PIL import Image, ImageDraw

    os.makedirs(os.path.dirname(path), exist_ok=True)
    size = 512
    img = Image.new("RGBA", (size, size), (0, 0, 0, 0))
    draw = ImageDraw.Draw(img)

    # Rounded cobalt-blue background card with subtle inner edge.
    pad = 24
    radius = 108
    draw.rounded_rectangle(
        [pad, pad, size - pad, size - pad],
        radius=radius,
        fill=(37, 99, 235, 255),
    )
    draw.rounded_rectangle(
        [pad + 6, pad + 6, size - pad - 6, size - pad - 6],
        radius=radius - 6,
        outline=(147, 197, 253, 180),
        width=8,
    )

    # White profile head & shoulders silhouette (shifted slightly upper-left).
    head_cx, head_cy, head_r = 224, 178, 56
    draw.ellipse(
        [head_cx - head_r, head_cy - head_r, head_cx + head_r, head_cy + head_r],
        fill=(255, 255, 255, 255),
    )
    draw.chord(
        [114, 252, 334, 430],
        start=180,
        end=360,
        fill=(255, 255, 255, 255),
    )
    draw.rectangle([114, 340, 334, 378], fill=(255, 255, 255, 255))

    # Accent search magnifier badge at lower-right corner.
    lens_cx, lens_cy, outer_r = 352, 342, 74
    draw.ellipse(
        [lens_cx - outer_r - 12, lens_cy - outer_r - 12, lens_cx + outer_r + 12, lens_cy + outer_r + 12],
        fill=(30, 64, 175, 255),
    )
    draw.line(
        [(lens_cx + 42, lens_cy + 42), (lens_cx + 104, lens_cy + 104)],
        fill=(250, 204, 21, 255),
        width=30,
    )
    draw.ellipse(
        [lens_cx - outer_r, lens_cy - outer_r, lens_cx + outer_r, lens_cy + outer_r],
        fill=(37, 99, 235, 255),
        outline=(250, 204, 21, 255),
        width=22,
    )

    resized = img.resize((256, 256), Image.Resampling.LANCZOS)
    resized.save(
        path,
        format="ICO",
        sizes=[(16, 16), (24, 24), (32, 32), (48, 48), (64, 64), (128, 128), (256, 256)],
    )


def ensure_icon(force_regen: bool = False) -> None:
    """Create or reuse assets/open-profile.ico cleanly."""
    if os.path.isfile(ICON_PATH) and not force_regen:
        try:
            generate_icon(ICON_PATH)
            print(f"[OK] Đã tạo icon: {ICON_PATH}")
        except ImportError:
            print(f"[INFO] Dùng sẵn icon: {ICON_PATH}")
        return
    generate_icon(ICON_PATH)
    print(f"[OK] Đã tạo icon: {ICON_PATH}")


def find_csc() -> str | None:
    """Locate the built-in Windows .NET Framework C# compiler."""
    for path in CSC_CANDIDATES:
        if os.path.isfile(path):
            return path
    return shutil.which("csc")


def build_native_exe() -> int:
    """Compile scripts/win/OpenProfileLauncher.cs with csc.exe for instant startup."""
    csc = find_csc()
    if not csc:
        print("[ERR] Không tìm thấy csc.exe (.NET Framework 4.x).")
        return 1
    for src in CS_SOURCES:
        if not os.path.isfile(src):
            print(f"[ERR] Không thấy mã nguồn C#: {src}")
            return 1

    exe_path = os.path.join(REPO_ROOT, "open-profile.exe")
    platform = "x64" if "Framework64" in csc else "anycpu"
    cmd = [
        csc,
        "/nologo",
        "/target:winexe",
        f"/platform:{platform}",
        "/optimize+",
        f"/out:{exe_path}",
        f"/win32icon:{ICON_PATH}",
        "/r:System.dll",
        "/r:System.Core.dll",
        "/r:System.Drawing.dll",
        "/r:System.Windows.Forms.dll",
        "/r:System.Web.Extensions.dll",
    ]
    if os.path.isfile(MANIFEST_PATH):
        cmd.append(f"/win32manifest:{MANIFEST_PATH}")
    cmd.extend(CS_SOURCES)

    print("[INFO] Đang biên dịch native open-profile.exe bằng .NET csc.exe...")
    proc = subprocess.run(cmd, cwd=REPO_ROOT)
    if proc.returncode != 0:
        return proc.returncode

    if os.path.isfile(exe_path):
        size_kb = os.path.getsize(exe_path) / 1024
        print(f"[OK] Đã tạo xong: {exe_path} ({size_kb:.1f} KB)")
        return 0
    print("[ERR] Không thấy file open-profile.exe sau khi build.")
    return 1


def build_pyinstaller_exe() -> int:
    """Run PyInstaller --onefile --windowed fallback into open-profile.exe."""
    work_dir = os.path.join(REPO_ROOT, "build", "pyinstaller-open-profile")
    os.makedirs(work_dir, exist_ok=True)

    cmd = [
        sys.executable,
        "-m",
        "PyInstaller",
        "--noconfirm",
        "--clean",
        "--onefile",
        "--windowed",
        "--name",
        "open-profile",
        "--icon",
        ICON_PATH,
        "--add-data",
        f"{ICON_PATH};assets",
        "--paths",
        SCRIPT_DIR,
        "--distpath",
        REPO_ROOT,
        "--workpath",
        work_dir,
        "--specpath",
        work_dir,
    ]
    for mod in EXCLUDED_MODULES:
        cmd.extend(["--exclude-module", mod])
    cmd.append(os.path.join(SCRIPT_DIR, "open_profile.py"))

    print("[INFO] Đang đóng gói open-profile.exe bằng PyInstaller...")
    proc = subprocess.run(cmd, cwd=REPO_ROOT)
    if proc.returncode != 0:
        return proc.returncode

    build_root = os.path.join(REPO_ROOT, "build")
    if os.path.isdir(build_root):
        shutil.rmtree(build_root, ignore_errors=True)

    exe_path = os.path.join(REPO_ROOT, "open-profile.exe")
    if os.path.isfile(exe_path):
        size_mb = os.path.getsize(exe_path) / (1024 * 1024)
        print(f"[OK] Đã tạo xong: {exe_path} ({size_mb:.1f} MB)")
        return 0
    print("[ERR] Không thấy file open-profile.exe sau khi build.")
    return 1


def main(argv: list[str] | None = None) -> int:
    parser = argparse.ArgumentParser(description="Build standalone open-profile.exe.")
    parser.add_argument("--pyinstaller", action="store_true", help="Dùng PyInstaller thay cho bản native .NET csc.exe.")
    parser.add_argument("--regen-icon", action="store_true", help="Bắt buộc tạo lại assets/open-profile.ico bằng Pillow.")
    args = parser.parse_args(argv)

    ensure_icon(force_regen=args.regen_icon)
    if args.pyinstaller:
        return build_pyinstaller_exe()
    return build_native_exe()


if __name__ == "__main__":
    raise SystemExit(main())
