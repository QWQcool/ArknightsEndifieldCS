#!/usr/bin/env python3
"""Sync endfield.proto and game assets into ef-server/ so runtime has zero dependency on ../server."""
from __future__ import annotations

import argparse
import shutil
import subprocess
import sys
from pathlib import Path

STATIC_CONFIG_FILES: tuple[str, ...] = (
    "CommonSkillConfig.json",
    "GachaConfig.json",
)


def copy_if_needed(src: Path, dst: Path, force: bool, preserve_existing: bool = False) -> bool:
    dst.parent.mkdir(parents=True, exist_ok=True)
    if not force and dst.exists():
        if preserve_existing:
            return False
        src_stat = src.stat()
        dst_stat = dst.stat()
        if src_stat.st_size == dst_stat.st_size and int(src_stat.st_mtime) <= int(dst_stat.st_mtime):
            return False
    shutil.copy2(src, dst)
    return True


def ensure_static_configs(ef_root: Path, src_root: Path) -> tuple[int, int]:
    """Copy CommonSkillConfig.json and GachaConfig.json only if missing in ef-server/assets/configs/."""
    dst_dir = ef_root / "assets" / "configs"
    dst_dir.mkdir(parents=True, exist_ok=True)
    candidate_dirs = [
        ef_root / "configs",
        src_root / "assets" / "configs",
    ]
    copied = 0
    preserved = 0
    for name in STATIC_CONFIG_FILES:
        dst = dst_dir / name
        if dst.is_file():
            preserved += 1
            continue
        found = False
        for cdir in candidate_dirs:
            src = cdir / name
            if src.is_file():
                shutil.copy2(src, dst)
                print(f"[sync-assets] Copied missing {name} from {src}")
                copied += 1
                found = True
                break
        if not found:
            print(
                f"[sync-assets] WARNING: {name} missing in {dst_dir} and not found in "
                f"{', '.join(str(d) for d in candidate_dirs)}",
                file=sys.stderr,
            )
    return copied, preserved


def main() -> int:
    parser = argparse.ArgumentParser(description="Sync proto and JSON assets into ef-server/.")
    parser.add_argument("--source", type=Path, default=None, help="Source server root (defaults to ../server)")
    parser.add_argument(
        "--from-client",
        type=Path,
        default=None,
        help="Extract core & extended tables/configs directly from an isolated client directory",
    )
    parser.add_argument("--force", action="store_true", help="Overwrite existing files even if up to date")
    parser.add_argument("--compact", action="store_true", help="Pass --compact to extract-client-tables.py")
    parser.add_argument("--write-snapshot", type=Path, default=None, help="Forward --write-snapshot to extractor")
    parser.add_argument("--diff-snapshot", type=Path, default=None, help="Forward --diff-snapshot to extractor")
    parser.add_argument("--diff-md", type=Path, default=None, help="Forward --diff-md to extractor")
    args = parser.parse_args()

    ef_root = Path(__file__).resolve().parent.parent
    src_root = args.source.resolve() if args.source else (ef_root.parent / "server").resolve()

    src_proto = src_root / "proto" / "pb" / "endfield.proto"
    dst_proto = ef_root / "proto" / "endfield.proto"

    if args.from_client is not None:
        # Sync endfield.proto if source is available; otherwise keep existing ef-server/proto/endfield.proto.
        if src_proto.is_file():
            copy_if_needed(src_proto, dst_proto, args.force)
        elif not dst_proto.is_file():
            print(
                f"[ERROR] Source proto not found ({src_proto}) and destination proto missing ({dst_proto})",
                file=sys.stderr,
            )
            return 1

        extractor = ef_root / "scripts" / "extract-client-tables.py"
        if not extractor.is_file():
            print(f"[ERROR] Extractor script not found: {extractor}", file=sys.stderr)
            return 1

        cmd: list[str] = [
            sys.executable,
            str(extractor),
            "--client-dir",
            str(args.from_client),
            "--assets-root",
            str(ef_root / "assets"),
            "--include-core",
        ]
        if args.compact:
            cmd.append("--compact")
        if args.write_snapshot is not None:
            cmd.extend(["--write-snapshot", str(args.write_snapshot)])
        if args.diff_snapshot is not None:
            cmd.extend(["--diff-snapshot", str(args.diff_snapshot)])
        if args.diff_md is not None:
            cmd.extend(["--diff-md", str(args.diff_md)])

        res = subprocess.run(cmd, check=False)
        if res.returncode != 0:
            return res.returncode

        cfg_copied, cfg_preserved = ensure_static_configs(ef_root, src_root)
        print(
            f"[sync-assets] Done from client {args.from_client} "
            f"(static configs: {cfg_copied} copied, {cfg_preserved} preserved)"
        )
        return 0

    if not src_proto.is_file():
        print(f"[ERROR] Source proto not found: {src_proto}", file=sys.stderr)
        return 1

    copied = 0
    skipped = 0

    if copy_if_needed(src_proto, dst_proto, args.force, preserve_existing=True):
        copied += 1
    else:
        skipped += 1

    for sub in ("configs", "tables"):
        src_dir = src_root / "assets" / sub
        dst_dir = ef_root / "assets" / sub
        if not src_dir.is_dir():
            print(f"[ERROR] Source asset directory not found: {src_dir}", file=sys.stderr)
            return 1
        for src_file in sorted(src_dir.rglob("*.json")):
            rel = src_file.relative_to(src_dir)
            dst_file = dst_dir / rel
            if copy_if_needed(src_file, dst_file, args.force, preserve_existing=True):
                copied += 1
            else:
                skipped += 1

    print(f"[sync-assets] Done: {copied} copied, {skipped} preserved/up-to-date (from {src_root})")
    return 0


if __name__ == "__main__":
    raise SystemExit(main())
