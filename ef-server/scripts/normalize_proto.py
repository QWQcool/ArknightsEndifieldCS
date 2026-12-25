#!/usr/bin/env python3
"""Normalize endfield.proto for standard protoc (resolves proto3 top-level enum value collisions).

Wire format is 100% preserved because protobuf binary encoding only uses field numbers and enum integers.
"""
from __future__ import annotations

import argparse
import re
import sys
from collections import defaultdict
from pathlib import Path

ENUM_BLOCK_RE = re.compile(r"(?m)^enum\s+(\w+)\s*\{([^}]*)\}")
ENUM_ENTRY_RE = re.compile(r"^(\s*)(\w+)(\s*=\s*-?\d+\s*;.*)$")

# Keep these global ID/error enums unprefixed unless a collision forces prefixing.
KEEP_UNPREFIXED = {"CSMessageID", "SCMessageID", "CODE"}


def normalize(text: str) -> str:
    # Detect all enum value names that appear in more than one top-level enum
    owners: dict[str, list[str]] = defaultdict(list)
    enum_blocks = list(ENUM_BLOCK_RE.finditer(text))
    for match in enum_blocks:
        enum_name = match.group(1)
        body = match.group(2)
        for line in body.splitlines():
            em = ENUM_ENTRY_RE.match(line)
            if em:
                owners[em.group(2)].append(enum_name)

    colliding_values = {v for v, names in owners.items() if len(names) > 1}

    def rewrite_enum(match: re.Match[str]) -> str:
        enum_name = match.group(1)
        body = match.group(2)
        lines = body.splitlines(keepends=True)

        # Prefix all entries of any non-exempt enum, or any entry that actually collides.
        prefix_all = enum_name not in KEEP_UNPREFIXED
        out_lines: list[str] = []
        for line in lines:
            em = ENUM_ENTRY_RE.match(line.rstrip("\r\n"))
            if em:
                indent, val_name, rest = em.groups()
                newline = "\n" if line.endswith("\n") else ""
                if prefix_all or val_name in colliding_values:
                    # Avoid double-prefixing if value already begins with enum_name + "_"
                    if not val_name.startswith(f"{enum_name}_"):
                        val_name = f"{enum_name}_{val_name}"
                out_lines.append(f"{indent}{val_name}{rest}{newline}")
            else:
                out_lines.append(line)
        return f"enum {enum_name} {{{''.join(out_lines)}}}"

    normalized = ENUM_BLOCK_RE.sub(rewrite_enum, text)

    header = (
        'syntax = "proto3";\n\n'
        "package endfield.proto;\n"
        'option csharp_namespace = "Endfield.Proto";\n'
    )
    normalized = re.sub(r'(?m)^syntax\s*=\s*"proto3"\s*;\s*', header + "\n", normalized, count=1)
    return normalized


def main() -> int:
    parser = argparse.ArgumentParser(description="Normalize endfield.proto for protoc.")
    parser.add_argument("--input", type=Path, default=None)
    parser.add_argument("--output", type=Path, default=None)
    args = parser.parse_args()

    ef_root = Path(__file__).resolve().parent.parent
    in_path = args.input or (ef_root / "proto" / "endfield.proto")
    out_path = args.output or (ef_root / "proto" / "generated" / "endfield.normalized.proto")

    if not in_path.is_file():
        print(f"[ERROR] Input proto not found: {in_path}. Run sync-assets.py first.", file=sys.stderr)
        return 1

    src_text = in_path.read_text(encoding="utf-8")
    out_text = normalize(src_text)

    out_path.parent.mkdir(parents=True, exist_ok=True)
    if out_path.is_file() and out_path.read_text(encoding="utf-8") == out_text:
        print(f"[normalize-proto] Up-to-date: {out_path}")
        return 0

    out_path.write_text(out_text, encoding="utf-8", newline="\n")
    print(f"[normalize-proto] Generated: {out_path} ({len(out_text)} bytes)")
    return 0


if __name__ == "__main__":
    raise SystemExit(main())
