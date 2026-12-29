#!/usr/bin/env python3
"""Pure-stdlib Arknights: Endfield client version sniffer & LR/C preflight checker.

Inspects an isolated cloned Endfield client directory strictly read-only in < 2s:
  1. Extracts clientVersion, gameVersion, branch/CL metadata, Unity engine version,
     PlayerSettings.bundleVersion cross-check, initial/main/combined resVersion,
     boot.config region/appId/remoteBootHost, and top-level game_files MD5.
  2. Runs a 5-check LR/C (hgsdk.dll) & VFS compatibility preflight:
       [1] SDK PE Export Parity (official SDK DLL, u8_channel.dll IAT, CN checks)
       [2] OneChannelLC.dll Ordinal Hook Check (ordinals #1/#2 + x86-64 steal_length >= 12)
       [3] GameAssembly.dll 34 required il2cpp_* C exports
       [4] global-metadata.dat 12 LR/C managed hook targets + TimeManager parent get_instance(0)
       [5] VFS ChaCha20 BLC Probe (42A8FCA6 & 775A31D1, StreamingAssets + Persistent)
  3. Optionally writes/updates ClientVersion.json safely (--write-config), plus
     structured JSON (--json-out) and Markdown (--md-out) reports.

Zero third-party Python packages required (pure Python 3 stdlib).
"""
from __future__ import annotations

import argparse
import base64
import hashlib
import json
import mmap
import re
import struct
import sys
import time
import zlib
from dataclasses import asdict, dataclass, field
from pathlib import Path
from typing import Any

# ---------------------------------------------------------------------------
# Constants
# ---------------------------------------------------------------------------

INDEX_OBFUSCATION_KEY = b"Assets/Beyond/DynamicAssets/Gameplay/UI/Fonts/"
GLOBAL_OPTIONS_SIG = b"\x0d\x00\x00\x00GlobalOptions\x00\x00\x00"
REMOTE_BOOT_RE = re.compile(r"remoteBoot=https?://([^/\r\n]+)/api/remote_config/(\d+)/")

VFS_CHACHA_KEY = bytes.fromhex(
    "E95B317AC4F828569D23A86BF271DCB53E846FA75C924D671DBA8E38F4CA52E1"
)
BLC_NONCE_LEN = 12
BLC_FULL_DECRYPT_LIMIT = 512 * 1024  # Full CRC32 + full parse for <= 512 KiB BLCs
BLC_PREFIX_PROBE_BYTES = 64 * 1024   # Fast header + sample entries probe for multi-MB BLCs

REQUIRED_IL2CPP_EXPORTS: tuple[str, ...] = (
    "il2cpp_domain_get",
    "il2cpp_domain_get_assemblies",
    "il2cpp_domain_assembly_open",
    "il2cpp_thread_attach",
    "il2cpp_thread_detach",
    "il2cpp_gc_disable",
    "il2cpp_assembly_get_image",
    "il2cpp_image_get_name",
    "il2cpp_image_get_class_count",
    "il2cpp_image_get_class",
    "il2cpp_class_from_name",
    "il2cpp_class_get_name",
    "il2cpp_class_get_namespace",
    "il2cpp_class_get_type",
    "il2cpp_class_get_parent",
    "il2cpp_class_get_interfaces",
    "il2cpp_class_get_fields",
    "il2cpp_class_get_methods",
    "il2cpp_class_get_method_from_name",
    "il2cpp_type_get_name",
    "il2cpp_type_get_attrs",
    "il2cpp_field_get_name",
    "il2cpp_field_get_type",
    "il2cpp_field_get_offset",
    "il2cpp_field_static_get_value",
    "il2cpp_method_get_name",
    "il2cpp_method_get_return_type",
    "il2cpp_method_get_flags",
    "il2cpp_method_get_param_count",
    "il2cpp_method_get_param",
    "il2cpp_method_get_param_name",
    "il2cpp_method_get_class",
    "il2cpp_string_new",
    "il2cpp_runtime_invoke",
)

# (assembly, namespace, class_name, method_name, param_count)
CRITICAL_MANAGED_HOOKS: tuple[tuple[str, str, str, str, int], ...] = (
    ("UnityEngine.UnityWebRequestModule.dll", "UnityEngineInternal", "WebRequestUtils", "MakeInitialUrl", 2),
    ("UnityEngine.UnityWebRequestModule.dll", "UnityEngine.Networking", "UnityWebRequest", "InternalSetUrl", 1),
    ("UnityEngine.UnityWebRequestModule.dll", "UnityEngine.Networking", "UnityWebRequest", "set_url", 1),
    ("Network.Beyond.dll", "Beyond.Network", "HGNetSession", "_HandleLoginEncryp", 2),
    ("Network.Beyond.dll", "Beyond.Network", "HGNetSession", "_ReadMessageInSessionThread", 3),
    ("Network.Beyond.dll", "Beyond.Network", "HGNetSession", "_WriteMessageInSessionThread", 3),
)

OPTIONAL_MANAGED_HOOKS: tuple[tuple[str, str, str, str, int], ...] = (
    ("Gameplay.Beyond.dll", "Beyond.Gameplay.View", "CameraMono", "_ProcessDitherByPitch", 0),
    ("Gameplay.Beyond.dll", "Beyond.Gameplay.View", "CameraMono", "ForceClearDither", 0),
    ("Common.Beyond.dll", "Beyond", "TimeManager", "StartChangeTimeScale", 3),
    ("Common.Beyond.dll", "Beyond", "TimeManager", "StopChangeTimeScale", 1),
    ("Gameplay.Beyond.dll", "Beyond.Gameplay", "SnapshotSystem", "OpenSnapshotMode", 2),
    ("Gameplay.Beyond.dll", "Beyond.Gameplay", "SnapshotSystem", "CloseSnapshotMode", 1),
)

TRAINER_BRIDGE_HOOKS: tuple[tuple[str, str, str, str, int], ...] = (
    ("Common.Beyond.dll", "Beyond", "TimeManager", "LateUpdate", 0),
    ("Gameplay.Beyond.dll", "Beyond.Gameplay.Core", "PlayerController", "DecreaseDashCount", 0),
    ("Gameplay.Beyond.dll", "Beyond.Gameplay.Core", "PlayerController", "OnSprintPressed", 2),
    ("Gameplay.Beyond.dll", "Beyond.Gameplay.Core", "MovementComponent", "GetGroundMoveMaxSpeed", 1),
    ("Gameplay.Beyond.dll", "Beyond.Gameplay.Core", "MovementComponent", "FixedTick", 1),
    ("Gameplay.Beyond.dll", "Beyond.Gameplay.Core", "Skill", "CheckCd", 0),
    ("Gameplay.Beyond.dll", "Beyond.Gameplay.Core", "Skill", "OnTick", 2),
    ("Gameplay.Beyond.dll", "Beyond.Gameplay.Core", "Skill", "CheckCost", 0),
    ("Gameplay.Beyond.dll", "Beyond.Gameplay.Core", "Skill", "_ApplyCost", 1),
    ("Gameplay.Beyond.dll", "Beyond.Gameplay.Core", "BattleManager", "CostAtb", 4),
    ("Gameplay.Beyond.dll", "Beyond.Gameplay.Core", "DamagePackData", "GetFinalAttackValue", 0),
    ("Gameplay.Beyond.dll", "Beyond.Gameplay.Core", "BattleManager", "_UpdateAtb", 1),
    ("Gameplay.Beyond.dll", "Beyond.Gameplay.View", "LevelCameraController", "OnInput", 2),
    ("Gameplay.Beyond.dll", "Beyond.Gameplay.View", "CameraMono", "_SetEntityDitherAndSaveEntityInfo", 2),
    ("Gameplay.Beyond.dll", "Beyond.Gameplay.View", "CameraMono", "_AddNonEcsCapsuleDitherRenderHelper", 1),
    ("Gameplay.Beyond.dll", "Beyond.Gameplay.Core", "SquadDither", "_SetDitherAlpha", 1),
    ("Gameplay.Beyond.dll", "Beyond.Gameplay.View", "BaseModelComponent", "SetDitherAlpha", 2),
    ("Gameplay.Beyond.dll", "Beyond.Gameplay.View", "WeaponComponent", "SetDitherAlpha", 2),
    ("Gameplay.Beyond.dll", "Beyond.Gameplay.View", "EntityRenderHelper", "SetCameraDither", 1),
)

DEFAULT_CLIENT_VERSION_CONFIG: dict[str, Any] = {
    "clientVersion": "1.7.2",
    "gameVersion": "1.7",
    "region": "CN",
    "appId": "3",
    "resVersion": "initial_12641590-7_main_12641590-7",
    "mainResVersion": "12641590-7",
    "initialResVersion": "12641590-7",
    "domain": "https://beyond.hg-cdn.com",
    "updateFilePath": "https://beyond.hg-cdn.com/YDUTE5gscDZ229CW/1.7/update/6/6/Windows/1.7.2_0JZrgEJ21r1lBwTl/files",
    "mainResPath": "https://beyond.hg-cdn.com/YDUTE5gscDZ229CW/1.7/resource/Windows/main/12641590-7_SMWgruhF0pO8icdh/files",
    "initialResPath": "https://beyond.hg-cdn.com/YDUTE5gscDZ229CW/1.7/resource/Windows/initial/12641590-7_CcKRBZdQqk4r23Qy/files",
    "subChannel": "6",
    "gameFilesMd5": "f610574a6888953d6995ccfa790a47e7",
    "configs": '{"kick_flag":true}',
    "patchIndexPath": "",
    "launcherUrl": "https://launcher.gryphline.com",
    "resourceKeys": [
        {
            "key": "1d7d4",
            "value": "QSLKaO4JKybtTLYr95d1Qj6K/Tp0Dcue666TF9lUSmd8lEWFZIj/EK3ZTS3Ex0l3PwG5Sr83gf+nHCKmAf1ENw==",
        }
    ],
    "canaryKeys": {
        "3": "5A0C6E825E6A562AF1EEBDE49BA9D7B4",
        "1003": "7199BCE947C3A7F9202776A02B1F8764",
    },
}


# ---------------------------------------------------------------------------
# Data Models
# ---------------------------------------------------------------------------

@dataclass
class CheckResult:
    id: int
    name: str
    status: str  # "PASS" | "WARN" | "FAIL"
    summary: str
    details: dict[str, Any] = field(default_factory=dict)
    warnings: list[str] = field(default_factory=list)
    errors: list[str] = field(default_factory=list)
    elapsed_ms: float = 0.0


# ---------------------------------------------------------------------------
# Hard Safety Guard & Path Resolution
# ---------------------------------------------------------------------------

def _assert_safe_client_dir(client_dir: Path) -> tuple[Path, Path]:
    """Resolve client directory and verify Endfield_Data exists."""
    resolved = client_dir.resolve()
    if not resolved.is_dir():
        raise FileNotFoundError(f"Client directory does not exist: {resolved}")
    data_root = resolved / "Endfield_Data"
    if not data_root.is_dir():
        raise FileNotFoundError(f"Endfield_Data directory not found under {resolved}")
    return resolved, data_root


def _resolve_default_client_dir(repo_root: Path) -> Path:
    state_path = repo_root / ".local" / "client_state.json"
    if state_path.is_file():
        try:
            doc = json.loads(state_path.read_text(encoding="utf-8-sig"))
            if isinstance(doc, dict):
                for key in ("ClientDir", "clientDir", "gameDir", "GameDir"):
                    val = doc.get(key)
                    if isinstance(val, str) and val.strip():
                        return Path(val.strip())
        except Exception:
            pass
    return Path(r"D:\ArknightsEndifieldClient_1.7.2")


# ---------------------------------------------------------------------------
# Unity SerializedFile Parser (v17..v22+)
# ---------------------------------------------------------------------------

@dataclass
class UnityObjectInfo:
    path_id: int
    file_offset: int
    byte_size: int
    type_index: int
    class_id: int


def _parse_unity_serialized_file(buf: Any) -> tuple[int, str, list[UnityObjectInfo]]:
    """Parse a Unity SerializedFile header (v22 & legacy) and return (version, unity_ver, objects)."""
    if len(buf) < 48:
        raise ValueError("SerializedFile too short")
    ms32, fs32, version, doff32 = struct.unpack_from(">IIII", buf, 0)
    endian = buf[16]
    if version >= 22:
        _ms, _fs, data_offset, _unk = struct.unpack_from(">IQQQ", buf, 20)
        off = 48
    else:
        data_offset = doff32
        off = 20

    end = buf.find(b"\x00", off, min(len(buf), off + 64))
    if end == -1:
        raise ValueError("Missing Unity version string in SerializedFile")
    unity_ver = bytes(buf[off:end]).decode("utf-8", errors="replace")
    off = end + 1

    bo = "<" if endian == 0 else ">"
    _target_platform = struct.unpack_from(bo + "i", buf, off)[0]
    off += 4
    enable_type_tree = buf[off] != 0
    off += 1

    if enable_type_tree:
        # Retail builds omit TypeTree; if present, skip object table parsing cleanly.
        return version, unity_ver, []

    type_count = struct.unpack_from(bo + "i", buf, off)[0]
    off += 4
    types: list[int] = []
    for _ in range(type_count):
        class_id = struct.unpack_from(bo + "i", buf, off)[0]
        off += 4
        off += 1  # is_stripped_type
        off += 2  # script_type_index (int16)
        if class_id == 114:
            off += 16  # script_id hash
        off += 16  # old_type_hash
        types.append(class_id)

    obj_count = struct.unpack_from(bo + "i", buf, off)[0]
    off += 4
    off = (off + 3) & ~3

    objects: list[UnityObjectInfo] = []
    start_fmt = bo + ("q" if version >= 22 else "I")
    start_sz = 8 if version >= 22 else 4
    for _ in range(obj_count):
        path_id = struct.unpack_from(bo + "q", buf, off)[0]
        off += 8
        byte_start = struct.unpack_from(start_fmt, buf, off)[0]
        off += start_sz
        byte_size = struct.unpack_from(bo + "I", buf, off)[0]
        off += 4
        type_idx = struct.unpack_from(bo + "i", buf, off)[0]
        off += 4
        cid = types[type_idx] if 0 <= type_idx < len(types) else -1
        objects.append(UnityObjectInfo(path_id, data_offset + byte_start, byte_size, type_idx, cid))

    return version, unity_ver, objects


def _read_aligned_unity_string(buf: Any, off: int, limit: int) -> tuple[str, int]:
    if off + 4 > limit:
        raise ValueError(f"Truncated Unity string length at 0x{off:x}")
    slen = struct.unpack_from("<I", buf, off)[0]
    off += 4
    if slen > 4096 or off + slen > limit:
        raise ValueError(f"Invalid Unity string length {slen} at 0x{off - 4:x}")
    text = bytes(buf[off : off + slen]).decode("utf-8", errors="replace")
    off += (slen + 3) & ~3
    return text, off


def extract_global_options(data_root: Path) -> dict[str, Any]:
    """Extract GlobalOptions MonoBehaviour fields from Endfield_Data/resources.assets."""
    res_path = data_root / "resources.assets"
    if not res_path.is_file():
        return {"found": False, "error": f"Missing {res_path}"}

    with res_path.open("rb") as f, mmap.mmap(f.fileno(), 0, access=mmap.ACCESS_READ) as mm:
        payload_off: int | None = None
        payload_end: int = len(mm)
        locator = ""
        unity_ver = ""

        try:
            _ver, unity_ver, objects = _parse_unity_serialized_file(mm)
            for obj in objects:
                if obj.class_id == 114 and obj.byte_size >= 48:
                    # MonoBehaviour header: PPtr<GameObject>(12) + m_Enabled(4) + PPtr<MonoScript>(12) + m_Name
                    name_off = obj.file_offset + 28
                    if name_off + len(GLOBAL_OPTIONS_SIG) <= len(mm):
                        if mm[name_off : name_off + len(GLOBAL_OPTIONS_SIG)] == GLOBAL_OPTIONS_SIG:
                            payload_off = name_off + len(GLOBAL_OPTIONS_SIG)
                            payload_end = min(len(mm), obj.file_offset + obj.byte_size)
                            locator = f"ClassID=114 (PathID={obj.path_id})"
                            break
        except Exception:
            pass

        if payload_off is None:
            sig_pos = mm.find(GLOBAL_OPTIONS_SIG)
            if sig_pos != -1:
                payload_off = sig_pos + len(GLOBAL_OPTIONS_SIG)
                payload_end = min(len(mm), payload_off + 512)
                locator = f"signature fallback @ 0x{sig_pos:x}"

        if payload_off is None:
            return {"found": False, "unityVersion": unity_ver, "error": "GlobalOptions MonoBehaviour not found"}

        off = payload_off
        str_fields = (
            "_devVersion",
            "_branch",
            "_lastCL",
            "_lastEngineCL",
            "_resVersion",
            "_pkgVersion",
            "_gameVersion",
            "_selectedServer",
        )
        parsed: dict[str, Any] = {
            "found": True,
            "locator": locator,
            "unityVersion": unity_ver,
        }
        for fname in str_fields:
            val, off = _read_aligned_unity_string(mm, off, payload_end)
            parsed[fname] = val

        if off + 8 <= payload_end:
            major, minor = struct.unpack_from("<ii", mm, off)
            parsed["_branchVersionMajor"] = major
            parsed["_branchVersionMinor"] = minor
        else:
            parsed["_branchVersionMajor"] = None
            parsed["_branchVersionMinor"] = None

        return parsed


def extract_globalgamemanagers(data_root: Path) -> dict[str, Any]:
    """Extract Unity engine version & PlayerSettings.bundleVersion (ClassID 129)."""
    ggm_path = data_root / "globalgamemanagers"
    if not ggm_path.is_file():
        return {"found": False, "error": f"Missing {ggm_path}"}

    with ggm_path.open("rb") as f, mmap.mmap(f.fileno(), 0, access=mmap.ACCESS_READ) as mm:
        ver, unity_ver, objects = _parse_unity_serialized_file(mm)
        ps_obj = next((o for o in objects if o.class_id == 129), None)
        if ps_obj is None:
            return {
                "found": True,
                "serializedFileVersion": ver,
                "unityVersion": unity_ver,
                "bundleVersion": None,
                "error": "PlayerSettings (ClassID 129) object not found",
            }

        blob = bytes(mm[ps_obj.file_offset : ps_obj.file_offset + ps_obj.byte_size])
        # Scan 4-byte-aligned length-prefixed Unity strings inside PlayerSettings
        candidates_semver3: list[str] = []
        candidates_semver2: list[str] = []
        aligned_strings: list[tuple[int, str]] = []
        strict_3 = re.compile(r"^\d+\.\d+\.\d+(?:[-+._][A-Za-z0-9]+)?$")
        strict_2 = re.compile(r"^\d+\.\d+$")

        for pos in range(0, len(blob) - 8, 4):
            slen = struct.unpack_from("<I", blob, pos)[0]
            if not (3 <= slen <= 64):
                continue
            aligned = (slen + 3) & ~3
            end_str = pos + 4 + slen
            end_pad = pos + 4 + aligned
            if end_pad > len(blob):
                continue
            if any(b != 0 for b in blob[end_str:end_pad]):
                continue
            raw_s = blob[pos + 4 : end_str]
            if not all(32 <= b < 127 for b in raw_s):
                continue
            text = raw_s.decode("ascii")
            aligned_strings.append((pos, text))
            if strict_3.match(text):
                candidates_semver3.append(text)
            elif strict_2.match(text):
                candidates_semver2.append(text)

        bundle_version = (
            candidates_semver3[0]
            if candidates_semver3
            else (candidates_semver2[0] if candidates_semver2 else None)
        )
        company_name = aligned_strings[0][1] if len(aligned_strings) >= 1 else None
        product_name = aligned_strings[1][1] if len(aligned_strings) >= 2 else None

        return {
            "found": True,
            "serializedFileVersion": ver,
            "unityVersion": unity_ver,
            "bundleVersion": bundle_version,
            "companyName": company_name,
            "productName": product_name,
        }


def _decode_obfuscated_index_json(path: Path) -> dict[str, Any] | None:
    if not path.is_file():
        return None
    raw_b64 = path.read_bytes().strip()
    if not raw_b64:
        return None
    raw = base64.b64decode(raw_b64)
    key = INDEX_OBFUSCATION_KEY
    klen = len(key)
    dec = bytes((b - key[i % klen]) & 0xFF for i, b in enumerate(raw))
    return json.loads(dec.decode("utf-8-sig"))


def extract_res_versions(data_root: Path, fallback_res_version: str | None) -> dict[str, Any]:
    """Extract initialResVersion & mainResVersion (Persistent -> StreamingAssets -> GlobalOptions)."""
    out: dict[str, Any] = {}
    for kind, key_name in (("initial", "initialResVersion"), ("main", "mainResVersion")):
        val: str | None = None
        source = "missing"
        for folder in ("Persistent", "StreamingAssets"):
            candidate = data_root / folder / f"index_{kind}.json"
            if not candidate.is_file():
                continue
            try:
                doc = _decode_obfuscated_index_json(candidate)
                if isinstance(doc, dict):
                    v = doc.get("version")
                    if isinstance(v, str) and v.strip():
                        val = v.strip()
                        source = f"{folder}/index_{kind}.json"
                        break
            except Exception as exc:
                out[f"{kind}DecodeError"] = f"{folder}/index_{kind}.json: {exc}"
        if not val and fallback_res_version:
            val = fallback_res_version
            source = "GlobalOptions._resVersion (fallback)"
        out[key_name] = val
        out[f"{kind}Source"] = source

    init_v = out.get("initialResVersion")
    main_v = out.get("mainResVersion")
    out["resVersion"] = f"initial_{init_v}_main_{main_v}" if (init_v and main_v) else None
    return out


def extract_boot_config(data_root: Path) -> dict[str, Any]:
    """Parse Endfield_Data/boot.config for remoteBoot host, appId, and region."""
    boot_path = data_root / "boot.config"
    if not boot_path.is_file():
        return {"found": False, "error": f"Missing {boot_path}"}

    text = boot_path.read_text(encoding="utf-8", errors="replace")
    match = REMOTE_BOOT_RE.search(text)
    if not match:
        return {"found": True, "remoteBootHost": None, "appId": None, "region": None, "error": "remoteBoot line not found"}

    host, app_id = match.group(1), match.group(2)
    region = "CN" if "hypergryph.com" in host.lower() else "Global"
    return {
        "found": True,
        "remoteBootHost": host,
        "appId": app_id,
        "region": region,
    }


def compute_file_md5(path: Path) -> str | None:
    if not path.is_file():
        return None
    h = hashlib.md5()
    with path.open("rb") as f:
        while True:
            chunk = f.read(1024 * 1024)
            if not chunk:
                break
            h.update(chunk)
    return h.hexdigest()


# ---------------------------------------------------------------------------
# Fast Pure-Stdlib PE Parser (mmap-backed, handles PE32 / PE32+ & ordinal-only)
# ---------------------------------------------------------------------------

class PEImage:
    """Lightweight read-only PE parser backed by mmap (fast even on 300 MB DLLs)."""

    def __init__(self, path: Path) -> None:
        self.path = path
        self._file = path.open("rb")
        self._mm = mmap.mmap(self._file.fileno(), 0, access=mmap.ACCESS_READ)
        try:
            self._parse_headers()
        except Exception:
            self.close()
            raise

    def __enter__(self) -> "PEImage":
        return self

    def __exit__(self, *_args: Any) -> None:
        self.close()

    def close(self) -> None:
        try:
            self._mm.close()
        finally:
            self._file.close()

    def _parse_headers(self) -> None:
        mm = self._mm
        if len(mm) < 0x40 or mm[:2] != b"MZ":
            raise ValueError(f"Not a PE/MZ image: {self.path}")
        pe_off = struct.unpack_from("<I", mm, 0x3C)[0]
        if pe_off + 24 > len(mm) or mm[pe_off : pe_off + 4] != b"PE\x00\x00":
            raise ValueError(f"Invalid PE signature: {self.path}")

        machine, num_sec, _ts, _sym, _nsym, opt_sz, _chars = struct.unpack_from("<HHIIIHH", mm, pe_off + 4)
        self.machine = machine
        opt_off = pe_off + 24
        magic = struct.unpack_from("<H", mm, opt_off)[0]
        if magic == 0x20B:
            self.is_pe32_plus = True
            num_rva_off = opt_off + 108
            dd_off = opt_off + 112
        elif magic == 0x10B:
            self.is_pe32_plus = False
            num_rva_off = opt_off + 92
            dd_off = opt_off + 96
        else:
            raise ValueError(f"Unknown PE optional header magic 0x{magic:x}: {self.path}")

        num_rva = struct.unpack_from("<I", mm, num_rva_off)[0]
        self.data_dirs: list[tuple[int, int]] = [
            struct.unpack_from("<II", mm, dd_off + i * 8)
            for i in range(min(num_rva, 16))
        ]

        sec_off = opt_off + opt_sz
        self.sections: list[tuple[int, int, int, int]] = []
        for i in range(num_sec):
            s = sec_off + i * 40
            vsz, va, rsz, rptr = struct.unpack_from("<IIII", mm, s + 8)
            self.sections.append((va, max(vsz, rsz), rptr, rsz))

    def rva_to_offset(self, rva: int) -> int | None:
        if rva == 0:
            return None
        for va, span, rptr, rsz in self.sections:
            if va <= rva < va + span:
                delta = rva - va
                if delta >= rsz:
                    return None
                off = rptr + delta
                return off if off < len(self._mm) else None
        return None

    def read_cstr(self, off: int | None) -> str:
        if off is None or off < 0 or off >= len(self._mm):
            return ""
        end = self._mm.find(b"\x00", off)
        if end == -1:
            end = len(self._mm)
        return bytes(self._mm[off:end]).decode("utf-8", errors="replace")

    def read_bytes(self, off: int, size: int) -> bytes:
        return bytes(self._mm[off : min(len(self._mm), off + size)])

    def contains_bytes(self, needle: bytes) -> bool:
        return self._mm.find(needle) != -1

    def parse_exports(self) -> tuple[dict[str, tuple[int, int]], dict[int, int], tuple[int, int]]:
        """Return (by_name: {name: (ordinal, rva)}, by_ordinal: {ordinal: rva}, (exp_rva, exp_sz))."""
        by_name: dict[str, tuple[int, int]] = {}
        by_ord: dict[int, int] = {}
        if not self.data_dirs:
            return by_name, by_ord, (0, 0)
        exp_rva, exp_sz = self.data_dirs[0]
        if exp_rva == 0:
            return by_name, by_ord, (0, 0)
        eo = self.rva_to_offset(exp_rva)
        if eo is None:
            return by_name, by_ord, (exp_rva, exp_sz)

        (
            _chars,
            _ts,
            _maj,
            _min,
            _name_rva,
            ord_base,
            n_funcs,
            n_names,
            aof_rva,
            aon_rva,
            aono_rva,
        ) = struct.unpack_from("<IIHHIIIIIII", self._mm, eo)

        aof = self.rva_to_offset(aof_rva)
        if aof is not None:
            for i in range(n_funcs):
                frva = struct.unpack_from("<I", self._mm, aof + i * 4)[0]
                if frva != 0:
                    by_ord[ord_base + i] = frva

        if n_names > 0:
            aon = self.rva_to_offset(aon_rva)
            aono = self.rva_to_offset(aono_rva)
            if aon is not None and aono is not None:
                for i in range(n_names):
                    nrva = struct.unpack_from("<I", self._mm, aon + i * 4)[0]
                    oidx = struct.unpack_from("<H", self._mm, aono + i * 2)[0]
                    name = self.read_cstr(self.rva_to_offset(nrva))
                    frva = (
                        struct.unpack_from("<I", self._mm, aof + oidx * 4)[0]
                        if (aof is not None and oidx < n_funcs)
                        else 0
                    )
                    by_name[name] = (ord_base + oidx, frva)

        return by_name, by_ord, (exp_rva, exp_sz)

    def parse_imports(self) -> dict[str, list[str]]:
        """Return {dll_name_lower: [imported_symbol_or_#ordinal, ...]} from PE Import Directory."""
        imports: dict[str, list[str]] = {}
        if len(self.data_dirs) <= 1 or self.data_dirs[1][0] == 0:
            return imports
        io = self.rva_to_offset(self.data_dirs[1][0])
        if io is None:
            return imports

        step = 8 if self.is_pe32_plus else 4
        fmt = "<Q" if self.is_pe32_plus else "<I"
        ord_mask = (1 << 63) if self.is_pe32_plus else (1 << 31)

        while io + 20 <= len(self._mm):
            ilt_rva, _ts, _fc, name_rva, iat_rva = struct.unpack_from("<IIIII", self._mm, io)
            io += 20
            if ilt_rva == 0 and name_rva == 0 and iat_rva == 0:
                break
            dll_name = self.read_cstr(self.rva_to_offset(name_rva)).lower()
            thunk_rva = ilt_rva or iat_rva
            to = self.rva_to_offset(thunk_rva)
            syms: list[str] = []
            while to is not None and to + step <= len(self._mm):
                val = struct.unpack_from(fmt, self._mm, to)[0]
                to += step
                if val == 0:
                    break
                if val & ord_mask:
                    syms.append(f"#{val & 0xFFFF}")
                else:
                    ho = self.rva_to_offset(val)
                    if ho is not None:
                        syms.append(self.read_cstr(ho + 2))
            if dll_name:
                imports.setdefault(dll_name, []).extend(syms)
        return imports


# ---------------------------------------------------------------------------
# x86-64 Instruction Length Decoder (faithful port of client/src/interceptor.zig)
# ---------------------------------------------------------------------------

class UnsupportedOpcodeError(ValueError):
    """Raised when interceptor.zig's x86-64 decoder encounters an unsupported or RIP-relative instruction."""


def instruction_length_x64(code: bytes) -> int:
    """Port of client/src/interceptor.zig:instructionLength."""
    if not code:
        raise UnsupportedOpcodeError("Empty code buffer")
    i = 0
    opsize16 = False
    rex_w = False
    n = min(len(code), 15)

    while i < n:
        b = code[i]
        if b == 0x66:
            opsize16 = True
        elif 0x40 <= b <= 0x4F:
            rex_w = (b & 8) != 0
        elif b in (0x67, 0xF0, 0xF2, 0xF3, 0x2E, 0x36, 0x3E, 0x26, 0x64, 0x65):
            pass
        else:
            break
        i += 1

    if i >= n:
        raise UnsupportedOpcodeError("Prefixes exceeded 15-byte x86-64 limit")

    op = code[i]
    i += 1
    two_byte = op == 0x0F
    if two_byte:
        if i >= n:
            raise UnsupportedOpcodeError("Truncated two-byte opcode")
        op = code[i]
        i += 1

    imm32 = 2 if opsize16 else 4
    has_modrm = False
    imm = 0

    if not two_byte:
        if 0x00 <= op <= 0x3B:
            if (op & 7) < 4:
                has_modrm = True
            else:
                raise UnsupportedOpcodeError(f"Unsupported opcode 0x{op:02X}")
        elif (0x84 <= op <= 0x8B) or op in (0x8D, 0xFE, 0xFF):
            has_modrm = True
        elif op in (0xF6, 0xF7):
            has_modrm = True
            if i >= n:
                raise UnsupportedOpcodeError(f"Missing ModRM for 0x{op:02X}")
            if ((code[i] >> 3) & 7) < 2:
                imm = 1 if op == 0xF6 else imm32
        elif op in (0x80, 0x83, 0xC6):
            has_modrm = True
            imm = 1
        elif op in (0x81, 0xC7):
            has_modrm = True
            imm = imm32
        elif (0x50 <= op <= 0x5F) or op in (0x90, 0x98, 0x99, 0xC3, 0xCC):
            pass
        elif op == 0x68:
            imm = imm32
        elif op == 0x6A:
            imm = 1
        elif 0xB8 <= op <= 0xBF:
            imm = 8 if rex_w else imm32
        elif (0x70 <= op <= 0x7F) or op in (0xE8, 0xE9, 0xEB):
            raise UnsupportedOpcodeError(f"Unsupported relative branch/call opcode 0x{op:02X}")
        else:
            raise UnsupportedOpcodeError(f"Unsupported opcode 0x{op:02X}")
    else:
        if 0x80 <= op <= 0x8F:
            raise UnsupportedOpcodeError(f"Unsupported relative Jcc 0x0F 0x{op:02X}")
        elif (
            op in (0x10, 0x11, 0x1F, 0x28, 0x29, 0xAF, 0xB6, 0xB7, 0xBE, 0xBF)
            or (0x40 <= op <= 0x4F)
            or (0x90 <= op <= 0x9F)
        ):
            has_modrm = True
        else:
            raise UnsupportedOpcodeError(f"Unsupported two-byte opcode 0x0F 0x{op:02X}")

    if has_modrm:
        if i >= n:
            raise UnsupportedOpcodeError("Truncated ModRM byte")
        modrm = code[i]
        mod = modrm >> 6
        rm = modrm & 7
        if mod == 0 and rm == 5:
            raise UnsupportedOpcodeError("Unsupported RIP-relative ModRM (mod=0, rm=5)")
        i += 1
        if mod != 3 and rm == 4:
            if i >= n:
                raise UnsupportedOpcodeError("Truncated SIB byte")
            sib = code[i]
            if mod == 0 and (sib & 7) == 5:
                i += 4
            i += 1
        if mod == 1:
            i += 1
        elif mod == 2:
            i += 4

    total = i + imm
    if total > len(code):
        raise UnsupportedOpcodeError(f"Instruction length {total} exceeds available bytes {len(code)}")
    return total


def steal_length(code: bytes, min_bytes: int = 12) -> tuple[int, list[str]]:
    """Compute interceptor.zig stealLength(code, min_bytes), returning (stolen_bytes, hex_insns)."""
    n = 0
    insns: list[str] = []
    while n < min_bytes:
        ilen = instruction_length_x64(code[n : n + 15])
        insns.append(code[n : n + ilen].hex())
        n += ilen
    return n, insns


# ---------------------------------------------------------------------------
# Check 1: SDK PE Export Parity
# ---------------------------------------------------------------------------

def run_check_1_sdk_parity(client_dir: Path, lrc_dll: Path, region: str | None) -> CheckResult:
    t0 = time.perf_counter()
    errors: list[str] = []
    warnings: list[str] = []
    details: dict[str, Any] = {
        "lrcDll": str(lrc_dll),
        "region": region,
        "officialSdkDll": None,
        "u8ChannelDll": None,
    }

    if not lrc_dll.is_file():
        return CheckResult(
            id=1,
            name="SDK PE Export Parity",
            status="FAIL",
            summary=f"LR/C DLL missing: {lrc_dll}",
            details=details,
            errors=[f"Built LR/C DLL not found: {lrc_dll}"],
            elapsed_ms=(time.perf_counter() - t0) * 1000.0,
        )

    with PEImage(lrc_dll) as pe_lrc:
        lrc_named, _lrc_ord, _ = pe_lrc.parse_exports()
        lrc_exports = set(lrc_named.keys())
        has_hycdn_str = pe_lrc.contains_bytes(b"beyond.hycdn.cn")

    details["lrcExportCount"] = len(lrc_exports)
    details["lrcHasBeyondHycdn"] = has_hycdn_str

    # Locate official SDK DLL (.bak preferred; else unpatched hgsdk.dll / gfsdk.dll)
    bak_order = ("hgsdk.dll.bak", "gfsdk.dll.bak") if region != "Global" else ("gfsdk.dll.bak", "hgsdk.dll.bak")
    live_order = ("hgsdk.dll", "gfsdk.dll") if region != "Global" else ("gfsdk.dll", "hgsdk.dll")

    official_path: Path | None = None
    official_exports: set[str] | None = None
    only_patched_sdk = False

    for fname in bak_order:
        cand = client_dir / fname
        if cand.is_file():
            with PEImage(cand) as pe_off:
                off_named, _, _ = pe_off.parse_exports()
            official_path = cand
            official_exports = set(off_named.keys())
            break

    if official_path is None:
        for fname in live_order:
            cand = client_dir / fname
            if cand.is_file():
                with PEImage(cand) as pe_cand:
                    cand_named, _, _ = pe_cand.parse_exports()
                cand_exports = set(cand_named.keys())
                # Patched LR/C DLL exports BOTH GFSdkInit and HgSdkInit
                if "GFSdkInit" in cand_exports and "HgSdkInit" in cand_exports:
                    only_patched_sdk = True
                else:
                    official_path = cand
                    official_exports = cand_exports
                    break

    missing_vs_official: list[str] = []
    if official_path is not None and official_exports is not None:
        details["officialSdkDll"] = str(official_path)
        details["officialExportCount"] = len(official_exports)
        missing_vs_official = sorted(official_exports - lrc_exports)
        details["missing_vs_official"] = missing_vs_official
        if missing_vs_official:
            errors.append(
                f"LR/C missing {len(missing_vs_official)} official SDK export(s): {', '.join(missing_vs_official)}"
            )
    else:
        details["missing_vs_official"] = []
        if only_patched_sdk:
            warnings.append(
                "Only patched LR/C SDK DLL found in client dir with no .bak backup; official export parity skipped."
            )
        else:
            warnings.append("No official hgsdk.dll/gfsdk.dll (or .bak) found in client dir.")

    # Parse u8_channel.dll IAT imports from hgsdk.dll / gfsdk.dll
    u8_path = client_dir / "u8_channel.dll"
    u8_imports: set[str] = set()
    missing_vs_u8_iat: list[str] = []
    if u8_path.is_file():
        details["u8ChannelDll"] = str(u8_path)
        with PEImage(u8_path) as pe_u8:
            imp_map = pe_u8.parse_imports()
        for dll_key in ("hgsdk.dll", "gfsdk.dll"):
            for sym in imp_map.get(dll_key, []):
                if not sym.startswith("#"):
                    u8_imports.add(sym)
        details["u8ImportCount"] = len(u8_imports)
        missing_vs_u8_iat = sorted(u8_imports - lrc_exports)
        details["missing_vs_u8_iat"] = missing_vs_u8_iat
        if missing_vs_u8_iat:
            errors.append(
                f"LR/C missing {len(missing_vs_u8_iat)} u8_channel.dll IAT import(s): {', '.join(missing_vs_u8_iat)}"
            )
    else:
        details["u8ImportCount"] = 0
        details["missing_vs_u8_iat"] = []

    # CN-specific requirements
    if region == "CN":
        has_logout_remove = "HgSdkLogOutAndRemove" in lrc_exports
        details["cnHasHgSdkLogOutAndRemove"] = has_logout_remove
        if not has_logout_remove:
            errors.append("CN check failed: LR/C DLL does not export HgSdkLogOutAndRemove")
        if not has_hycdn_str:
            errors.append("CN check failed: LR/C DLL missing ASCII bypass string 'beyond.hycdn.cn'")

    elapsed_ms = (time.perf_counter() - t0) * 1000.0
    if errors:
        status = "FAIL"
        summary = "; ".join(errors)
    elif warnings:
        status = "WARN"
        summary = f"u8 IAT OK ({len(u8_imports)}/{len(u8_imports)}), CN OK; " + "; ".join(warnings)
    else:
        off_cnt = len(official_exports) if official_exports is not None else 0
        cn_tag = ", CN(HgSdkLogOutAndRemove+beyond.hycdn.cn) OK" if region == "CN" else ""
        summary = f"official {off_cnt}/{off_cnt}, u8 IAT {len(u8_imports)}/{len(u8_imports)}{cn_tag}"
        status = "PASS"

    return CheckResult(
        id=1,
        name="SDK PE Export Parity",
        status=status,
        summary=summary,
        details=details,
        warnings=warnings,
        errors=errors,
        elapsed_ms=elapsed_ms,
    )


# ---------------------------------------------------------------------------
# Check 2: OneChannelLC.dll Ordinal Hook Check
# ---------------------------------------------------------------------------

def run_check_2_onechannel_hook(client_dir: Path) -> CheckResult:
    t0 = time.perf_counter()
    dll_path = client_dir / "OneChannelLC.dll"
    details: dict[str, Any] = {"dll": str(dll_path)}
    errors: list[str] = []
    warnings: list[str] = []

    if not dll_path.is_file():
        return CheckResult(
            id=2,
            name="OneChannelLC.dll Ordinal Hook",
            status="WARN",
            summary="OneChannelLC.dll not present in client directory (LauncherCheckBypass will skip)",
            details=details,
            warnings=["OneChannelLC.dll not found"],
            elapsed_ms=(time.perf_counter() - t0) * 1000.0,
        )

    with PEImage(dll_path) as pe:
        by_name, by_ord, (exp_rva, exp_sz) = pe.parse_exports()
        details["namedExportCount"] = len(by_name)
        details["ordinalExportCount"] = len(by_ord)
        details["ordinals"] = sorted(by_ord.keys())

        for req_ord in (1, 2):
            if req_ord not in by_ord:
                errors.append(f"Missing required export ordinal #{req_ord} in OneChannelLC.dll")

        ord1_rva = by_ord.get(1)
        ord2_rva = by_ord.get(2)
        details["ordinal1Rva"] = f"0x{ord1_rva:x}" if ord1_rva is not None else None
        details["ordinal2Rva"] = f"0x{ord2_rva:x}" if ord2_rva is not None else None

        if ord1_rva is not None:
            if exp_rva <= ord1_rva < exp_rva + exp_sz:
                errors.append(f"Ordinal #1 is a forwarded export (RVA 0x{ord1_rva:x}), cannot inline-hook")
            else:
                fo = pe.rva_to_offset(ord1_rva)
                if fo is None:
                    errors.append(f"Could not map ordinal #1 RVA 0x{ord1_rva:x} to file offset")
                else:
                    prologue = pe.read_bytes(fo, 64)
                    details["ordinal1FileOffset"] = f"0x{fo:x}"
                    details["ordinal1PrologueHex"] = prologue[:24].hex()
                    try:
                        stolen, insns = steal_length(prologue, min_bytes=12)
                        details["stealLength"] = stolen
                        details["stolenInstructions"] = insns
                        if stolen < 12:
                            errors.append(f"steal_length={stolen} < 12 bytes required for trampoline")
                    except UnsupportedOpcodeError as exc:
                        details["stealLength"] = 0
                        errors.append(f"Ordinal #1 prologue incompatible with interceptor.zig: {exc}")

    elapsed_ms = (time.perf_counter() - t0) * 1000.0
    if errors:
        return CheckResult(
            id=2,
            name="OneChannelLC.dll Ordinal Hook",
            status="FAIL",
            summary="; ".join(errors),
            details=details,
            warnings=warnings,
            errors=errors,
            elapsed_ms=elapsed_ms,
        )

    stolen_len = details.get("stealLength", 0)
    insns_cnt = len(details.get("stolenInstructions", []))
    return CheckResult(
        id=2,
        name="OneChannelLC.dll Ordinal Hook",
        status="PASS",
        summary=f"ordinals #1/#2 present ({len(by_ord)} total), steal_length={stolen_len}B >= 12B ({insns_cnt} insns)",
        details=details,
        elapsed_ms=elapsed_ms,
    )


# ---------------------------------------------------------------------------
# Check 3: GameAssembly.dll 34 il2cpp_* Exports
# ---------------------------------------------------------------------------

def run_check_3_gameassembly_il2cpp(client_dir: Path) -> CheckResult:
    t0 = time.perf_counter()
    ga_path = client_dir / "GameAssembly.dll"
    details: dict[str, Any] = {"dll": str(ga_path), "requiredCount": len(REQUIRED_IL2CPP_EXPORTS)}

    if not ga_path.is_file():
        return CheckResult(
            id=3,
            name="GameAssembly.dll il2cpp_* Exports",
            status="FAIL",
            summary=f"GameAssembly.dll not found: {ga_path}",
            details=details,
            errors=[f"Missing {ga_path}"],
            elapsed_ms=(time.perf_counter() - t0) * 1000.0,
        )

    with PEImage(ga_path) as pe:
        by_name, _, _ = pe.parse_exports()

    exports = set(by_name.keys())
    missing = [sym for sym in REQUIRED_IL2CPP_EXPORTS if sym not in exports]
    found_cnt = len(REQUIRED_IL2CPP_EXPORTS) - len(missing)
    details["totalExports"] = len(exports)
    details["foundCount"] = found_cnt
    details["missing"] = missing

    elapsed_ms = (time.perf_counter() - t0) * 1000.0
    if missing:
        return CheckResult(
            id=3,
            name="GameAssembly.dll il2cpp_* Exports",
            status="FAIL",
            summary=f"Missing {len(missing)}/{len(REQUIRED_IL2CPP_EXPORTS)} il2cpp_* exports: {', '.join(missing[:6])}",
            details=details,
            errors=[f"Missing il2cpp exports: {', '.join(missing)}"],
            elapsed_ms=elapsed_ms,
        )

    return CheckResult(
        id=3,
        name="GameAssembly.dll il2cpp_* Exports",
        status="PASS",
        summary=f"{found_cnt}/{len(REQUIRED_IL2CPP_EXPORTS)} required il2cpp_* exports present ({len(exports)} total)",
        details=details,
        elapsed_ms=elapsed_ms,
    )


# ---------------------------------------------------------------------------
# Check 4: global-metadata.dat 12 LR/C Managed Hook Targets
# ---------------------------------------------------------------------------

def run_check_4_il2cpp_metadata(data_root: Path) -> CheckResult:
    t0 = time.perf_counter()
    gm_path = data_root / "il2cpp_data" / "Metadata" / "global-metadata.dat"
    details: dict[str, Any] = {"path": str(gm_path)}
    errors: list[str] = []
    warnings: list[str] = []

    if not gm_path.is_file():
        return CheckResult(
            id=4,
            name="IL2CPP global-metadata.dat Hooks",
            status="FAIL",
            summary=f"global-metadata.dat not found: {gm_path}",
            details=details,
            errors=[f"Missing {gm_path}"],
            elapsed_ms=(time.perf_counter() - t0) * 1000.0,
        )

    with gm_path.open("rb") as f, mmap.mmap(f.fileno(), 0, access=mmap.ACCESS_READ) as mm:
        magic, version = struct.unpack_from("<II", mm, 0)
        details["magic"] = f"0x{magic:08X}"
        details["version"] = version
        if magic != 0xFAB11BAF:
            return CheckResult(
                id=4,
                name="IL2CPP global-metadata.dat Hooks",
                status="FAIL",
                summary=f"Invalid IL2CPP metadata magic 0x{magic:08X} (expected 0xFAB11BAF; possibly encrypted)",
                details=details,
                errors=[f"Unexpected metadata magic 0x{magic:08X}"],
                elapsed_ms=(time.perf_counter() - t0) * 1000.0,
            )

        str_off, str_sz = struct.unpack_from("<II", mm, 24)
        meth_off, meth_sz = struct.unpack_from("<II", mm, 48)
        vtab_off, vtab_sz = struct.unpack_from("<II", mm, 144)
        td_off, td_sz = struct.unpack_from("<II", mm, 160)
        img_off, img_sz = struct.unpack_from("<II", mm, 168)

        def read_meta_str(idx: int) -> str:
            o = str_off + idx
            end = mm.find(b"\x00", o)
            if end == -1:
                return ""
            return bytes(mm[o:end]).decode("utf-8", errors="replace")

        img_stride = 40
        if img_sz == 0 or img_sz % img_stride != 0:
            return CheckResult(
                id=4,
                name="IL2CPP global-metadata.dat Hooks",
                status="FAIL",
                summary=f"Unexpected images table size {img_sz} (not divisible by {img_stride})",
                details=details,
                errors=[f"Invalid imagesSize={img_sz}"],
                elapsed_ms=(time.perf_counter() - t0) * 1000.0,
            )

        n_imgs = img_sz // img_stride
        img_map: dict[str, tuple[int, int]] = {}
        total_types = 0
        for i in range(n_imgs):
            name_idx, _asm_idx, type_start, type_cnt = struct.unpack_from("<iiii", mm, img_off + i * img_stride)
            img_map[read_meta_str(name_idx)] = (type_start, type_cnt)
            total_types += type_cnt

        if total_types <= 0 or td_sz % total_types != 0:
            return CheckResult(
                id=4,
                name="IL2CPP global-metadata.dat Hooks",
                status="FAIL",
                summary=f"Cannot auto-detect TypeDefinition stride: td_sz={td_sz}, total_types={total_types}",
                details=details,
                errors=[f"Non-integer td_stride: {td_sz} / {total_types}"],
                elapsed_ms=(time.perf_counter() - t0) * 1000.0,
            )

        td_stride = td_sz // total_types
        if td_stride not in (88, 92):
            return CheckResult(
                id=4,
                name="IL2CPP global-metadata.dat Hooks",
                status="FAIL",
                summary=f"Unsupported TypeDefinition stride {td_stride}B (expected 88B or 92B)",
                details=details,
                errors=[f"Unsupported td_stride={td_stride}"],
                elapsed_ms=(time.perf_counter() - t0) * 1000.0,
            )

        # In standard v29 (88B): methodStart@36, method_count@64, vtable_count@74
        # In Endfield fork (92B): extra 4B at 64 -> methodStart@36, method_count@68, vtable_count@78
        method_count_off = td_stride - 24
        vtable_count_off = td_stride - 14
        method_stride = 32  # v27..v31 Il2CppMethodDefinition

        details["imageCount"] = n_imgs
        details["typeCount"] = total_types
        details["tdStride"] = td_stride

        # Cache (asm, ns, cls) -> (type_index, methods_list)
        type_cache: dict[tuple[str, str, str], tuple[int | None, list[tuple[str, int]]]] = {}

        def lookup_type_methods(asm: str, ns: str, cls: str) -> tuple[int | None, list[tuple[str, int]]]:
            key = (asm, ns, cls)
            if key in type_cache:
                return type_cache[key]
            img_info = img_map.get(asm)
            if img_info is None:
                type_cache[key] = (None, [])
                return None, []
            ts, tc = img_info
            for ti in range(ts, ts + tc):
                o = td_off + ti * td_stride
                nidx, nsidx = struct.unpack_from("<ii", mm, o)
                if read_meta_str(nidx) == cls and read_meta_str(nsidx) == ns:
                    m_start = struct.unpack_from("<i", mm, o + 36)[0]
                    m_cnt = struct.unpack_from("<H", mm, o + method_count_off)[0]
                    methods: list[tuple[str, int]] = []
                    if m_start >= 0:
                        for mi in range(m_start, m_start + m_cnt):
                            mo = meth_off + mi * method_stride
                            mnidx = struct.unpack_from("<i", mm, mo)[0]
                            mpcnt = struct.unpack_from("<H", mm, mo + 30)[0]
                            methods.append((read_meta_str(mnidx), mpcnt))
                    type_cache[key] = (ti, methods)
                    return ti, methods
            type_cache[key] = (None, [])
            return None, []

        def check_target(asm: str, ns: str, cls: str, meth: str, argc: int) -> tuple[bool, str]:
            ti, methods = lookup_type_methods(asm, ns, cls)
            if ti is None:
                return False, "type not found"
            if any(m == meth and c == argc for m, c in methods):
                return True, "ok"
            same_name = [c for m, c in methods if m == meth]
            if same_name:
                return False, f"arity mismatch (found param_count={same_name}, expected {argc})"
            return False, "method not found"

        critical_results: list[dict[str, Any]] = []
        optional_results: list[dict[str, Any]] = []
        crit_ok = 0
        opt_ok = 0

        for asm, ns, cls, meth, argc in CRITICAL_MANAGED_HOOKS:
            ok, reason = check_target(asm, ns, cls, meth, argc)
            label = f"{asm}::{ns}.{cls}.{meth}({argc})"
            critical_results.append({"target": label, "ok": ok, "reason": reason})
            if ok:
                crit_ok += 1
            else:
                errors.append(f"Critical hook missing: {label} ({reason})")

        for asm, ns, cls, meth, argc in OPTIONAL_MANAGED_HOOKS:
            ok, reason = check_target(asm, ns, cls, meth, argc)
            label = f"{asm}::{ns}.{cls}.{meth}({argc})"
            optional_results.append({"target": label, "ok": ok, "reason": reason})
            if ok:
                opt_ok += 1
            else:
                warnings.append(f"Optional hook missing: {label} ({reason})")

        # TimeManager parent get_instance(0) check
        tm_ti, _ = lookup_type_methods("Common.Beyond.dll", "Beyond", "TimeManager")
        tm_parent_ok = False
        tm_parent_desc = "TimeManager not found"
        if tm_ti is not None:
            tm_o = td_off + tm_ti * td_stride
            parent_type_idx = struct.unpack_from("<i", mm, tm_o + 16)[0]
            if parent_type_idx < 0:
                tm_parent_desc = "TimeManager has no parent type"
            else:
                # 1. Check direct non-generic byvalTypeIndex match across Common.Beyond.dll
                common_ts, common_tc = img_map.get("Common.Beyond.dll", (0, 0))
                direct_parent_ti: int | None = None
                for ti in range(common_ts, common_ts + common_tc):
                    o = td_off + ti * td_stride
                    if struct.unpack_from("<i", mm, o + 8)[0] == parent_type_idx:
                        direct_parent_ti = ti
                        break

                def type_has_get_instance_0(ti: int) -> tuple[bool, set[str]]:
                    o = td_off + ti * td_stride
                    ms = struct.unpack_from("<i", mm, o + 36)[0]
                    mc = struct.unpack_from("<H", mm, o + method_count_off)[0]
                    has_gi = False
                    mnames: set[str] = set()
                    if ms >= 0:
                        for mi in range(ms, ms + mc):
                            mo = meth_off + mi * method_stride
                            mn = read_meta_str(struct.unpack_from("<i", mm, mo)[0])
                            mp = struct.unpack_from("<H", mm, mo + 30)[0]
                            mnames.add(mn)
                            if mn == "get_instance" and mp == 0:
                                has_gi = True
                    return has_gi, mnames

                if direct_parent_ti is not None:
                    has_gi, _ = type_has_get_instance_0(direct_parent_ti)
                    po = td_off + direct_parent_ti * td_stride
                    pname = f"{read_meta_str(struct.unpack_from('<i', mm, po + 4)[0])}.{read_meta_str(struct.unpack_from('<i', mm, po)[0])}"
                    tm_parent_ok = has_gi
                    tm_parent_desc = f"{pname}.get_instance(0)" + (" ok" if has_gi else " missing")
                else:
                    # Generic base class (e.g. Beyond.ExplicitSingleton`1<TimeManager>):
                    # Extract TimeManager's non-Object vtable overrides to match the exact Singleton base.
                    vstart = struct.unpack_from("<i", mm, tm_o + 56)[0]
                    vcnt = struct.unpack_from("<H", mm, tm_o + vtable_count_off)[0]
                    tm_overrides: set[str] = set()
                    if vstart >= 0 and vcnt > 0 and vtab_sz > 0:
                        for vi in range(vcnt):
                            enc = struct.unpack_from("<I", mm, vtab_off + (vstart + vi) * 4)[0]
                            usage = (enc >> 29) & 7
                            idx = (enc & 0x1FFFFFFF) >> 1
                            if usage == 3 and (idx + 1) * method_stride <= meth_sz:
                                mo = meth_off + idx * method_stride
                                mnidx, mdecl = struct.unpack_from("<ii", mm, mo)
                                if mdecl == tm_ti:
                                    tm_overrides.add(read_meta_str(mnidx))

                    matched_bases: list[str] = []
                    fallback_bases: list[str] = []
                    for ti in range(common_ts, common_ts + common_tc):
                        o = td_off + ti * td_stride
                        nidx, nsidx = struct.unpack_from("<ii", mm, o)
                        cname = read_meta_str(nidx)
                        if "Singleton" not in cname or "`1" not in cname:
                            continue
                        has_gi, mnames = type_has_get_instance_0(ti)
                        if not has_gi:
                            continue
                        fqn = f"{read_meta_str(nsidx)}.{cname}"
                        if tm_overrides and tm_overrides.issubset(mnames):
                            matched_bases.append(fqn)
                        else:
                            fallback_bases.append(fqn)

                    if matched_bases:
                        tm_parent_ok = True
                        tm_parent_desc = f"Common.Beyond.dll::{matched_bases[0]}.get_instance(0) (via vtable {sorted(tm_overrides)})"
                    elif fallback_bases:
                        tm_parent_ok = True
                        tm_parent_desc = f"Common.Beyond.dll::{fallback_bases[0]}.get_instance(0) (generic Singleton fallback)"
                    else:
                        tm_parent_desc = "No generic Singleton`1 base with get_instance(0) found in Common.Beyond.dll"

        optional_results.append(
            {"target": "TimeManager.parent.get_instance(0)", "ok": tm_parent_ok, "reason": tm_parent_desc}
        )
        if tm_parent_ok:
            opt_ok += 1
        else:
            warnings.append(f"Optional hook missing: TimeManager parent get_instance(0) ({tm_parent_desc})")

        trainer_results: list[dict[str, Any]] = []
        trainer_ok = 0
        for asm, ns, cls, meth, argc in TRAINER_BRIDGE_HOOKS:
            ok, reason = check_target(asm, ns, cls, meth, argc)
            label = f"{asm}::{ns}.{cls}.{meth}({argc})"
            trainer_results.append({"target": label, "ok": ok, "reason": reason})
            if ok:
                trainer_ok += 1
            else:
                warnings.append(f"Trainer bridge hook missing: {label} ({reason})")

        details["critical"] = critical_results
        details["optional"] = optional_results
        details["trainerBridge"] = trainer_results
        details["criticalPassed"] = crit_ok
        details["criticalTotal"] = len(CRITICAL_MANAGED_HOOKS)
        details["optionalPassed"] = opt_ok
        details["optionalTotal"] = len(OPTIONAL_MANAGED_HOOKS) + 1
        details["trainerBridgePassed"] = trainer_ok
        details["trainerBridgeTotal"] = len(TRAINER_BRIDGE_HOOKS)

    elapsed_ms = (time.perf_counter() - t0) * 1000.0
    if errors:
        status = "FAIL"
        summary = f"critical {crit_ok}/{len(CRITICAL_MANAGED_HOOKS)}, optional {opt_ok}/{len(OPTIONAL_MANAGED_HOOKS) + 1}, trainer {trainer_ok}/{len(TRAINER_BRIDGE_HOOKS)} (v{version}, {td_stride}B) — {errors[0]}"
    elif warnings:
        status = "WARN"
        summary = f"critical {crit_ok}/{len(CRITICAL_MANAGED_HOOKS)}, optional {opt_ok}/{len(OPTIONAL_MANAGED_HOOKS) + 1}, trainer {trainer_ok}/{len(TRAINER_BRIDGE_HOOKS)} (v{version}, {td_stride}B)"
    else:
        status = "PASS"
        summary = f"critical {crit_ok}/{len(CRITICAL_MANAGED_HOOKS)}, optional {opt_ok}/{len(OPTIONAL_MANAGED_HOOKS) + 1}, trainer {trainer_ok}/{len(TRAINER_BRIDGE_HOOKS)} (v{version}, td_stride={td_stride}B)"

    return CheckResult(
        id=4,
        name="IL2CPP global-metadata.dat Hooks",
        status=status,
        summary=summary,
        details=details,
        warnings=warnings,
        errors=errors,
        elapsed_ms=elapsed_ms,
    )


# ---------------------------------------------------------------------------
# Pure-Stdlib Fast RFC 8439 ChaCha20 & Check 5: VFS BLC Probe
# ---------------------------------------------------------------------------

def chacha20_xor(data: bytes, key: bytes, nonce12: bytes, counter: int = 1) -> bytes:
    """Optimized pure-Python stdlib RFC 8439 ChaCha20 stream XOR."""
    n = len(data)
    if n == 0:
        return b""
    k0, k1, k2, k3, k4, k5, k6, k7 = struct.unpack("<8I", key)
    n0, n1, n2 = struct.unpack("<3I", nonce12)
    c0, c1, c2, c3 = 0x61707865, 0x3320646E, 0x79622D32, 0x6B206574
    pack16 = struct.Struct("<16I").pack
    nblocks = (n + 63) // 64
    blocks: list[bytes] = []

    for ctr in range(counter, counter + nblocks):
        x0, x1, x2, x3 = c0, c1, c2, c3
        x4, x5, x6, x7 = k0, k1, k2, k3
        x8, x9, x10, x11 = k4, k5, k6, k7
        x12, x13, x14, x15 = ctr & 0xFFFFFFFF, n0, n1, n2
        for _ in range(10):
            x0 = (x0 + x4) & 0xFFFFFFFF; x12 ^= x0; x12 = ((x12 << 16) | (x12 >> 16)) & 0xFFFFFFFF
            x8 = (x8 + x12) & 0xFFFFFFFF; x4 ^= x8; x4 = ((x4 << 12) | (x4 >> 20)) & 0xFFFFFFFF
            x0 = (x0 + x4) & 0xFFFFFFFF; x12 ^= x0; x12 = ((x12 << 8) | (x12 >> 24)) & 0xFFFFFFFF
            x8 = (x8 + x12) & 0xFFFFFFFF; x4 ^= x8; x4 = ((x4 << 7) | (x4 >> 25)) & 0xFFFFFFFF

            x1 = (x1 + x5) & 0xFFFFFFFF; x13 ^= x1; x13 = ((x13 << 16) | (x13 >> 16)) & 0xFFFFFFFF
            x9 = (x9 + x13) & 0xFFFFFFFF; x5 ^= x9; x5 = ((x5 << 12) | (x5 >> 20)) & 0xFFFFFFFF
            x1 = (x1 + x5) & 0xFFFFFFFF; x13 ^= x1; x13 = ((x13 << 8) | (x13 >> 24)) & 0xFFFFFFFF
            x9 = (x9 + x13) & 0xFFFFFFFF; x5 ^= x9; x5 = ((x5 << 7) | (x5 >> 25)) & 0xFFFFFFFF

            x2 = (x2 + x6) & 0xFFFFFFFF; x14 ^= x2; x14 = ((x14 << 16) | (x14 >> 16)) & 0xFFFFFFFF
            x10 = (x10 + x14) & 0xFFFFFFFF; x6 ^= x10; x6 = ((x6 << 12) | (x6 >> 20)) & 0xFFFFFFFF
            x2 = (x2 + x6) & 0xFFFFFFFF; x14 ^= x2; x14 = ((x14 << 8) | (x14 >> 24)) & 0xFFFFFFFF
            x10 = (x10 + x14) & 0xFFFFFFFF; x6 ^= x10; x6 = ((x6 << 7) | (x6 >> 25)) & 0xFFFFFFFF

            x3 = (x3 + x7) & 0xFFFFFFFF; x15 ^= x3; x15 = ((x15 << 16) | (x15 >> 16)) & 0xFFFFFFFF
            x11 = (x11 + x15) & 0xFFFFFFFF; x7 ^= x11; x7 = ((x7 << 12) | (x7 >> 20)) & 0xFFFFFFFF
            x3 = (x3 + x7) & 0xFFFFFFFF; x15 ^= x3; x15 = ((x15 << 8) | (x15 >> 24)) & 0xFFFFFFFF
            x11 = (x11 + x15) & 0xFFFFFFFF; x7 ^= x11; x7 = ((x7 << 7) | (x7 >> 25)) & 0xFFFFFFFF

            x0 = (x0 + x5) & 0xFFFFFFFF; x15 ^= x0; x15 = ((x15 << 16) | (x15 >> 16)) & 0xFFFFFFFF
            x10 = (x10 + x15) & 0xFFFFFFFF; x5 ^= x10; x5 = ((x5 << 12) | (x5 >> 20)) & 0xFFFFFFFF
            x0 = (x0 + x5) & 0xFFFFFFFF; x15 ^= x0; x15 = ((x15 << 8) | (x15 >> 24)) & 0xFFFFFFFF
            x10 = (x10 + x15) & 0xFFFFFFFF; x5 ^= x10; x5 = ((x5 << 7) | (x5 >> 25)) & 0xFFFFFFFF

            x1 = (x1 + x6) & 0xFFFFFFFF; x12 ^= x1; x12 = ((x12 << 16) | (x12 >> 16)) & 0xFFFFFFFF
            x11 = (x11 + x12) & 0xFFFFFFFF; x6 ^= x11; x6 = ((x6 << 12) | (x6 >> 20)) & 0xFFFFFFFF
            x1 = (x1 + x6) & 0xFFFFFFFF; x12 ^= x1; x12 = ((x12 << 8) | (x12 >> 24)) & 0xFFFFFFFF
            x11 = (x11 + x12) & 0xFFFFFFFF; x6 ^= x11; x6 = ((x6 << 7) | (x6 >> 25)) & 0xFFFFFFFF

            x2 = (x2 + x7) & 0xFFFFFFFF; x13 ^= x2; x13 = ((x13 << 16) | (x13 >> 16)) & 0xFFFFFFFF
            x8 = (x8 + x13) & 0xFFFFFFFF; x7 ^= x8; x7 = ((x7 << 12) | (x7 >> 20)) & 0xFFFFFFFF
            x2 = (x2 + x7) & 0xFFFFFFFF; x13 ^= x2; x13 = ((x13 << 8) | (x13 >> 24)) & 0xFFFFFFFF
            x8 = (x8 + x13) & 0xFFFFFFFF; x7 ^= x8; x7 = ((x7 << 7) | (x7 >> 25)) & 0xFFFFFFFF

            x3 = (x3 + x4) & 0xFFFFFFFF; x14 ^= x3; x14 = ((x14 << 16) | (x14 >> 16)) & 0xFFFFFFFF
            x9 = (x9 + x14) & 0xFFFFFFFF; x4 ^= x9; x4 = ((x4 << 12) | (x4 >> 20)) & 0xFFFFFFFF
            x3 = (x3 + x4) & 0xFFFFFFFF; x14 ^= x3; x14 = ((x14 << 8) | (x14 >> 24)) & 0xFFFFFFFF
            x9 = (x9 + x14) & 0xFFFFFFFF; x4 ^= x9; x4 = ((x4 << 7) | (x4 >> 25)) & 0xFFFFFFFF

        blocks.append(
            pack16(
                (x0 + c0) & 0xFFFFFFFF,
                (x1 + c1) & 0xFFFFFFFF,
                (x2 + c2) & 0xFFFFFFFF,
                (x3 + c3) & 0xFFFFFFFF,
                (x4 + k0) & 0xFFFFFFFF,
                (x5 + k1) & 0xFFFFFFFF,
                (x6 + k2) & 0xFFFFFFFF,
                (x7 + k3) & 0xFFFFFFFF,
                (x8 + k4) & 0xFFFFFFFF,
                (x9 + k5) & 0xFFFFFFFF,
                (x10 + k6) & 0xFFFFFFFF,
                (x11 + k7) & 0xFFFFFFFF,
                (x12 + ctr) & 0xFFFFFFFF,
                (x13 + n0) & 0xFFFFFFFF,
                (x14 + n1) & 0xFFFFFFFF,
                (x15 + n2) & 0xFFFFFFFF,
            )
        )

    ks = b"".join(blocks)[:n]
    return (int.from_bytes(data, "big") ^ int.from_bytes(ks, "big")).to_bytes(n, "big")


def _probe_single_blc(blc_path: Path, full_blc: bool) -> dict[str, Any]:
    file_size = blc_path.stat().st_size
    if file_size < BLC_NONCE_LEN + 36:
        raise ValueError(f"Truncated BLC file ({file_size}B): {blc_path}")

    do_full = full_blc or (file_size <= BLC_FULL_DECRYPT_LIMIT)
    with blc_path.open("rb") as f:
        nonce = f.read(BLC_NONCE_LEN)
        payload = f.read() if do_full else f.read(BLC_PREFIX_PROBE_BYTES)

    dec = chacha20_xor(payload, VFS_CHACHA_KEY, nonce, counter=1)
    crc_verified = False
    if do_full:
        expected_crc = struct.unpack_from("<I", dec, len(dec) - 4)[0]
        plain = dec[:-4]
        actual_crc = zlib.crc32(plain) & 0xFFFFFFFF
        if actual_crc != expected_crc:
            raise ValueError(f"CRC32 mismatch (expected 0x{expected_crc:08X}, got 0x{actual_crc:08X})")
        crc_verified = True
    else:
        plain = dec

    off = 0
    raw_ver = struct.unpack_from("<i", plain, off)[0]
    off += 4
    if raw_ver < 11:
        code_ver = raw_ver
        catalog_ver = struct.unpack_from("<i", plain, off)[0]
        off += 4
    else:
        code_ver = 3
        catalog_ver = raw_ver

    if code_ver not in (1, 2, 3, 4, 5):
        raise ValueError(f"Unsupported VFS code_version={code_ver} (key or format changed?)")

    name_len = struct.unpack_from("<H", plain, off)[0]
    off += 2
    if not (1 <= name_len <= 128) or off + name_len + 25 > len(plain):
        raise ValueError(f"Invalid BLC block name length {name_len}")
    block_name = plain[off : off + name_len].decode("utf-8")
    if not all(32 <= ord(ch) < 127 for ch in block_name):
        raise ValueError(f"Non-ASCII BLC block name {block_name!r}")
    off += name_len

    _dir_hash, file_cnt, _chunks_len, _bt, chunk_cnt = struct.unpack_from("<qiqBi", plain, off)
    off += 25
    if file_cnt < 0 or chunk_cnt <= 0:
        raise ValueError(f"Invalid header counts: file_cnt={file_cnt}, chunk_cnt={chunk_cnt}")

    tag_size = 8 if code_ver >= 5 else (4 if code_ver == 4 else 0)
    parsed_files = 0
    sample_path = ""
    chunk_hdr_sz = 16 + 16 + 9 + tag_size + 4

    for _ in range(chunk_cnt):
        if off + chunk_hdr_sz > len(plain):
            if do_full:
                raise ValueError("Unexpected EOF while parsing chunk header")
            break
        off += 16 + 16 + 9 + tag_size
        fc = struct.unpack_from("<i", plain, off)[0]
        off += 4
        if fc < 0 or fc > file_cnt:
            raise ValueError(f"Invalid chunk file count {fc} (total file_cnt={file_cnt})")

        for _ in range(fc):
            if off + 2 > len(plain):
                if do_full:
                    raise ValueError("Unexpected EOF while parsing filename length")
                break
            fn_len = struct.unpack_from("<H", plain, off)[0]
            if not (1 <= fn_len <= 1024):
                raise ValueError(f"Invalid VFS filename length {fn_len}")
            entry_min = 2 + fn_len + 8 + 16 + 16 + 18
            if off + entry_min > len(plain):
                if do_full:
                    raise ValueError("Unexpected EOF while parsing file entry")
                break
            off += 2
            fn = plain[off : off + fn_len].decode("utf-8")
            off += fn_len
            off += 8 + 16 + 16
            f_off, f_len, _f_bt, use_enc = struct.unpack_from("<qqBB", plain, off)
            off += 18
            if f_off < 0 or f_len < 0 or use_enc not in (0, 1):
                raise ValueError(f"Corrupt VFS entry metadata for {fn!r}")
            extra = (8 if use_enc != 0 else 0) + tag_size
            if off + extra > len(plain):
                if do_full:
                    raise ValueError("Unexpected EOF while parsing iv_seed/tag")
                break
            off += extra
            if not sample_path:
                sample_path = fn
            parsed_files += 1
        else:
            continue
        break

    if do_full and parsed_files != file_cnt:
        raise ValueError(f"File count mismatch: parsed {parsed_files} vs header {file_cnt}")
    if not do_full and parsed_files == 0 and file_cnt > 0:
        raise ValueError("Prefix probe parsed 0 entries from non-empty BLC")

    return {
        "path": str(blc_path),
        "sizeBytes": file_size,
        "mode": "full+crc32" if crc_verified else f"prefix-{BLC_PREFIX_PROBE_BYTES // 1024}KiB",
        "codeVersion": code_ver,
        "catalogVersion": catalog_ver,
        "blockName": block_name,
        "fileCount": file_cnt,
        "chunkCount": chunk_cnt,
        "parsedEntries": parsed_files,
        "sampleEntry": sample_path,
        "ok": True,
    }


def run_check_5_vfs_blc_probe(data_root: Path, full_blc: bool) -> CheckResult:
    t0 = time.perf_counter()
    probes: list[dict[str, Any]] = []
    errors: list[str] = []

    required_targets = (
        ("StreamingAssets", "42A8FCA6"),
        ("StreamingAssets", "775A31D1"),
    )
    optional_targets = (
        ("Persistent", "42A8FCA6"),
        ("Persistent", "775A31D1"),
    )

    for folder, block_id in required_targets:
        p = data_root / folder / "VFS" / block_id / f"{block_id}.blc"
        if not p.is_file():
            errors.append(f"Missing required VFS catalog: {folder}/VFS/{block_id}/{block_id}.blc")
            probes.append({"source": folder, "blockId": block_id, "path": str(p), "ok": False, "error": "missing"})
            continue
        try:
            info = _probe_single_blc(p, full_blc=full_blc)
            info["source"] = folder
            info["blockId"] = block_id
            probes.append(info)
        except Exception as exc:
            errors.append(f"{folder}/{block_id}.blc decrypt/parse failed: {exc}")
            probes.append({"source": folder, "blockId": block_id, "path": str(p), "ok": False, "error": str(exc)})

    for folder, block_id in optional_targets:
        p = data_root / folder / "VFS" / block_id / f"{block_id}.blc"
        if not p.is_file():
            continue
        try:
            info = _probe_single_blc(p, full_blc=full_blc)
            info["source"] = folder
            info["blockId"] = block_id
            probes.append(info)
        except Exception as exc:
            errors.append(f"{folder}/{block_id}.blc decrypt/parse failed: {exc}")
            probes.append({"source": folder, "blockId": block_id, "path": str(p), "ok": False, "error": str(exc)})

    elapsed_ms = (time.perf_counter() - t0) * 1000.0
    ok_cnt = sum(1 for pr in probes if pr.get("ok"))
    details = {"probes": probes, "passed": ok_cnt, "total": len(probes)}

    if errors:
        return CheckResult(
            id=5,
            name="VFS ChaCha20 BLC Probe",
            status="FAIL",
            summary=f"{ok_cnt}/{len(probes)} BLCs ok — {errors[0]}",
            details=details,
            errors=errors,
            elapsed_ms=elapsed_ms,
        )

    brief = ", ".join(
        f"{pr['source'][0]}:{pr['blockName']}(v{pr['codeVersion']},{pr['fileCount']}f,{pr['mode']})"
        for pr in probes
    )
    return CheckResult(
        id=5,
        name="VFS ChaCha20 BLC Probe",
        status="PASS",
        summary=f"{ok_cnt}/{len(probes)} BLCs decrypted & parsed [{brief}]",
        details=details,
        elapsed_ms=elapsed_ms,
    )


# ---------------------------------------------------------------------------
# Safe ClientVersion.json Writer
# ---------------------------------------------------------------------------

def write_client_version_config(config_path: Path, extracted: dict[str, Any]) -> dict[str, Any]:
    """Create or safely update ClientVersion.json, touching ONLY deterministic version fields."""
    existed = config_path.is_file()
    if existed:
        doc = json.loads(config_path.read_text(encoding="utf-8-sig"))
        if not isinstance(doc, dict):
            raise ValueError(f"Existing {config_path} is not a JSON object")
    else:
        doc = json.loads(json.dumps(DEFAULT_CLIENT_VERSION_CONFIG))

    updatable_fields = (
        "clientVersion",
        "gameVersion",
        "region",
        "appId",
        "initialResVersion",
        "mainResVersion",
        "resVersion",
    )
    updated_keys: list[str] = []
    for k in updatable_fields:
        v = extracted.get(k)
        if isinstance(v, str) and v.strip():
            if doc.get(k) != v:
                updated_keys.append(k)
            doc[k] = v

    config_path.parent.mkdir(parents=True, exist_ok=True)
    config_path.write_text(json.dumps(doc, ensure_ascii=False, indent=2) + "\n", encoding="utf-8")
    return {
        "path": str(config_path),
        "action": "updated" if existed else "created",
        "updatedKeys": updated_keys,
        "config": doc,
    }


# ---------------------------------------------------------------------------
# Output Formatters (Stdout Table, Markdown, JSON)
# ---------------------------------------------------------------------------

def format_stdout_report(report: dict[str, Any]) -> str:
    meta = report["metadata"]
    checks: list[dict[str, Any]] = report["checks"]
    lines: list[str] = []

    lines.append("=" * 94)
    lines.append(" Arknights: Endfield Client Inspector & LR/C Compatibility Preflight")
    lines.append("=" * 94)
    lines.append(f" Client Dir      : {report['clientDir']}")
    lines.append(f" LR/C DLL        : {report['lrcDll']}")
    lines.append(f" Unity Engine    : {meta.get('unityVersion') or '?'}")
    bundle_note = (
        f" (PlayerSettings.bundleVersion={meta.get('bundleVersion')}, "
        f"{'MATCH' if meta.get('versionCrossCheckOk') else 'MISMATCH!'})"
        if meta.get("bundleVersion")
        else ""
    )
    lines.append(f" Client Version  : {meta.get('clientVersion') or '?'}{bundle_note}")
    lines.append(
        f" Game / Branch   : gameVersion={meta.get('gameVersion') or '?'} | "
        f"branch={meta.get('branch') or '?'} "
        f"({meta.get('branchVersionMajor')}.{meta.get('branchVersionMinor')}) | "
        f"CL={meta.get('lastCL') or '?'}"
    )
    lines.append(f" Dev Version     : {meta.get('devVersion') or '?'}")
    lines.append(
        f" Region / AppId  : {meta.get('region') or '?'} | appId={meta.get('appId') or '?'} | "
        f"remoteBoot={meta.get('remoteBootHost') or '?'}"
    )
    lines.append(
        f" Res Version     : {meta.get('resVersion') or '?'} "
        f"(initial={meta.get('initialResVersion') or '?'} [{meta.get('initialSource')}], "
        f"main={meta.get('mainResVersion') or '?'} [{meta.get('mainSource')}])"
    )
    lines.append(f" game_files MD5  : {meta.get('gameFilesMd5') or '(not found)'} (informational)")
    lines.append("-" * 94)

    hdr = f" {'#':<2} | {'Check':<33} | {'Status':<6} | {'Time':>7} | Details"
    lines.append(hdr)
    lines.append("-" * 94)
    for chk in checks:
        t_str = f"{chk['elapsed_ms']:.1f}ms"
        lines.append(
            f" {chk['id']:<2} | {chk['name']:<33} | {chk['status']:<6} | {t_str:>7} | {chk['summary']}"
        )
        for err in chk.get("errors", []):
            lines.append(f"    |   [ERR]  {err}")
        for warn in chk.get("warnings", []):
            lines.append(f"    |   [WARN] {warn}")
    lines.append("-" * 94)

    if report.get("writeConfig"):
        wc = report["writeConfig"]
        lines.append(
            f" Config Written  : {wc['path']} ({wc['action']}, updated={wc['updatedKeys'] or 'none'})"
        )

    s = report["summary"]
    lines.append(
        f" OVERALL: {s['overall']} | Fatal: {s['fatalCount']} | Warnings: {s['warnCount']} | "
        f"Elapsed: {s['elapsedSeconds']:.2f}s"
    )
    lines.append("=" * 94)
    return "\n".join(lines)


def format_markdown_report(report: dict[str, Any]) -> str:
    meta = report["metadata"]
    checks: list[dict[str, Any]] = report["checks"]
    s = report["summary"]
    lines = [
        "# Endfield Client Inspection & Compatibility Report",
        "",
        f"- **Overall**: `{s['overall']}` (Fatal: `{s['fatalCount']}`, Warnings: `{s['warnCount']}`, Elapsed: `{s['elapsedSeconds']:.2f}s`)",
        f"- **Client Dir**: `{report['clientDir']}`",
        f"- **LR/C DLL**: `{report['lrcDll']}`",
        "",
        "## Extracted Client Metadata",
        "",
        "| Field | Value |",
        "| :--- | :--- |",
        f"| `clientVersion` | `{meta.get('clientVersion')}` |",
        f"| `bundleVersion` (PlayerSettings) | `{meta.get('bundleVersion')}` (cross-check: `{'MATCH' if meta.get('versionCrossCheckOk') else 'MISMATCH'}`) |",
        f"| `gameVersion` | `{meta.get('gameVersion')}` |",
        f"| `unityVersion` | `{meta.get('unityVersion')}` |",
        f"| `devVersion` | `{meta.get('devVersion')}` |",
        f"| `branch` | `{meta.get('branch')}` (`{meta.get('branchVersionMajor')}.{meta.get('branchVersionMinor')}`) |",
        f"| `lastCL` / `lastEngineCL` | `{meta.get('lastCL')}` / `{meta.get('lastEngineCL')}` |",
        f"| `region` / `appId` | `{meta.get('region')}` / `{meta.get('appId')}` (`{meta.get('remoteBootHost')}`) |",
        f"| `initialResVersion` | `{meta.get('initialResVersion')}` ({meta.get('initialSource')}) |",
        f"| `mainResVersion` | `{meta.get('mainResVersion')}` ({meta.get('mainSource')}) |",
        f"| `resVersion` | `{meta.get('resVersion')}` |",
        f"| `game_files` MD5 | `{meta.get('gameFilesMd5')}` |",
        "",
        "## Compatibility Preflight Checks",
        "",
        "| # | Check | Status | Time | Summary |",
        "| :-: | :--- | :-: | --: | :--- |",
    ]
    for chk in checks:
        lines.append(
            f"| {chk['id']} | {chk['name']} | **{chk['status']}** | {chk['elapsed_ms']:.1f}ms | {chk['summary']} |"
        )
    lines.append("")
    return "\n".join(lines)


# ---------------------------------------------------------------------------
# Main Entrypoint
# ---------------------------------------------------------------------------

def main(argv: list[str] | None = None) -> int:
    if hasattr(sys.stdout, "reconfigure"):
        try:
            sys.stdout.reconfigure(encoding="utf-8", errors="replace")
        except Exception:
            pass

    repo_root = Path(__file__).resolve().parent.parent.parent
    default_client_dir = _resolve_default_client_dir(repo_root)
    default_lrc_dll = repo_root / "client" / "zig-out" / "bin" / "gfsdk.dll"

    parser = argparse.ArgumentParser(
        description="Read-only Endfield client version sniffer & 5-check LR/C compatibility preflight."
    )
    parser.add_argument(
        "--client-dir",
        type=Path,
        default=default_client_dir,
        help=f"Cloned Endfield client root (default: {default_client_dir})",
    )
    parser.add_argument(
        "--lrc-dll",
        type=Path,
        default=default_lrc_dll,
        help=f"Built LR/C proxy DLL path (default: {default_lrc_dll})",
    )
    parser.add_argument(
        "--write-config",
        type=Path,
        default=None,
        help="Safely create or update ClientVersion.json with extracted version fields",
    )
    parser.add_argument(
        "--json-out",
        type=Path,
        default=None,
        help="Write full inspection report as JSON",
    )
    parser.add_argument(
        "--md-out",
        type=Path,
        default=None,
        help="Write inspection report as Markdown",
    )
    parser.add_argument(
        "--full-blc",
        action="store_true",
        help="Decrypt and CRC32-verify entire multi-MB BLC files instead of fast prefix probe",
    )
    args = parser.parse_args(argv)

    t_start = time.perf_counter()
    try:
        client_dir, data_root = _assert_safe_client_dir(args.client_dir)
    except Exception as exc:
        print(f"[ERROR] {exc}", file=sys.stderr)
        return 1

    # --- Phase 1: Version & Metadata Extraction ---
    global_opts = extract_global_options(data_root)
    ggm = extract_globalgamemanagers(data_root)
    boot = extract_boot_config(data_root)
    res_vers = extract_res_versions(data_root, global_opts.get("_resVersion"))
    game_files_md5 = compute_file_md5(client_dir / "game_files")

    pkg_version = global_opts.get("_pkgVersion") or ggm.get("bundleVersion")
    bundle_version = ggm.get("bundleVersion")
    version_cross_check_ok = (
        bool(pkg_version) and bool(bundle_version) and (pkg_version == bundle_version)
    )

    metadata: dict[str, Any] = {
        "clientVersion": pkg_version,
        "bundleVersion": bundle_version,
        "versionCrossCheckOk": version_cross_check_ok,
        "gameVersion": global_opts.get("_gameVersion"),
        "unityVersion": ggm.get("unityVersion") or global_opts.get("unityVersion"),
        "devVersion": global_opts.get("_devVersion"),
        "branch": global_opts.get("_branch"),
        "branchVersionMajor": global_opts.get("_branchVersionMajor"),
        "branchVersionMinor": global_opts.get("_branchVersionMinor"),
        "lastCL": global_opts.get("_lastCL"),
        "lastEngineCL": global_opts.get("_lastEngineCL"),
        "globalOptionsResVersion": global_opts.get("_resVersion"),
        "selectedServer": global_opts.get("_selectedServer"),
        "globalOptionsLocator": global_opts.get("locator"),
        "region": boot.get("region"),
        "appId": boot.get("appId"),
        "remoteBootHost": boot.get("remoteBootHost"),
        "initialResVersion": res_vers.get("initialResVersion"),
        "initialSource": res_vers.get("initialSource"),
        "mainResVersion": res_vers.get("mainResVersion"),
        "mainSource": res_vers.get("mainSource"),
        "resVersion": res_vers.get("resVersion"),
        "gameFilesMd5": game_files_md5,
        "companyName": ggm.get("companyName"),
        "productName": ggm.get("productName"),
    }

    # --- Phase 2: 5-Check LR/C & VFS Compatibility Preflight ---
    lrc_dll = args.lrc_dll.resolve()
    checks: list[CheckResult] = [
        run_check_1_sdk_parity(client_dir, lrc_dll, metadata.get("region")),
        run_check_2_onechannel_hook(client_dir),
        run_check_3_gameassembly_il2cpp(client_dir),
        run_check_4_il2cpp_metadata(data_root),
        run_check_5_vfs_blc_probe(data_root, full_blc=args.full_blc),
    ]

    fatal_count = sum(1 for c in checks if c.status == "FAIL")
    warn_count = sum(1 for c in checks if c.status == "WARN")
    if metadata.get("bundleVersion") and not version_cross_check_ok:
        warn_count += 1
        checks[0].warnings.append(
            f"clientVersion mismatch: GlobalOptions._pkgVersion={pkg_version!r} vs PlayerSettings.bundleVersion={bundle_version!r}"
        )

    # --- Phase 3: Optional ClientVersion.json Write ---
    write_cfg_result: dict[str, Any] | None = None
    if args.write_config is not None:
        write_cfg_result = write_client_version_config(args.write_config, metadata)

    elapsed_total = time.perf_counter() - t_start
    overall = "FAIL" if fatal_count > 0 else ("WARN" if warn_count > 0 else "PASS")

    report: dict[str, Any] = {
        "clientDir": str(client_dir),
        "lrcDll": str(lrc_dll),
        "metadata": metadata,
        "checks": [asdict(c) for c in checks],
        "writeConfig": write_cfg_result,
        "summary": {
            "overall": overall,
            "fatalCount": fatal_count,
            "warnCount": warn_count,
            "elapsedSeconds": round(elapsed_total, 4),
        },
    }

    if args.json_out is not None:
        args.json_out.parent.mkdir(parents=True, exist_ok=True)
        args.json_out.write_text(json.dumps(report, ensure_ascii=False, indent=2) + "\n", encoding="utf-8")

    if args.md_out is not None:
        args.md_out.parent.mkdir(parents=True, exist_ok=True)
        args.md_out.write_text(format_markdown_report(report), encoding="utf-8")

    print(format_stdout_report(report))
    return 0 if fatal_count == 0 else 1


if __name__ == "__main__":
    raise SystemExit(main())
