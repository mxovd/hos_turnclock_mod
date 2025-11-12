#!/usr/bin/env python3
"""Build and optionally install the Turnclock Mod for distribution."""

from __future__ import annotations

import argparse
import json
import shutil
import subprocess
from pathlib import Path


HEX_OF_STEEL_MOD_DIR = (
    Path.home()
    / ".var/app/com.valvesoftware.Steam/config/unity3d/War Frogs Studio/Hex of Steel/MODS"
)


def parse_args(argv: list[str] | None = None) -> argparse.Namespace:
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument(
        "-i",
        "--install",
        action="store_true",
        help="Deploy the freshly built Turnclock Mod into the Hex of Steel mods directory.",
    )
    return parser.parse_args(argv)


def run(command: list[str], *, cwd: Path) -> None:
    """Execute an external command and raise on failure."""
    subprocess.run(command, cwd=cwd, check=True)


def compute_package_dir(package_root: Path, mod_version: str) -> Path:
    prefix = f"Turnclock_Mod-v{mod_version}-"
    highest_index = 0

    if package_root.exists():
        for entry in package_root.iterdir():
            name = entry.name
            if not name.startswith(prefix):
                continue

            suffix = name[len(prefix):]
            if entry.is_file():
                suffix = suffix.split(".", 1)[0]

            if suffix.isdigit():
                highest_index = max(highest_index, int(suffix))

    next_index = highest_index + 1
    return package_root / f"{prefix}{next_index}"


def install_package(target_root: Path, install_dir: Path = HEX_OF_STEEL_MOD_DIR) -> Path:
    if not target_root.exists():
        raise SystemExit(f"Package folder not found at {target_root}")

    install_dir.mkdir(parents=True, exist_ok=True)
    install_target = install_dir / target_root.name

    if install_target.exists():
        shutil.rmtree(install_target)

    shutil.copytree(target_root, install_target)
    return install_target


def main(argv: list[str] | None = None) -> None:
    args = parse_args(argv)
    root = Path(__file__).resolve().parent.parent
    manifest_path = root / "Manifest.json"
    project_path = root / "TurnclockMod.csproj"
    output_dll = root / "output" / "net48" / "TurnclockMod.dll"
    package_root = root / "package"
    # assets_dir = root / "assets"
    # thumbnail_src = assets_dir / "Thumbnail.jpg"
    # ping_sound_src = assets_dir / "ping_1.ogg"

    if not manifest_path.exists():
        raise SystemExit(f"manifest.json not found at {manifest_path}")

    if not project_path.exists():
        raise SystemExit(f"Project file not found at {project_path}")

    with manifest_path.open(encoding="utf-8") as handle:
        manifest = json.load(handle)

    mod_version = manifest.get("modVersion", "0.0.0")

    package_root.mkdir(parents=True, exist_ok=True)

    package_dir = compute_package_dir(package_root, mod_version)
    target_root = package_dir / "Turnclock Mod"
    libraries_dir = target_root / "Libraries"
    # sounds_attack_dir = target_root / "Sounds" / "Attack"

    package_dir.mkdir(parents=True, exist_ok=True)
    target_root.mkdir(parents=True, exist_ok=True)
    libraries_dir.mkdir(parents=True, exist_ok=True)
    # sounds_attack_dir.mkdir(parents=True, exist_ok=True)

    run(["dotnet", "build", str(project_path), "--configuration", "Release"], cwd=root)

    if not output_dll.exists():
        raise SystemExit(f"Build completed but DLL missing at {output_dll}")

    shutil.copy2(manifest_path, target_root / "Manifest.json")
    shutil.copy2(output_dll, libraries_dir / output_dll.name)

    # if thumbnail_src.exists():
    #     shutil.copy2(thumbnail_src, target_root / "Thumbnail.jpg")

    # if ping_sound_src.exists():
    #     shutil.copy2(ping_sound_src, sounds_attack_dir / ping_sound_src.name)

    print(f"Package created at {package_dir}")

    if args.install:
        install_path = install_package(target_root)
        print(f"Installed Turnclock Mod to {install_path}")


if __name__ == "__main__":
    try:
        main()
    except subprocess.CalledProcessError as error:
        raise SystemExit(error.returncode) from error
