#!/usr/bin/env python3
"""Offline IL2CPP Protobuf & Enum Extractor + Diff Engine for Arknights: Endfield.

Pure Python stdlib (zero third-party dependencies, ~0.3s runtime). Reads strictly
read-only from an isolated client copy (NEVER touching Hypergryph Launcher):
  - Endfield_Data/il2cpp_data/Metadata/global-metadata.dat
  - GameAssembly.dll (optional; enables 100.0% generic field resolution)

Capabilities:
  1. Extracts all critical gameplay & protocol enums (Proto.CSMessageID,
     Proto.SCMessageID, Proto.CODE, Beyond.GEnums.{UnlockSystemType, BitsetType,
     FCNodeType, FCComponentType, FCComponentPos, FacBuildingType, MissionState,
     MissionType}, Beyond.Gameplay.TechState).
  2. Extracts 100% of Protobuf messages & enums in Beyond.Network.Proto.dll
     ([ProtoContract], [ProtoMember], [ProtoMap], [ProtoEnum], *OneofCase +
     __pbn__*, Proto.ProtoBytes, Proto.RepeatedField<T>,
     Proto.ScalarRepeatedField<T>, Proto.MapField<K, V>).
  3. Diffs against an existing .proto file (--diff-proto) and/or a previous JSON
     snapshot (--diff-snapshot), emitting JSON (--json-out) and Markdown
     (--md-out) reports.
  4. Optionally emits a clean drop-in proto3 schema (--emit-proto) on Day 0 of a
     new game version, preserving CS_LOGIN/SC_LOGIN field names when a reference
     .proto is supplied.
"""
from __future__ import annotations

import argparse
import json
import mmap
import os
import re
import struct
import sys
import time
from dataclasses import dataclass, field
from pathlib import Path
from typing import Any


# ---------------------------------------------------------------------------
# Constants & Configuration
# ---------------------------------------------------------------------------

IL2CPP_MAGIC = 0xFAB11BAF
EXPECTED_METADATA_VERSION = 29

# Known obfuscated login packet names in Beyond.Network.Proto.dll.
OBFUSCATED_MESSAGE_ALIASES: dict[str, str] = {
    "MSG_A1": "CS_LOGIN",
    "MSG_B1": "SC_LOGIN",
}

# Field names inside aliased obfuscated login messages matching this pattern
# (a1..a25, f1..f14) are treated as expected obfuscation rather than semantic renames
# unless --strict-names is specified.
OBFUSCATED_FIELD_RE = re.compile(r"^[af]\d+$")

PROTO_ASSEMBLY_NAME = "Beyond.Network.Proto.dll"

# Critical gameplay enums tracked across client versions (outside Proto namespace).
GAMEPLAY_ENUM_TARGETS: tuple[tuple[str, str], ...] = (
    ("Beyond.GEnums", "UnlockSystemType"),
    ("Beyond.GEnums", "BitsetType"),
    ("Beyond.GEnums", "FCNodeType"),
    ("Beyond.GEnums", "FCComponentType"),
    ("Beyond.GEnums", "FCComponentPos"),
    ("Beyond.GEnums", "FacBuildingType"),
    ("Beyond.Gameplay", "TechState"),
    ("Beyond.GEnums", "MissionState"),
    ("Beyond.GEnums", "MissionType"),
)

# Highlighted core protocol enums (also included in the full Proto enum set).
CORE_PROTO_ENUMS: tuple[str, ...] = ("CSMessageID", "SCMessageID", "CODE")

# IL2CPP element type enum constants (Il2CppTypeEnum).
IL2CPP_TYPE_BOOLEAN = 0x02
IL2CPP_TYPE_CHAR = 0x03
IL2CPP_TYPE_I1 = 0x04
IL2CPP_TYPE_U1 = 0x05
IL2CPP_TYPE_I2 = 0x06
IL2CPP_TYPE_U2 = 0x07
IL2CPP_TYPE_I4 = 0x08
IL2CPP_TYPE_U4 = 0x09
IL2CPP_TYPE_I8 = 0x0A
IL2CPP_TYPE_U8 = 0x0B
IL2CPP_TYPE_R4 = 0x0C
IL2CPP_TYPE_R8 = 0x0D
IL2CPP_TYPE_STRING = 0x0E
IL2CPP_TYPE_VALUETYPE = 0x11
IL2CPP_TYPE_CLASS = 0x12
IL2CPP_TYPE_GENERICINST = 0x15
IL2CPP_TYPE_OBJECT = 0x1C
IL2CPP_TYPE_SZARRAY = 0x1D
IL2CPP_TYPE_BOXED = 0x51
IL2CPP_TYPE_ENUM = 0x55
IL2CPP_TYPE_IL2CPP_TYPE_INDEX = 0xFF

IL2CPP_PRIMITIVE_TO_PROTO: dict[int, str] = {
    IL2CPP_TYPE_BOOLEAN: "bool",
    IL2CPP_TYPE_I1: "int32",
    IL2CPP_TYPE_U1: "uint32",
    IL2CPP_TYPE_I2: "int32",
    IL2CPP_TYPE_U2: "uint32",
    IL2CPP_TYPE_I4: "int32",
    IL2CPP_TYPE_U4: "uint32",
    IL2CPP_TYPE_I8: "int64",
    IL2CPP_TYPE_U8: "uint64",
    IL2CPP_TYPE_R4: "float",
    IL2CPP_TYPE_R8: "double",
    IL2CPP_TYPE_STRING: "string",
}

CS_PRIMITIVE_TO_PROTO: dict[tuple[str, str], str] = {
    ("System", "Boolean"): "bool",
    ("System", "SByte"): "int32",
    ("System", "Byte"): "uint32",
    ("System", "Int16"): "int32",
    ("System", "UInt16"): "uint32",
    ("System", "Int32"): "int32",
    ("System", "UInt32"): "uint32",
    ("System", "Int64"): "int64",
    ("System", "UInt64"): "uint64",
    ("System", "Single"): "float",
    ("System", "Double"): "double",
    ("System", "String"): "string",
    ("Proto", "ProtoBytes"): "bytes",
}

CS_INT_TO_BLOB_TYPE: dict[str, int] = {
    "SByte": IL2CPP_TYPE_I1,
    "Byte": IL2CPP_TYPE_U1,
    "Int16": IL2CPP_TYPE_I2,
    "UInt16": IL2CPP_TYPE_U2,
    "Int32": IL2CPP_TYPE_I4,
    "UInt32": IL2CPP_TYPE_U4,
    "Int64": IL2CPP_TYPE_I8,
    "UInt64": IL2CPP_TYPE_U8,
}

# protobuf-net DataFormat enum values.
DATA_FORMAT_ZIGZAG = 1
DATA_FORMAT_FIXED_SIZE = 3

FORBIDDEN_PATH_TOKEN = "hypergryph launcher"


# ---------------------------------------------------------------------------
# Safety Guard & Helpers
# ---------------------------------------------------------------------------

def assert_safe_client_path(path: Path, label: str = "--client-dir") -> Path:
    """Strictly block any path (raw or symlink/junction-resolved) under Hypergryph Launcher."""
    raw_str = str(path)
    resolved = path.resolve(strict=False)
    resolved_str = str(resolved)
    real_str = os.path.realpath(raw_str)
    for candidate in (raw_str, resolved_str, real_str):
        if FORBIDDEN_PATH_TOKEN in candidate.lower():
            raise SystemExit(
                f"[SAFETY BLOCK] Refusing to access {label} inside Hypergryph Launcher: {candidate}\n"
                "Always point --client-dir at an isolated read-only client copy "
                "(e.g., D:\\ArknightsEndifieldClient_1.7.2)."
            )
    return resolved


def camel_to_snake(name: str) -> str:
    s = re.sub(r"(.)([A-Z][a-z]+)", r"\1_\2", name)
    return re.sub(r"([a-z0-9])([A-Z])", r"\1_\2", s).lower()


def normalize_ident(name: str) -> str:
    return name.replace("_", "").lower()


def apply_data_format(proto_type: str, data_format: int | None) -> str:
    """Map protobuf-net DataFormat (ZigZag / FixedSize) onto proto3 scalar types."""
    if not data_format:
        return proto_type
    if data_format == DATA_FORMAT_ZIGZAG:
        if proto_type == "int32":
            return "sint32"
        if proto_type == "int64":
            return "sint64"
    elif data_format == DATA_FORMAT_FIXED_SIZE:
        if proto_type == "int32":
            return "sfixed32"
        if proto_type == "uint32":
            return "fixed32"
        if proto_type == "int64":
            return "sfixed64"
        if proto_type == "uint64":
            return "fixed64"
    return proto_type


def read_compressed_uint32(buf: bytes | memoryview | mmap.mmap, pos: int) -> tuple[int, int]:
    b0 = buf[pos]
    if (b0 & 0x80) == 0:
        return b0, pos + 1
    if (b0 & 0xC0) == 0x80:
        return ((b0 & 0x3F) << 8) | buf[pos + 1], pos + 2
    if (b0 & 0xE0) == 0xC0:
        val = (
            ((b0 & 0x1F) << 24)
            | (buf[pos + 1] << 16)
            | (buf[pos + 2] << 8)
            | buf[pos + 3]
        )
        return val, pos + 4
    if b0 == 0xF0:
        return struct.unpack_from("<I", buf, pos + 1)[0], pos + 5
    if b0 == 0xFE:
        return 0xFFFFFFFE, pos + 1
    if b0 == 0xFF:
        return 0xFFFFFFFF, pos + 1
    raise ValueError(f"Invalid IL2CPP compressed uint32 lead byte 0x{b0:02X} at 0x{pos:X}")


def read_compressed_int32(buf: bytes | memoryview | mmap.mmap, pos: int) -> tuple[int, int]:
    enc, pos = read_compressed_uint32(buf, pos)
    if enc == 0xFFFFFFFF:
        return -2147483648, pos
    if enc & 1:
        return -((enc >> 1) + 1), pos
    return enc >> 1, pos


# ---------------------------------------------------------------------------
# Data Models
# ---------------------------------------------------------------------------

@dataclass(frozen=True)
class ProtoField:
    tag: int
    name: str
    proto_type: str
    label: str  # "singular" | "repeated" | "map"
    oneof: str | None = None
    is_packed: bool = False

    def wire_signature(self) -> tuple[str, str]:
        return (self.label, self.proto_type)

    def to_dict(self) -> dict[str, Any]:
        d: dict[str, Any] = {
            "tag": self.tag,
            "name": self.name,
            "type": self.proto_type,
            "label": self.label,
        }
        if self.oneof is not None:
            d["oneof"] = self.oneof
        if self.is_packed:
            d["is_packed"] = True
        return d

    @classmethod
    def from_dict(cls, d: dict[str, Any]) -> ProtoField:
        return cls(
            tag=int(d["tag"]),
            name=str(d["name"]),
            proto_type=str(d["type"]),
            label=str(d.get("label", "singular")),
            oneof=d.get("oneof"),
            is_packed=bool(d.get("is_packed", False)),
        )


@dataclass
class ProtoMessage:
    name: str
    original_name: str
    fields: list[ProtoField] = field(default_factory=list)

    def to_dict(self) -> dict[str, Any]:
        d: dict[str, Any] = {
            "fields": [f.to_dict() for f in self.fields],
        }
        if self.original_name != self.name:
            d["original_name"] = self.original_name
        return d

    @classmethod
    def from_dict(cls, name: str, d: dict[str, Any]) -> ProtoMessage:
        return cls(
            name=name,
            original_name=str(d.get("original_name", name)),
            fields=[ProtoField.from_dict(f) for f in d.get("fields", [])],
        )


@dataclass(frozen=True)
class EnumMember:
    name: str
    value: int
    proto_name: str | None = None

    def to_dict(self) -> dict[str, Any]:
        d: dict[str, Any] = {"name": self.name, "value": self.value}
        if self.proto_name and self.proto_name != self.name:
            d["proto_name"] = self.proto_name
        return d

    @classmethod
    def from_dict(cls, d: dict[str, Any]) -> EnumMember:
        return cls(
            name=str(d["name"]),
            value=int(d["value"]),
            proto_name=d.get("proto_name"),
        )


@dataclass
class EnumDef:
    name: str
    namespace: str
    underlying_type: str
    values: list[EnumMember] = field(default_factory=list)

    @property
    def full_name(self) -> str:
        return f"{self.namespace}.{self.name}" if self.namespace else self.name

    def to_dict(self) -> dict[str, Any]:
        return {
            "namespace": self.namespace,
            "underlying_type": self.underlying_type,
            "values": [v.to_dict() for v in self.values],
        }

    @classmethod
    def from_dict(cls, name: str, d: dict[str, Any]) -> EnumDef:
        ns = str(d.get("namespace", ""))
        short = name.rsplit(".", 1)[-1] if "." in name else name
        if not ns and "." in name:
            ns = name.rsplit(".", 1)[0]
        return cls(
            name=short,
            namespace=ns,
            underlying_type=str(d.get("underlying_type", "Int32")),
            values=[EnumMember.from_dict(v) for v in d.get("values", [])],
        )


@dataclass
class ExtractedSchema:
    metadata_version: int
    td_stride: int
    total_types: int
    dll_resolved: bool
    warnings: list[str]
    aliases_applied: dict[str, str]
    proto_messages: dict[str, ProtoMessage]
    proto_enums: dict[str, EnumDef]
    gameplay_enums: dict[str, EnumDef]

    def to_snapshot(self, client_label: str = "") -> dict[str, Any]:
        return {
            "schema_version": 1,
            "client": client_label,
            "metadata_version": self.metadata_version,
            "td_stride": self.td_stride,
            "total_types": self.total_types,
            "dll_resolved": self.dll_resolved,
            "aliases_applied": dict(sorted(self.aliases_applied.items())),
            "warnings": list(self.warnings),
            "counts": {
                "proto_messages": len(self.proto_messages),
                "proto_enums": len(self.proto_enums),
                "proto_fields": sum(len(m.fields) for m in self.proto_messages.values()),
                "gameplay_enums": {k: len(v.values) for k, v in sorted(self.gameplay_enums.items())},
                "core_proto_enums": {
                    k: len(self.proto_enums[k].values)
                    for k in CORE_PROTO_ENUMS
                    if k in self.proto_enums
                },
            },
            "proto_messages": {
                k: self.proto_messages[k].to_dict()
                for k in sorted(self.proto_messages)
            },
            "proto_enums": {
                k: self.proto_enums[k].to_dict()
                for k in sorted(self.proto_enums)
            },
            "gameplay_enums": {
                k: self.gameplay_enums[k].to_dict()
                for k in sorted(self.gameplay_enums)
            },
        }

    @classmethod
    def from_snapshot(cls, data: dict[str, Any]) -> ExtractedSchema:
        proto_msgs = {
            k: ProtoMessage.from_dict(k, v)
            for k, v in data.get("proto_messages", {}).items()
        }
        proto_enums = {
            k: EnumDef.from_dict(k, v)
            for k, v in data.get("proto_enums", {}).items()
        }
        gameplay_enums = {
            k: EnumDef.from_dict(k, v)
            for k, v in data.get("gameplay_enums", {}).items()
        }
        return cls(
            metadata_version=int(data.get("metadata_version", 29)),
            td_stride=int(data.get("td_stride", 92)),
            total_types=int(data.get("total_types", 0)),
            dll_resolved=bool(data.get("dll_resolved", True)),
            warnings=list(data.get("warnings", [])),
            aliases_applied=dict(data.get("aliases_applied", {})),
            proto_messages=proto_msgs,
            proto_enums=proto_enums,
            gameplay_enums=gameplay_enums,
        )


# ---------------------------------------------------------------------------
# PE / GameAssembly.dll Generic Type Resolver
# ---------------------------------------------------------------------------

class GameAssemblyResolver:
    """Memory-mapped PE64 reader for resolving IL2CPP generic types via Il2CppMetadataRegistration."""

    def __init__(self, dll_path: Path, total_types: int, sample_byval_check: tuple[int, int] | None) -> None:
        self.dll_path = dll_path
        self._file = open(dll_path, "rb")
        self._mm = mmap.mmap(self._file.fileno(), 0, access=mmap.ACCESS_READ)
        self.image_base: int = 0
        self.sections: list[tuple[str, int, int, int]] = []  # (name, start_va, end_va, raw_ptr)
        self.types_count: int = 0
        self.types_va: int = 0
        self._max_va: int = 0
        try:
            self._parse_pe()
            self._locate_metadata_registration(total_types, sample_byval_check)
        except Exception:
            self.close()
            raise

    def close(self) -> None:
        if getattr(self, "_mm", None) is not None:
            self._mm.close()
            self._mm = None  # type: ignore[assignment]
        if getattr(self, "_file", None) is not None:
            self._file.close()
            self._file = None  # type: ignore[assignment]

    def __enter__(self) -> GameAssemblyResolver:
        return self

    def __exit__(self, *_: Any) -> None:
        self.close()

    def _parse_pe(self) -> None:
        mm = self._mm
        if mm[:2] != b"MZ":
            raise ValueError("GameAssembly.dll missing MZ signature")
        pe_off = struct.unpack_from("<I", mm, 0x3C)[0]
        if mm[pe_off : pe_off + 4] != b"PE\x00\x00":
            raise ValueError("GameAssembly.dll missing PE signature")
        nsec = struct.unpack_from("<H", mm, pe_off + 6)[0]
        opt_sz = struct.unpack_from("<H", mm, pe_off + 20)[0]
        opt_off = pe_off + 24
        opt_magic = struct.unpack_from("<H", mm, opt_off)[0]
        if opt_magic != 0x20B:
            raise ValueError(f"Unsupported PE optional magic 0x{opt_magic:X} (expected PE32+ 0x20B)")
        self.image_base = struct.unpack_from("<Q", mm, opt_off + 24)[0]
        sec_off = opt_off + opt_sz
        for i in range(nsec):
            s_off = sec_off + i * 40
            name = mm[s_off : s_off + 8].rstrip(b"\x00").decode("ascii", "replace")
            vsize, vaddr, rsize, rptr = struct.unpack_from("<4I", mm, s_off + 8)
            start_va = self.image_base + vaddr
            end_va = start_va + rsize
            self.sections.append((name, start_va, end_va, rptr))
            if start_va + max(vsize, rsize) > self._max_va:
                self._max_va = start_va + max(vsize, rsize)

    def va_to_raw(self, va: int) -> int | None:
        for _, start_va, end_va, raw_ptr in self.sections:
            if start_va <= va < end_va:
                return raw_ptr + (va - start_va)
        return None

    def read_va(self, va: int, size: int) -> bytes | None:
        raw = self.va_to_raw(va)
        if raw is None or raw + size > len(self._mm):
            return None
        return self._mm[raw : raw + size]

    def _is_valid_va(self, va: int) -> bool:
        return self.image_base <= va < self._max_va and self.va_to_raw(va) is not None

    def _locate_metadata_registration(
        self,
        total_types: int,
        sample_byval_check: tuple[int, int] | None,
    ) -> None:
        """Scan .rdata (then .data) for Il2CppMetadataRegistration via fieldOffsetsCount == typeDefinitionsSizesCount == total_types."""
        needle = struct.pack("<q", total_types)
        mm = self._mm
        # Prefer .rdata first, then .data as fallback.
        ordered_secs = [s for s in self.sections if s[0] == ".rdata"] + [
            s for s in self.sections if s[0] == ".data"
        ]
        for _, start_va, end_va, raw_ptr in ordered_secs:
            sec_end = raw_ptr + (end_va - start_va)
            pos = raw_ptr
            while True:
                pos = mm.find(needle, pos, sec_end)
                if pos == -1:
                    break
                # Il2CppMetadataRegistration layout around fieldOffsetsCount (rel +0):
                #   rel -32: typesCount
                #   rel -24: types (const Il2CppType* const*)
                #   rel -16: methodSpecsCount
                #   rel  -8: methodSpecs
                #   rel  +0: fieldOffsetsCount == total_types
                #   rel  +8: fieldOffsets (valid VA)
                #   rel +16: typeDefinitionsSizesCount == total_types
                #   rel +24: typeDefinitionsSizes (valid VA)
                if (
                    pos - 32 >= raw_ptr
                    and pos + 32 <= sec_end
                    and mm[pos + 16 : pos + 24] == needle
                ):
                    fo_va = struct.unpack_from("<Q", mm, pos + 8)[0]
                    tds_va = struct.unpack_from("<Q", mm, pos + 24)[0]
                    types_count, types_va = struct.unpack_from("<qQ", mm, pos - 32)
                    if (
                        types_count >= total_types
                        and self._is_valid_va(fo_va)
                        and self._is_valid_va(tds_va)
                        and self._is_valid_va(types_va)
                    ):
                        # Optional sanity verification against a known byvalTypeIndex -> td_idx.
                        if sample_byval_check is not None:
                            sample_ti, expected_td = sample_byval_check
                            if sample_ti < types_count:
                                tptr_bytes = self.read_va(types_va + sample_ti * 8, 8)
                                if tptr_bytes:
                                    tptr = struct.unpack("<Q", tptr_bytes)[0]
                                    trec = self.read_va(tptr, 16)
                                    if trec:
                                        dp, bits = struct.unpack("<QQ", trec)
                                        te = (bits >> 16) & 0xFF
                                        if te in (IL2CPP_TYPE_VALUETYPE, IL2CPP_TYPE_CLASS) and dp == expected_td:
                                            self.types_count = types_count
                                            self.types_va = types_va
                                            return
                        else:
                            self.types_count = types_count
                            self.types_va = types_va
                            return
                pos += 8
        raise RuntimeError(
            f"Could not locate Il2CppMetadataRegistration (total_types={total_types}) in {self.dll_path}"
        )

    def get_type_ptr(self, type_index: int) -> int | None:
        if type_index < 0 or type_index >= self.types_count:
            return None
        raw = self.read_va(self.types_va + type_index * 8, 8)
        if not raw:
            return None
        return struct.unpack("<Q", raw)[0]

    def read_il2cpp_type(self, type_ptr: int) -> tuple[int, int] | None:
        """Returns (data_ptr_or_index, type_enum) from a 16-byte Il2CppType."""
        raw = self.read_va(type_ptr, 16)
        if not raw:
            return None
        data_ptr, bits = struct.unpack("<QQ", raw)
        return data_ptr, (bits >> 16) & 0xFF

    def read_generic_inst_info(self, generic_class_ptr: int) -> tuple[int, list[int]] | None:
        """Reads 32-byte Il2CppGenericClass -> (generic_def_td_idx, [arg_type_ptr, ...])."""
        gc_raw = self.read_va(generic_class_ptr, 32)
        if not gc_raw:
            return None
        gen_type_ptr, class_inst_ptr, _, _ = struct.unpack("<4Q", gc_raw)
        g_type = self.read_il2cpp_type(gen_type_ptr)
        if not g_type:
            return None
        gen_td_idx, _ = g_type
        inst_raw = self.read_va(class_inst_ptr, 16)
        if not inst_raw:
            return None
        argc, argv_ptr = struct.unpack("<QQ", inst_raw)
        if argc > 16:
            return None
        argv_raw = self.read_va(argv_ptr, argc * 8)
        if not argv_raw:
            return None
        arg_ptrs = list(struct.unpack(f"<{argc}Q", argv_raw))
        return gen_td_idx, arg_ptrs


# ---------------------------------------------------------------------------
# global-metadata.dat Parser & Extractor
# ---------------------------------------------------------------------------

class Il2CppMetadata:
    """Offline IL2CPP v29 global-metadata.dat parser."""

    def __init__(self, meta_path: Path) -> None:
        self.meta_path = meta_path
        self._file = open(meta_path, "rb")
        self._mm = mmap.mmap(self._file.fileno(), 0, access=mmap.ACCESS_READ)
        self.warnings: list[str] = []
        self._str_cache: dict[int, str] = {}
        try:
            self._parse_header()
        except Exception:
            self.close()
            raise

    def close(self) -> None:
        if getattr(self, "_mm", None) is not None:
            self._mm.close()
            self._mm = None  # type: ignore[assignment]
        if getattr(self, "_file", None) is not None:
            self._file.close()
            self._file = None  # type: ignore[assignment]

    def __enter__(self) -> Il2CppMetadata:
        return self

    def __exit__(self, *_: Any) -> None:
        self.close()

    def _parse_header(self) -> None:
        mm = self._mm
        magic, version = struct.unpack_from("<II", mm, 0)
        if magic != IL2CPP_MAGIC:
            raise ValueError(
                f"Invalid global-metadata.dat magic: 0x{magic:08X} (expected 0x{IL2CPP_MAGIC:08X})"
            )
        self.version = version
        if version != EXPECTED_METADATA_VERSION:
            self.warnings.append(
                f"global-metadata.dat version is {version} (expected {EXPECTED_METADATA_VERSION}); attempting v29-compatible parse."
            )

        pairs = [struct.unpack_from("<ii", mm, 8 + i * 8) for i in range(32)]
        self.str_off, self.str_sz = pairs[2]
        self.prop_off, self.prop_sz = pairs[4]
        self.meth_off, self.meth_sz = pairs[5]
        self.fdv_off, self.fdv_sz = pairs[7]
        self.fdvd_off, self.fdvd_sz = pairs[8]
        self.fld_off, self.fld_sz = pairs[11]
        self.nt_off, self.nt_sz = pairs[15]
        self.td_off, self.td_sz = pairs[19]
        self.img_off, self.img_sz = pairs[20]
        self.ca_off, self.ca_sz = pairs[24]
        self.car_off, self.car_sz = pairs[25]

        n_img = self.img_sz // 40
        self.images: list[tuple[int, ...]] = [
            struct.unpack_from("<10i", mm, self.img_off + i * 40)
            for i in range(n_img)
        ]
        self.total_types = sum(img[3] for img in self.images)
        if self.total_types <= 0:
            raise ValueError("global-metadata.dat reports 0 total types")

        if self.td_sz % self.total_types != 0:
            self.warnings.append(
                f"typeDefinitions size {self.td_sz} is not evenly divisible by total_types {self.total_types}"
            )
        self.td_stride = self.td_sz // self.total_types
        if self.td_stride == 92:
            self._td_struct = struct.Struct("<17i8H2I")
        elif self.td_stride == 88:
            self._td_struct = struct.Struct("<16i8H2I")
        else:
            self.warnings.append(
                f"Unexpected Il2CppTypeDefinition stride {self.td_stride} (expected 88 or 92); falling back to prefix/suffix unpack."
            )
            extra_ints = max(0, (self.td_stride - 24) // 4)
            self._td_struct = struct.Struct(f"<{extra_ints}i8H2I")

        # Build byvalTypeIndex -> td_idx map.
        self.byval_map: dict[int, int] = {}
        td_off = self.td_off
        stride = self.td_stride
        unpack_i = struct.Struct("<i").unpack_from
        for td_idx in range(self.total_types):
            bv = unpack_i(mm, td_off + td_idx * stride + 8)[0]
            if bv >= 0:
                self.byval_map[bv] = td_idx

        # Build fieldIndex -> (typeIndex, dataIndex) default-value map.
        self.fdv_map: dict[int, tuple[int, int]] = {}
        fdv_struct = struct.Struct("<3i")
        fdv_end = self.fdv_off + self.fdv_sz
        for off in range(self.fdv_off, fdv_end, 12):
            fi, ti, di = fdv_struct.unpack_from(mm, off)
            self.fdv_map[fi] = (ti, di)

    def get_str(self, idx: int) -> str:
        cached = self._str_cache.get(idx)
        if cached is not None:
            return cached
        start = self.str_off + idx
        end = self._mm.find(b"\x00", start)
        s = self._mm[start:end].decode("utf-8", "replace")
        self._str_cache[idx] = s
        return s

    def get_td(self, td_idx: int) -> tuple[int, ...]:
        return self._td_struct.unpack_from(self._mm, self.td_off + td_idx * self.td_stride)

    def get_td_name_ns(self, td_idx: int) -> tuple[str, str]:
        off = self.td_off + td_idx * self.td_stride
        name_idx, ns_idx = struct.unpack_from("<2i", self._mm, off)
        return self.get_str(ns_idx), self.get_str(name_idx)

    def decode_enum_default(self, field_idx: int, fallback_underlying: str = "Int32") -> int | None:
        entry = self.fdv_map.get(field_idx)
        if entry is None:
            return None
        ti, di = entry
        if di < 0:
            return None
        td_i = self.byval_map.get(ti)
        tname = self.get_td_name_ns(td_i)[1] if td_i is not None else fallback_underlying
        pos = self.fdvd_off + di
        mm = self._mm
        if tname == "Int32":
            return read_compressed_int32(mm, pos)[0]
        if tname == "UInt32":
            return read_compressed_uint32(mm, pos)[0]
        if tname == "Byte":
            return mm[pos]
        if tname == "SByte":
            return struct.unpack_from("<b", mm, pos)[0]
        if tname == "Int16":
            return struct.unpack_from("<h", mm, pos)[0]
        if tname == "UInt16":
            return struct.unpack_from("<H", mm, pos)[0]
        if tname == "Int64":
            return struct.unpack_from("<q", mm, pos)[0]
        if tname == "UInt64":
            return struct.unpack_from("<Q", mm, pos)[0]
        return read_compressed_int32(mm, pos)[0]

    def decode_image_attributes(self, img: tuple[int, ...]) -> dict[int, list[tuple[str, list[Any], dict[str, Any], dict[str, Any]]]]:
        """Decode all v29 custom attributes for a given Il2CppImageDefinition.

        Returns token -> [(attr_type_name, ctor_args, field_args, prop_args), ...].
        """
        ca_start, ca_count = img[8], img[9]
        if ca_start < 0 or ca_count <= 0:
            return {}

        mm = self._mm
        ca_off = self.ca_off
        car_off = self.car_off
        meth_off = self.meth_off
        prop_off = self.prop_off
        fld_off = self.fld_off

        attr_meta_cache: dict[int, tuple[str, list[str], list[str]]] = {}

        def get_attr_meta(mi: int) -> tuple[str, list[str], list[str]]:
            cached = attr_meta_cache.get(mi)
            if cached is not None:
                return cached
            _, decl_td, _ = struct.unpack_from("<3i", mm, meth_off + mi * 32)
            t = self.get_td(decl_td)
            aname = self.get_str(t[0])
            p_start, p_count = t[11], t[-9]
            f_start, f_count = t[8], t[-8]
            pnames = [
                self.get_str(struct.unpack_from("<i", mm, prop_off + pi * 20)[0])
                for pi in range(p_start, p_start + p_count)
            ]
            fnames = [
                self.get_str(struct.unpack_from("<i", mm, fld_off + fi * 12)[0])
                for fi in range(f_start, f_start + f_count)
            ]
            res = (aname, fnames, pnames)
            attr_meta_cache[mi] = res
            return res

        def read_blob_type(pos: int) -> tuple[int, int | None, int]:
            t = mm[pos]
            pos += 1
            enum_ti = None
            if t == IL2CPP_TYPE_ENUM:
                enum_ti, pos = read_compressed_int32(mm, pos)
            return t, enum_ti, pos

        def read_blob_val(pos: int, t: int, enum_ti: int | None = None) -> tuple[Any, int]:
            if t == IL2CPP_TYPE_BOOLEAN:
                return bool(mm[pos]), pos + 1
            if t == IL2CPP_TYPE_CHAR:
                return struct.unpack_from("<H", mm, pos)[0], pos + 2
            if t == IL2CPP_TYPE_I1:
                return struct.unpack_from("<b", mm, pos)[0], pos + 1
            if t == IL2CPP_TYPE_U1:
                return mm[pos], pos + 1
            if t == IL2CPP_TYPE_I2:
                return struct.unpack_from("<h", mm, pos)[0], pos + 2
            if t == IL2CPP_TYPE_U2:
                return struct.unpack_from("<H", mm, pos)[0], pos + 2
            if t == IL2CPP_TYPE_I4:
                return read_compressed_int32(mm, pos)
            if t == IL2CPP_TYPE_U4:
                return read_compressed_uint32(mm, pos)
            if t == IL2CPP_TYPE_I8:
                return struct.unpack_from("<q", mm, pos)[0], pos + 8
            if t == IL2CPP_TYPE_U8:
                return struct.unpack_from("<Q", mm, pos)[0], pos + 8
            if t == IL2CPP_TYPE_R4:
                return struct.unpack_from("<f", mm, pos)[0], pos + 4
            if t == IL2CPP_TYPE_R8:
                return struct.unpack_from("<d", mm, pos)[0], pos + 8
            if t == IL2CPP_TYPE_STRING:
                slen, pos = read_compressed_int32(mm, pos)
                if slen < 0:
                    return None, pos
                return mm[pos : pos + slen].decode("utf-8", "replace"), pos + slen
            if t == IL2CPP_TYPE_IL2CPP_TYPE_INDEX:
                ti, pos = read_compressed_int32(mm, pos)
                return ("type_index", ti), pos
            if t == IL2CPP_TYPE_ENUM:
                sub = IL2CPP_TYPE_I4
                if enum_ti is not None:
                    etd = self.byval_map.get(enum_ti)
                    if etd is not None:
                        elem_td = self.byval_map.get(self.get_td(etd)[5])
                        if elem_td is not None:
                            en = self.get_td_name_ns(elem_td)[1]
                            sub = CS_INT_TO_BLOB_TYPE.get(en, IL2CPP_TYPE_I4)
                return read_blob_val(pos, sub)
            if t == IL2CPP_TYPE_SZARRAY:
                alen, pos = read_compressed_int32(mm, pos)
                if alen < 0:
                    return None, pos
                et, eeti, pos = read_blob_type(pos)
                is_boxed = mm[pos]
                pos += 1
                arr = []
                for _ in range(alen):
                    if is_boxed:
                        bt, beti, pos = read_blob_type(pos)
                        v, pos = read_blob_val(pos, bt, beti)
                    else:
                        v, pos = read_blob_val(pos, et, eeti)
                    arr.append(v)
                return arr, pos
            if t in (IL2CPP_TYPE_OBJECT, IL2CPP_TYPE_BOXED):
                bt, beti, pos = read_blob_type(pos)
                return read_blob_val(pos, bt, beti)
            raise ValueError(f"Unsupported IL2CPP custom attribute blob type 0x{t:02X}")

        tok_attrs: dict[int, list[tuple[str, list[Any], dict[str, Any], dict[str, Any]]]] = {}
        car_struct = struct.Struct("<II")
        for idx in range(ca_start, ca_start + ca_count):
            tok, data_start = car_struct.unpack_from(mm, car_off + idx * 8)
            pos = ca_off + data_start
            cnt, pos = read_compressed_uint32(mm, pos)
            ctors = struct.unpack_from(f"<{cnt}I", mm, pos)
            pos += cnt * 4
            entries = []
            for mi in ctors:
                aname, fnames, pnames = get_attr_meta(mi)
                n_ctor, pos = read_compressed_uint32(mm, pos)
                n_fld, pos = read_compressed_uint32(mm, pos)
                n_prop, pos = read_compressed_uint32(mm, pos)
                cargs = []
                for _ in range(n_ctor):
                    bt, beti, pos = read_blob_type(pos)
                    v, pos = read_blob_val(pos, bt, beti)
                    cargs.append(v)
                fargs: dict[str, Any] = {}
                for _ in range(n_fld):
                    bt, beti, pos = read_blob_type(pos)
                    v, pos = read_blob_val(pos, bt, beti)
                    fidx, pos = read_compressed_int32(mm, pos)
                    fname = fnames[fidx] if 0 <= fidx < len(fnames) else f"base_field_{fidx}"
                    fargs[fname] = v
                pargs: dict[str, Any] = {}
                for _ in range(n_prop):
                    bt, beti, pos = read_blob_type(pos)
                    v, pos = read_blob_val(pos, bt, beti)
                    pidx, pos = read_compressed_int32(mm, pos)
                    pname = pnames[pidx] if 0 <= pidx < len(pnames) else f"base_prop_{pidx}"
                    pargs[pname] = v
                entries.append((aname, cargs, fargs, pargs))
            tok_attrs[tok] = entries
        return tok_attrs

    def extract_enum(
        self,
        td_idx: int,
        tok_attrs: dict[int, list[tuple[str, list[Any], dict[str, Any], dict[str, Any]]]] | None = None,
    ) -> EnumDef:
        t = self.get_td(td_idx)
        name = self.get_str(t[0])
        ns = self.get_str(t[1])
        elem_td = self.byval_map.get(t[5])
        underlying = self.get_td_name_ns(elem_td)[1] if elem_td is not None else "Int32"
        f_start, f_count = t[8], t[-8]
        fld_struct = struct.Struct("<iiI")
        members: list[EnumMember] = []
        for fi in range(f_start, f_start + f_count):
            fn, _, ftok = fld_struct.unpack_from(self._mm, self.fld_off + fi * 12)
            fname = self.get_str(fn)
            if fname == "value__":
                continue
            val = self.decode_enum_default(fi, underlying)
            if val is None:
                continue
            proto_name: str | None = None
            if tok_attrs is not None:
                for aname, _, _, pargs in tok_attrs.get(ftok, ()):
                    if aname == "ProtoEnumAttribute" and "Name" in pargs:
                        proto_name = str(pargs["Name"])
                        break
            members.append(EnumMember(name=fname, value=val, proto_name=proto_name))
        return EnumDef(name=name, namespace=ns, underlying_type=underlying, values=members)


def extract_from_client(
    client_dir: Path,
    use_dll: bool = True,
) -> ExtractedSchema:
    """Extract all Protobuf messages/enums and tracked gameplay enums from a client copy."""
    resolved_dir = assert_safe_client_path(client_dir, "--client-dir")
    if resolved_dir.is_file() and resolved_dir.name == "global-metadata.dat":
        meta_path = assert_safe_client_path(resolved_dir, "global-metadata.dat")
        dll_path = resolved_dir.parent.parent.parent.parent / "GameAssembly.dll"
    else:
        meta_path = assert_safe_client_path(
            resolved_dir / "Endfield_Data" / "il2cpp_data" / "Metadata" / "global-metadata.dat",
            "global-metadata.dat",
        )
        dll_path = resolved_dir / "GameAssembly.dll"

    if not meta_path.is_file():
        raise FileNotFoundError(f"global-metadata.dat not found: {meta_path}")

    with Il2CppMetadata(meta_path) as meta:
        warnings = list(meta.warnings)

        # Find Beyond.Network.Proto.dll image.
        proto_img: tuple[int, ...] | None = None
        for img in meta.images:
            if meta.get_str(img[0]) == PROTO_ASSEMBLY_NAME:
                proto_img = img
                break
        if proto_img is None:
            raise RuntimeError(f"Image '{PROTO_ASSEMBLY_NAME}' not found in {meta_path}")

        # Open optional GameAssembly.dll for 100.0% generic resolution.
        resolver: GameAssemblyResolver | None = None
        if use_dll and dll_path.is_file():
            safe_dll = assert_safe_client_path(dll_path, "GameAssembly.dll")
            sample_td = proto_img[2]
            sample_bv = meta.get_td(sample_td)[2]
            sample_check = (sample_bv, sample_td) if sample_bv >= 0 else None
            try:
                resolver = GameAssemblyResolver(safe_dll, meta.total_types, sample_check)
            except Exception as exc:
                warnings.append(
                    f"GameAssembly.dll generic resolution unavailable ({exc}); falling back to metadata-only mode."
                )
        elif use_dll:
            warnings.append(
                f"GameAssembly.dll not found at {dll_path}; falling back to metadata-only mode (generic fields unresolved)."
            )

        try:
            # 1. Extract the 9 critical gameplay enums.
            gameplay_target_set = set(GAMEPLAY_ENUM_TARGETS)
            gameplay_enums: dict[str, EnumDef] = {}
            for td_idx in range(meta.total_types):
                ns, name = meta.get_td_name_ns(td_idx)
                if (ns, name) not in gameplay_target_set:
                    continue
                t = meta.get_td(td_idx)
                is_enum = bool(t[-2] & 2)
                decl_ti = t[3]
                if not is_enum or decl_ti != -1:
                    continue
                edef = meta.extract_enum(td_idx)
                gameplay_enums[edef.full_name] = edef

            for ns, name in GAMEPLAY_ENUM_TARGETS:
                key = f"{ns}.{name}"
                if key not in gameplay_enums:
                    warnings.append(f"Gameplay enum not found: {key}")

            # 2. Decode custom attributes for Beyond.Network.Proto.dll.
            tok_attrs = meta.decode_image_attributes(proto_img)

            # Type resolver helper (byval_map fast path + GameAssembly.dll for generics/arrays).
            def resolve_il2cpp_ptr(
                tptr: int,
                data_format: int | None = None,
                key_format: int | None = None,
                val_format: int | None = None,
            ) -> tuple[str, str]:
                assert resolver is not None
                info = resolver.read_il2cpp_type(tptr)
                if info is None:
                    return ("singular", f"unresolved_ptr_0x{tptr:X}")
                dp, te = info
                if te in IL2CPP_PRIMITIVE_TO_PROTO:
                    return ("singular", apply_data_format(IL2CPP_PRIMITIVE_TO_PROTO[te], data_format))
                if te in (IL2CPP_TYPE_VALUETYPE, IL2CPP_TYPE_CLASS):
                    ns, nm = meta.get_td_name_ns(dp)
                    mapped = CS_PRIMITIVE_TO_PROTO.get((ns, nm))
                    if mapped is not None:
                        return ("singular", apply_data_format(mapped, data_format))
                    return ("singular", nm)
                if te == IL2CPP_TYPE_SZARRAY:
                    elem_info = resolver.read_il2cpp_type(dp)
                    if elem_info and elem_info[1] == IL2CPP_TYPE_U1:
                        return ("singular", "bytes")
                    _, elem_t = resolve_il2cpp_ptr(dp, data_format=data_format)
                    return ("repeated", elem_t)
                if te == IL2CPP_TYPE_GENERICINST:
                    ginfo = resolver.read_generic_inst_info(dp)
                    if ginfo is None:
                        return ("singular", f"unresolved_generic_0x{dp:X}")
                    gen_td_idx, arg_ptrs = ginfo
                    gns, gnm = meta.get_td_name_ns(gen_td_idx)
                    gfull = f"{gns}.{gnm}" if gns else gnm
                    if gfull in ("Proto.RepeatedField`1", "Proto.ScalarRepeatedField`1") and len(arg_ptrs) == 1:
                        _, elem_t = resolve_il2cpp_ptr(arg_ptrs[0], data_format=data_format)
                        return ("repeated", elem_t)
                    if gfull == "Proto.MapField`2" and len(arg_ptrs) == 2:
                        _, kt = resolve_il2cpp_ptr(arg_ptrs[0], data_format=key_format)
                        _, vt = resolve_il2cpp_ptr(arg_ptrs[1], data_format=val_format)
                        return ("map", f"map<{kt}, {vt}>")
                    args_s = ", ".join(resolve_il2cpp_ptr(ap)[1] for ap in arg_ptrs)
                    return ("singular", f"{gfull}<{args_s}>")
                return ("singular", f"unresolved_enum_0x{te:02X}")

            def resolve_type_index(
                type_idx: int,
                data_format: int | None = None,
                is_map: bool = False,
                is_packed: bool = False,
                key_format: int | None = None,
                val_format: int | None = None,
            ) -> tuple[str, str]:
                # Fast path: direct byvalTypeIndex hit in global-metadata.dat.
                td_i = meta.byval_map.get(type_idx)
                if td_i is not None:
                    ns, nm = meta.get_td_name_ns(td_i)
                    mapped = CS_PRIMITIVE_TO_PROTO.get((ns, nm))
                    if mapped is not None:
                        return ("singular", apply_data_format(mapped, data_format))
                    return ("singular", nm)
                # Full resolution via GameAssembly.dll.
                if resolver is not None:
                    tptr = resolver.get_type_ptr(type_idx)
                    if tptr is not None:
                        return resolve_il2cpp_ptr(
                            tptr,
                            data_format=data_format,
                            key_format=key_format,
                            val_format=val_format,
                        )
                # Graceful metadata-only fallback.
                if is_map:
                    return ("map", "map<unresolved, unresolved>")
                if is_packed:
                    return ("repeated", f"unresolved_type_{type_idx}")
                return ("singular", f"unresolved_type_{type_idx}")

            # 3. Extract all [ProtoContract] messages and enums in Beyond.Network.Proto.dll.
            type_start, type_count = proto_img[2], proto_img[3]
            raw_messages: dict[str, ProtoMessage] = {}
            proto_enums: dict[str, EnumDef] = {}
            prop_struct = struct.Struct("<3iII")
            fld_struct = struct.Struct("<iiI")
            meth_hdr_struct = struct.Struct("<3i")
            nt_struct = struct.Struct("<i")
            mm = meta._mm

            for td_idx in range(type_start, type_start + type_count):
                t = meta.get_td(td_idx)
                tok = t[-1]
                attrs = tok_attrs.get(tok)
                if not attrs or not any(a[0] == "ProtoContractAttribute" for a in attrs):
                    continue
                is_enum = bool(t[-2] & 2)
                if is_enum:
                    edef = meta.extract_enum(td_idx, tok_attrs)
                    proto_enums[edef.name] = edef
                    continue

                msg_name = meta.get_str(t[0])

                # Map __pbn__<oneof_name> fields so nested *OneofCase recovers exact snake_case oneof names.
                pbn_oneofs: dict[str, str] = {}
                f_start, f_count = t[8], t[-8]
                for fi in range(f_start, f_start + f_count):
                    fn, _, _ = fld_struct.unpack_from(mm, meta.fld_off + fi * 12)
                    fname = meta.get_str(fn)
                    if fname.startswith("__pbn__") and fname not in ("__pbn__extensionData", "__pbn__poolState"):
                        raw_oneof = fname[7:]
                        pbn_oneofs[normalize_ident(raw_oneof)] = raw_oneof

                tag_to_oneof: dict[int, str] = {}
                nt_start, nt_count = t[12], t[-6]
                for ni in range(nt_start, nt_start + nt_count):
                    ntd = nt_struct.unpack_from(mm, meta.nt_off + ni * 4)[0]
                    nt = meta.get_td(ntd)
                    nname = meta.get_str(nt[0])
                    if not nname.endswith("OneofCase"):
                        continue
                    base = nname[: -len("OneofCase")]
                    oneof_name = pbn_oneofs.get(base.lower(), camel_to_snake(base))
                    nf_start, nf_count = nt[8], nt[-8]
                    for nfi in range(nf_start, nf_start + nf_count):
                        nfn, _, _ = fld_struct.unpack_from(mm, meta.fld_off + nfi * 12)
                        nfname = meta.get_str(nfn)
                        if nfname in ("value__", "None"):
                            continue
                        tag_val = meta.decode_enum_default(nfi)
                        if tag_val is not None and tag_val > 0:
                            tag_to_oneof[tag_val] = oneof_name

                fields: list[ProtoField] = []
                seen_tags: set[int] = set()
                m_start = t[9]
                p_start, p_count = t[11], t[-9]
                for pi in range(p_start, p_start + p_count):
                    pn, pget, _, _, ptok = prop_struct.unpack_from(mm, meta.prop_off + pi * 20)
                    pattrs = tok_attrs.get(ptok)
                    if not pattrs:
                        continue
                    pm_attr = None
                    pmap_attr = None
                    for a in pattrs:
                        if a[0] == "ProtoMemberAttribute":
                            pm_attr = a
                        elif a[0] == "ProtoMapAttribute":
                            pmap_attr = a
                    if pm_attr is None:
                        continue
                    cargs, _, pargs = pm_attr[1], pm_attr[2], pm_attr[3]
                    tag = int(cargs[0]) if cargs else int(pargs.get("Tag", 0))
                    prop_name = meta.get_str(pn)
                    field_name = str(pargs["Name"]) if "Name" in pargs and pargs["Name"] else camel_to_snake(prop_name)
                    is_packed = bool(pargs.get("IsPacked", False))
                    data_fmt = pargs.get("DataFormat")
                    key_fmt = pmap_attr[3].get("KeyFormat") if pmap_attr else None
                    val_fmt = pmap_attr[3].get("ValueFormat") if pmap_attr else None

                    if pget >= 0:
                        _, _, ret_ti = meth_hdr_struct.unpack_from(mm, meta.meth_off + (m_start + pget) * 32)
                        label, ptype = resolve_type_index(
                            ret_ti,
                            data_format=data_fmt,
                            is_map=pmap_attr is not None,
                            is_packed=is_packed,
                            key_format=key_fmt,
                            val_format=val_fmt,
                        )
                    else:
                        label, ptype = ("singular", "unresolved_no_getter")

                    fields.append(
                        ProtoField(
                            tag=tag,
                            name=field_name,
                            proto_type=ptype,
                            label=label,
                            oneof=tag_to_oneof.get(tag),
                            is_packed=is_packed,
                        )
                    )
                    seen_tags.add(tag)

                # Fallback check: also support [ProtoMember] attached directly to C# fields.
                for fi in range(f_start, f_start + f_count):
                    fn, ft, ftok = fld_struct.unpack_from(mm, meta.fld_off + fi * 12)
                    fattrs = tok_attrs.get(ftok)
                    if not fattrs:
                        continue
                    pm_attr = None
                    pmap_attr = None
                    for a in fattrs:
                        if a[0] == "ProtoMemberAttribute":
                            pm_attr = a
                        elif a[0] == "ProtoMapAttribute":
                            pmap_attr = a
                    if pm_attr is None:
                        continue
                    cargs, _, pargs = pm_attr[1], pm_attr[2], pm_attr[3]
                    tag = int(cargs[0]) if cargs else int(pargs.get("Tag", 0))
                    if tag in seen_tags:
                        continue
                    fname = str(pargs["Name"]) if "Name" in pargs and pargs["Name"] else camel_to_snake(meta.get_str(fn))
                    is_packed = bool(pargs.get("IsPacked", False))
                    label, ptype = resolve_type_index(
                        ft,
                        data_format=pargs.get("DataFormat"),
                        is_map=pmap_attr is not None,
                        is_packed=is_packed,
                        key_format=pmap_attr[3].get("KeyFormat") if pmap_attr else None,
                        val_format=pmap_attr[3].get("ValueFormat") if pmap_attr else None,
                    )
                    fields.append(
                        ProtoField(
                            tag=tag,
                            name=fname,
                            proto_type=ptype,
                            label=label,
                            oneof=tag_to_oneof.get(tag),
                            is_packed=is_packed,
                        )
                    )

                raw_messages[msg_name] = ProtoMessage(name=msg_name, original_name=msg_name, fields=fields)

            # 4. Apply known obfuscation aliases (MSG_A1 -> CS_LOGIN, MSG_B1 -> SC_LOGIN)
            # only if the unobfuscated target does not already exist directly!
            aliases_applied: dict[str, str] = {}
            for obf_name, canonical_name in OBFUSCATED_MESSAGE_ALIASES.items():
                if obf_name in raw_messages and canonical_name not in raw_messages:
                    aliases_applied[obf_name] = canonical_name

            proto_messages: dict[str, ProtoMessage] = {}
            for raw_name, msg in raw_messages.items():
                canonical = aliases_applied.get(raw_name, raw_name)
                if aliases_applied:
                    remapped_fields = []
                    for f in msg.fields:
                        new_t = f.proto_type
                        if f.label == "map":
                            mm_m = re.match(r"^map<([^,]+),\s*([^>]+)>$", new_t)
                            if mm_m:
                                kt, vt = mm_m.group(1), mm_m.group(2)
                                new_t = f"map<{aliases_applied.get(kt, kt)}, {aliases_applied.get(vt, vt)}>"
                        else:
                            new_t = aliases_applied.get(new_t, new_t)
                        remapped_fields.append(
                            ProtoField(
                                tag=f.tag,
                                name=f.name,
                                proto_type=new_t,
                                label=f.label,
                                oneof=f.oneof,
                                is_packed=f.is_packed,
                            )
                        )
                    proto_messages[canonical] = ProtoMessage(
                        name=canonical,
                        original_name=raw_name,
                        fields=remapped_fields,
                    )
                else:
                    proto_messages[canonical] = msg

            return ExtractedSchema(
                metadata_version=meta.version,
                td_stride=meta.td_stride,
                total_types=meta.total_types,
                dll_resolved=resolver is not None,
                warnings=warnings,
                aliases_applied=aliases_applied,
                proto_messages=proto_messages,
                proto_enums=proto_enums,
                gameplay_enums=gameplay_enums,
            )
        finally:
            if resolver is not None:
                resolver.close()


# ---------------------------------------------------------------------------
# .proto Parser (endfield.proto / proto3)
# ---------------------------------------------------------------------------

def parse_proto_file(proto_path: Path) -> tuple[dict[str, ProtoMessage], dict[str, EnumDef]]:
    """Parse top-level proto3 messages (with oneof/repeated/map) and enums cleanly."""
    text = proto_path.read_text(encoding="utf-8")
    # Strip C/C++ style comments.
    text = re.sub(r"/\*.*?\*/", "", text, flags=re.S)
    text = re.sub(r"//[^\n]*", "", text)

    messages: dict[str, ProtoMessage] = {}
    enums: dict[str, EnumDef] = {}

    lines = text.splitlines()
    i = 0
    n = len(lines)
    enum_hdr_re = re.compile(r"^enum\s+(\w+)\s*\{")
    enum_val_re = re.compile(r"^(\w+)\s*=\s*(-?\d+)\s*(?:\[.*?\])?\s*;")
    msg_hdr_re = re.compile(r"^message\s+(\w+)\s*\{")
    oneof_hdr_re = re.compile(r"^oneof\s+(\w+)\s*\{")
    map_fld_re = re.compile(
        r"^map\s*<\s*(\w+)\s*,\s*([\w.]+)\s*>\s+(\w+)\s*=\s*(\d+)\s*(?:\[.*?\])?\s*;"
    )
    std_fld_re = re.compile(
        r"^(?:(repeated|optional)\s+)?([\w.]+)\s+(\w+)\s*=\s*(\d+)\s*(?:\[(.*?)\])?\s*;"
    )

    while i < n:
        s = lines[i].strip()
        em = enum_hdr_re.match(s)
        if em:
            ename = em.group(1)
            vals: list[EnumMember] = []
            # Handle inline closing brace if empty: enum Foo {}
            if "}" in s[em.end() :]:
                enums[ename] = EnumDef(name=ename, namespace="Proto", underlying_type="Int32", values=vals)
                i += 1
                continue
            i += 1
            while i < n:
                ls = lines[i].strip()
                if ls.startswith("}"):
                    break
                vm = enum_val_re.match(ls)
                if vm:
                    vals.append(EnumMember(name=vm.group(1), value=int(vm.group(2))))
                i += 1
            enums[ename] = EnumDef(name=ename, namespace="Proto", underlying_type="Int32", values=vals)
            i += 1
            continue

        mm = msg_hdr_re.match(s)
        if mm:
            mname = mm.group(1)
            fields: list[ProtoField] = []
            if "}" in s[mm.end() :]:
                messages[mname] = ProtoMessage(name=mname, original_name=mname, fields=fields)
                i += 1
                continue
            cur_oneof: str | None = None
            depth = 1
            i += 1
            while i < n and depth > 0:
                ls = lines[i].strip()
                if not ls:
                    i += 1
                    continue
                om = oneof_hdr_re.match(ls)
                if om:
                    cur_oneof = om.group(1)
                    depth += 1
                    i += 1
                    continue
                if ls.startswith("}"):
                    depth -= 1
                    if depth == 1:
                        cur_oneof = None
                    i += 1
                    continue
                if depth == 1 or cur_oneof is not None:
                    mp = map_fld_re.match(ls)
                    if mp:
                        fields.append(
                            ProtoField(
                                tag=int(mp.group(4)),
                                name=mp.group(3),
                                proto_type=f"map<{mp.group(1)}, {mp.group(2)}>",
                                label="map",
                                oneof=cur_oneof,
                            )
                        )
                        i += 1
                        continue
                    sf = std_fld_re.match(ls)
                    if sf:
                        lbl = "repeated" if sf.group(1) == "repeated" else "singular"
                        opts = sf.group(5) or ""
                        is_packed = "packed" in opts and "true" in opts
                        fields.append(
                            ProtoField(
                                tag=int(sf.group(4)),
                                name=sf.group(3),
                                proto_type=sf.group(2),
                                label=lbl,
                                oneof=cur_oneof,
                                is_packed=is_packed,
                            )
                        )
                        i += 1
                        continue
                # Track nested braces if any nested message/enum appears in custom protos.
                depth += ls.count("{") - ls.count("}")
                i += 1
            messages[mname] = ProtoMessage(name=mname, original_name=mname, fields=fields)
            continue

        i += 1

    return messages, enums


# ---------------------------------------------------------------------------
# Diff Engine
# ---------------------------------------------------------------------------

def diff_enums(
    old_enums: dict[str, EnumDef],
    new_enums: dict[str, EnumDef],
    strict_names: bool = False,
) -> dict[str, Any]:
    added_enums = sorted(set(new_enums) - set(old_enums))
    removed_enums = sorted(set(old_enums) - set(new_enums))
    modified: dict[str, Any] = {}
    ignored_case_renames = 0

    for ename in sorted(set(old_enums) & set(new_enums)):
        old_e = old_enums[ename]
        new_e = new_enums[ename]

        old_by_name = {m.name: m.value for m in old_e.values}
        new_by_name = {m.name: m.value for m in new_e.values}
        old_by_val: dict[int, list[str]] = {}
        for m in old_e.values:
            old_by_val.setdefault(m.value, []).append(m.name)
        new_by_val: dict[int, list[str]] = {}
        for m in new_e.values:
            new_by_val.setdefault(m.value, []).append(m.name)

        added_vals: list[dict[str, Any]] = []
        removed_vals: list[dict[str, Any]] = []
        renumbered: list[dict[str, Any]] = []
        renamed_at_same_value: list[dict[str, Any]] = []

        # Detect renumbered (same exact name, different value).
        matched_old_names: set[str] = set()
        matched_new_names: set[str] = set()
        for nm in sorted(set(old_by_name) & set(new_by_name)):
            matched_old_names.add(nm)
            matched_new_names.add(nm)
            if old_by_name[nm] != new_by_name[nm]:
                renumbered.append({"name": nm, "old_value": old_by_name[nm], "new_value": new_by_name[nm]})

        # Remaining unmatched old/new names: pair by numeric value to separate renames from adds/removes.
        rem_old_by_val: dict[int, list[str]] = {}
        for m in old_e.values:
            if m.name not in matched_old_names:
                rem_old_by_val.setdefault(m.value, []).append(m.name)
        rem_new_by_val: dict[int, list[str]] = {}
        for m in new_e.values:
            if m.name not in matched_new_names:
                rem_new_by_val.setdefault(m.value, []).append(m.name)

        for val in sorted(set(rem_old_by_val) | set(rem_new_by_val)):
            olds = rem_old_by_val.get(val, [])
            news = rem_new_by_val.get(val, [])
            pairs_count = min(len(olds), len(news))
            for idx in range(pairs_count):
                on, nn = olds[idx], news[idx]
                if not strict_names and normalize_ident(on) == normalize_ident(nn):
                    ignored_case_renames += 1
                else:
                    renamed_at_same_value.append({"value": val, "old_name": on, "new_name": nn})
            for on in olds[pairs_count:]:
                removed_vals.append({"name": on, "value": val})
            for nn in news[pairs_count:]:
                added_vals.append({"name": nn, "value": val})

        if added_vals or removed_vals or renumbered or renamed_at_same_value:
            entry: dict[str, Any] = {}
            if added_vals:
                entry["added"] = added_vals
            if removed_vals:
                entry["removed"] = removed_vals
            if renumbered:
                entry["renumbered"] = renumbered
            if renamed_at_same_value:
                entry["renamed"] = renamed_at_same_value
            modified[ename] = entry

    return {
        "total_old": len(old_enums),
        "total_new": len(new_enums),
        "added_enums": added_enums,
        "removed_enums": removed_enums,
        "modified_enums": modified,
        "ignored_case_renames": ignored_case_renames,
        "summary": {
            "added_enum_count": len(added_enums),
            "removed_enum_count": len(removed_enums),
            "modified_enum_count": len(modified),
            "added_value_count": sum(len(v.get("added", [])) for v in modified.values()),
            "removed_value_count": sum(len(v.get("removed", [])) for v in modified.values()),
            "renumbered_value_count": sum(len(v.get("renumbered", [])) for v in modified.values()),
            "renamed_value_count": sum(len(v.get("renamed", [])) for v in modified.values()),
        },
    }


def diff_messages(
    old_msgs: dict[str, ProtoMessage],
    new_msgs: dict[str, ProtoMessage],
    aliases_applied: dict[str, str],
    strict_names: bool = False,
) -> dict[str, Any]:
    added_msgs = sorted(set(new_msgs) - set(old_msgs))
    removed_msgs = sorted(set(old_msgs) - set(new_msgs))
    aliased_targets = set(aliases_applied.values())

    modified: dict[str, Any] = {}
    total_tag_diffs = 0
    total_wire_type_diffs = 0
    total_oneof_diffs = 0
    total_semantic_renames = 0
    ignored_case_renames = 0
    ignored_obfuscated_renames = 0

    for mname in sorted(set(old_msgs) & set(new_msgs)):
        old_m = old_msgs[mname]
        new_m = new_msgs[mname]
        old_by_tag = {f.tag: f for f in old_m.fields}
        new_by_tag = {f.tag: f for f in new_m.fields}

        only_old_tags = sorted(set(old_by_tag) - set(new_by_tag))
        only_new_tags = sorted(set(new_by_tag) - set(old_by_tag))

        # Detect tag changes (same normalized field name moved to a different tag).
        changed_tags: list[dict[str, Any]] = []
        old_norm_map = {normalize_ident(old_by_tag[t].name): t for t in only_old_tags}
        matched_old_t: set[int] = set()
        matched_new_t: set[int] = set()
        for nt in only_new_tags:
            nf = new_by_tag[nt]
            key = normalize_ident(nf.name)
            if key in old_norm_map:
                ot = old_norm_map[key]
                of = old_by_tag[ot]
                matched_old_t.add(ot)
                matched_new_t.add(nt)
                changed_tags.append(
                    {
                        "name": nf.name,
                        "old_name": of.name,
                        "old_tag": ot,
                        "new_tag": nt,
                        "old_type": f"{of.label}:{of.proto_type}",
                        "new_type": f"{nf.label}:{nf.proto_type}",
                    }
                )

        added_fields = [new_by_tag[t].to_dict() for t in only_new_tags if t not in matched_new_t]
        removed_fields = [old_by_tag[t].to_dict() for t in only_old_tags if t not in matched_old_t]
        changed_wire_types: list[dict[str, Any]] = []
        changed_oneofs: list[dict[str, Any]] = []
        renamed_fields: list[dict[str, Any]] = []

        total_tag_diffs += len(added_fields) + len(removed_fields) + len(changed_tags)

        for tag in sorted(set(old_by_tag) & set(new_by_tag)):
            of = old_by_tag[tag]
            nf = new_by_tag[tag]
            if of.wire_signature() != nf.wire_signature():
                total_wire_type_diffs += 1
                changed_wire_types.append(
                    {
                        "tag": tag,
                        "name": nf.name,
                        "old_label": of.label,
                        "old_type": of.proto_type,
                        "new_label": nf.label,
                        "new_type": nf.proto_type,
                    }
                )
            if of.oneof != nf.oneof:
                total_oneof_diffs += 1
                changed_oneofs.append(
                    {
                        "tag": tag,
                        "name": nf.name,
                        "old_oneof": of.oneof,
                        "new_oneof": nf.oneof,
                    }
                )
            if of.name != nf.name:
                if not strict_names and normalize_ident(of.name) == normalize_ident(nf.name):
                    ignored_case_renames += 1
                elif (
                    not strict_names
                    and mname in aliased_targets
                    and (OBFUSCATED_FIELD_RE.match(nf.name) or OBFUSCATED_FIELD_RE.match(of.name))
                ):
                    ignored_obfuscated_renames += 1
                else:
                    total_semantic_renames += 1
                    renamed_fields.append({"tag": tag, "old_name": of.name, "new_name": nf.name})

        if added_fields or removed_fields or changed_tags or changed_wire_types or changed_oneofs or renamed_fields:
            entry: dict[str, Any] = {}
            if added_fields:
                entry["added_fields"] = added_fields
            if removed_fields:
                entry["removed_fields"] = removed_fields
            if changed_tags:
                entry["changed_tags"] = changed_tags
            if changed_wire_types:
                entry["changed_wire_types"] = changed_wire_types
            if changed_oneofs:
                entry["changed_oneofs"] = changed_oneofs
            if renamed_fields:
                entry["renamed_fields"] = renamed_fields
            modified[mname] = entry

    return {
        "total_old": len(old_msgs),
        "total_new": len(new_msgs),
        "added_messages": added_msgs,
        "added_cs_sc_messages": [m for m in added_msgs if m.startswith(("CS_", "SC_"))],
        "removed_messages": removed_msgs,
        "removed_cs_sc_messages": [m for m in removed_msgs if m.startswith(("CS_", "SC_"))],
        "modified_messages": modified,
        "ignored_case_renames": ignored_case_renames,
        "ignored_obfuscated_renames": ignored_obfuscated_renames,
        "summary": {
            "added_message_count": len(added_msgs),
            "removed_message_count": len(removed_msgs),
            "modified_message_count": len(modified),
            "tag_diffs": total_tag_diffs,
            "wire_type_diffs": total_wire_type_diffs,
            "oneof_diffs": total_oneof_diffs,
            "renamed_fields": total_semantic_renames,
        },
    }


def build_proto_diff(
    proto_path: Path,
    extracted: ExtractedSchema,
    strict_names: bool = False,
) -> dict[str, Any]:
    ref_msgs, ref_enums = parse_proto_file(proto_path)
    return {
        "target": str(proto_path),
        "strict_names": strict_names,
        "messages": diff_messages(ref_msgs, extracted.proto_messages, extracted.aliases_applied, strict_names),
        "proto_enums": diff_enums(ref_enums, extracted.proto_enums, strict_names),
    }


def build_snapshot_diff(
    old_snap_path: Path,
    extracted: ExtractedSchema,
    strict_names: bool = False,
) -> dict[str, Any]:
    old_data = json.loads(old_snap_path.read_text(encoding="utf-8"))
    old_schema = ExtractedSchema.from_snapshot(old_data)
    combined_aliases = {**old_schema.aliases_applied, **extracted.aliases_applied}
    return {
        "target": str(old_snap_path),
        "strict_names": strict_names,
        "messages": diff_messages(old_schema.proto_messages, extracted.proto_messages, combined_aliases, strict_names),
        "proto_enums": diff_enums(old_schema.proto_enums, extracted.proto_enums, strict_names),
        "gameplay_enums": diff_enums(old_schema.gameplay_enums, extracted.gameplay_enums, strict_names),
    }


# ---------------------------------------------------------------------------
# Day-0 .proto Emitter
# ---------------------------------------------------------------------------

def emit_proto3(
    extracted: ExtractedSchema,
    reference_proto: Path | None = None,
) -> str:
    """Emit a clean drop-in proto3 schema from extracted IL2CPP metadata."""
    ref_msgs: dict[str, ProtoMessage] = {}
    if reference_proto is not None and reference_proto.is_file():
        ref_msgs, _ = parse_proto_file(reference_proto)

    # Preserve unobfuscated field names for aliased login messages (CS_LOGIN / SC_LOGIN) when reference proto provides them.
    aliased_targets = set(extracted.aliases_applied.values())
    ref_field_names: dict[str, dict[int, str]] = {}
    for target_msg in aliased_targets:
        if target_msg in ref_msgs:
            ref_field_names[target_msg] = {f.tag: f.name for f in ref_msgs[target_msg].fields}

    lines: list[str] = [
        'syntax = "proto3";',
        "",
        "package proto;",
        "",
    ]

    # Emit all Proto enums (sorted deterministically).
    for ename in sorted(extracted.proto_enums):
        edef = extracted.proto_enums[ename]
        lines.append(f"enum {ename} {{")
        seen_vals: set[int] = set()
        has_dup = False
        for m in edef.values:
            if m.value in seen_vals:
                has_dup = True
                break
            seen_vals.add(m.value)
        if has_dup:
            lines.append("    option allow_alias = true;")
        for m in edef.values:
            lines.append(f"    {m.name} = {m.value};")
        lines.append("}")
        lines.append("")

    # Emit all Proto messages (sorted deterministically).
    for mname in sorted(extracted.proto_messages):
        msg = extracted.proto_messages[mname]
        lines.append(f"message {mname} {{")

        # Separate non-oneof fields and grouped oneof blocks, preserving first-seen oneof order.
        plain_fields: list[ProtoField] = []
        oneof_order: list[str] = []
        oneof_groups: dict[str, list[ProtoField]] = {}
        for f in msg.fields:
            if f.oneof is None:
                plain_fields.append(f)
            else:
                if f.oneof not in oneof_groups:
                    oneof_order.append(f.oneof)
                    oneof_groups[f.oneof] = []
                oneof_groups[f.oneof].append(f)

        name_overrides = ref_field_names.get(mname, {})

        def fmt_field(f: ProtoField, indent: str) -> str:
            fname = name_overrides.get(f.tag, f.name)
            if f.label == "map":
                return f"{indent}{f.proto_type} {fname} = {f.tag};"
            if f.label == "repeated":
                return f"{indent}repeated {f.proto_type} {fname} = {f.tag};"
            return f"{indent}{f.proto_type} {fname} = {f.tag};"

        for f in sorted(plain_fields, key=lambda x: x.tag):
            lines.append(fmt_field(f, "    "))

        for oname in oneof_order:
            lines.append(f"    oneof {oname} {{")
            for f in sorted(oneof_groups[oname], key=lambda x: x.tag):
                lines.append(fmt_field(f, "        "))
            lines.append("    }")

        lines.append("}")
        lines.append("")

    return "\n".join(lines)


# ---------------------------------------------------------------------------
# Markdown Report Formatter
# ---------------------------------------------------------------------------

def render_markdown_report(
    extracted: ExtractedSchema,
    elapsed_sec: float,
    proto_diff: dict[str, Any] | None = None,
    snapshot_diff: dict[str, Any] | None = None,
) -> str:
    lines: list[str] = [
        "# IL2CPP Protobuf & Enum Extraction / Diff Report",
        "",
        "## Extraction Summary",
        "",
        "| Metric | Value |",
        "| :--- | :--- |",
        f"| Metadata Version | `{extracted.metadata_version}` (stride `{extracted.td_stride}B`, `{extracted.total_types}` total types) |",
        f"| GameAssembly.dll Generic Resolution | `{'enabled (100%)' if extracted.dll_resolved else 'disabled / fallback'}` |",
        f"| Protobuf Messages | `{len(extracted.proto_messages)}` (`{sum(len(m.fields) for m in extracted.proto_messages.values())}` fields) |",
        f"| Protobuf Enums | `{len(extracted.proto_enums)}` |",
        f"| Obfuscation Aliases Applied | `{', '.join(f'{k} -> {v}' for k, v in sorted(extracted.aliases_applied.items())) or 'none'}` |",
        f"| Elapsed | `{elapsed_sec:.3f}s` |",
        "",
        "### Critical Protocol & Gameplay Enums",
        "",
        "| Enum | Values |",
        "| :--- | ---: |",
    ]
    for ename in CORE_PROTO_ENUMS:
        if ename in extracted.proto_enums:
            lines.append(f"| `Proto.{ename}` | `{len(extracted.proto_enums[ename].values)}` |")
    for ns, ename in GAMEPLAY_ENUM_TARGETS:
        full = f"{ns}.{ename}"
        if full in extracted.gameplay_enums:
            lines.append(f"| `{full}` | `{len(extracted.gameplay_enums[full].values)}` |")

    if extracted.warnings:
        lines.extend(["", "### Warnings", ""])
        for w in extracted.warnings:
            lines.append(f"- {w}")

    def append_diff_section(title: str, diff_obj: dict[str, Any]) -> None:
        md = diff_obj["messages"]
        ms = md["summary"]
        pe = diff_obj["proto_enums"]
        pes = pe["summary"]
        lines.extend(
            [
                "",
                f"## {title}",
                "",
                f"Baseline: `{diff_obj['target']}` (`strict_names={diff_obj['strict_names']}`)",
                "",
                "| Category | Added | Removed | Modified | Details |",
                "| :--- | ---: | ---: | ---: | :--- |",
                (
                    f"| Proto Messages | `{ms['added_message_count']}` | `{ms['removed_message_count']}` "
                    f"| `{ms['modified_message_count']}` | "
                    f"`tag_diffs={ms['tag_diffs']}`, `wire_type_diffs={ms['wire_type_diffs']}`, "
                    f"`oneof_diffs={ms['oneof_diffs']}`, `renamed_fields={ms['renamed_fields']}` |"
                ),
                (
                    f"| Proto Enums | `{pes['added_enum_count']}` | `{pes['removed_enum_count']}` "
                    f"| `{pes['modified_enum_count']}` | "
                    f"`+{pes['added_value_count']} / -{pes['removed_value_count']} / renumbered={pes['renumbered_value_count']}` |"
                ),
            ]
        )
        if "gameplay_enums" in diff_obj:
            ge = diff_obj["gameplay_enums"]
            ges = ge["summary"]
            lines.append(
                f"| Gameplay Enums | `{ges['added_enum_count']}` | `{ges['removed_enum_count']}` "
                f"| `{ges['modified_enum_count']}` | "
                f"`+{ges['added_value_count']} / -{ges['removed_value_count']} / renumbered={ges['renumbered_value_count']}` |"
            )

        if md["ignored_case_renames"] or md["ignored_obfuscated_renames"]:
            lines.extend(
                [
                    "",
                    f"> Ignored cosmetic renames (same tag & wire type): "
                    f"`case/underscore={md['ignored_case_renames']}`, "
                    f"`obfuscated_login_fields={md['ignored_obfuscated_renames']}` "
                    "(pass `--strict-names` to inspect).",
                ]
            )

        if md["added_cs_sc_messages"]:
            lines.extend(["", "### Added `CS_*` / `SC_*` Packets", ""])
            for m in md["added_cs_sc_messages"]:
                lines.append(f"- `{m}`")
        other_added = [m for m in md["added_messages"] if m not in set(md["added_cs_sc_messages"])]
        if other_added:
            lines.extend(["", "### Added Other Messages", ""])
            for m in other_added:
                lines.append(f"- `{m}`")

        if md["removed_cs_sc_messages"]:
            lines.extend(["", "### Removed `CS_*` / `SC_*` Packets", ""])
            for m in md["removed_cs_sc_messages"]:
                lines.append(f"- `{m}`")
        other_removed = [m for m in md["removed_messages"] if m not in set(md["removed_cs_sc_messages"])]
        if other_removed:
            lines.extend(["", "### Removed Other Messages", ""])
            for m in other_removed:
                lines.append(f"- `{m}`")

        if md["modified_messages"]:
            lines.extend(["", "### Modified Messages", ""])
            for mname, chg in md["modified_messages"].items():
                lines.append(f"#### `{mname}`")
                for f in chg.get("added_fields", []):
                    lines.append(f"- **+field** `#{f['tag']}` `{f['label']} {f['type']} {f['name']}`")
                for f in chg.get("removed_fields", []):
                    lines.append(f"- **-field** `#{f['tag']}` `{f['label']} {f['type']} {f['name']}`")
                for ct in chg.get("changed_tags", []):
                    lines.append(f"- **~tag** `{ct['name']}`: `#{ct['old_tag']}` -> `#{ct['new_tag']}`")
                for cw in chg.get("changed_wire_types", []):
                    lines.append(
                        f"- **~type** `#{cw['tag']}` `{cw['name']}`: "
                        f"`{cw['old_label']} {cw['old_type']}` -> `{cw['new_label']} {cw['new_type']}`"
                    )
                for co in chg.get("changed_oneofs", []):
                    lines.append(
                        f"- **~oneof** `#{co['tag']}` `{co['name']}`: `{co['old_oneof']}` -> `{co['new_oneof']}`"
                    )
                for rn in chg.get("renamed_fields", []):
                    lines.append(f"- **~rename** `#{rn['tag']}`: `{rn['old_name']}` -> `{rn['new_name']}`")
                lines.append("")

        def append_enum_changes(heading: str, ediff: dict[str, Any]) -> None:
            if not (ediff["added_enums"] or ediff["removed_enums"] or ediff["modified_enums"]):
                return
            lines.extend(["", f"### {heading}", ""])
            if ediff["added_enums"]:
                lines.append(f"- **Added enums**: {', '.join(f'`{e}`' for e in ediff['added_enums'])}")
            if ediff["removed_enums"]:
                lines.append(f"- **Removed enums**: {', '.join(f'`{e}`' for e in ediff['removed_enums'])}")
            for ename, chg in ediff["modified_enums"].items():
                lines.append(f"#### `{ename}`")
                for v in chg.get("added", []):
                    lines.append(f"- **+value** `{v['name']} = {v['value']}`")
                for v in chg.get("removed", []):
                    lines.append(f"- **-value** `{v['name']} = {v['value']}`")
                for v in chg.get("renumbered", []):
                    lines.append(f"- **~renumbered** `{v['name']}`: `{v['old_value']}` -> `{v['new_value']}`")
                for v in chg.get("renamed", []):
                    lines.append(f"- **~renamed** `={v['value']}`: `{v['old_name']}` -> `{v['new_name']}`")
                lines.append("")

        append_enum_changes("Proto Enum Changes", pe)
        if "gameplay_enums" in diff_obj:
            append_enum_changes("Gameplay Enum Changes", diff_obj["gameplay_enums"])

    if proto_diff is not None:
        append_diff_section("Diff vs .proto", proto_diff)
    if snapshot_diff is not None:
        append_diff_section("Diff vs Snapshot", snapshot_diff)

    lines.append("")
    return "\n".join(lines)


# ---------------------------------------------------------------------------
# CLI
# ---------------------------------------------------------------------------

def build_arg_parser() -> argparse.ArgumentParser:
    parser = argparse.ArgumentParser(
        description="Offline IL2CPP Protobuf & Enum Extractor + Diff Engine for Arknights: Endfield.",
    )
    parser.add_argument(
        "--client-dir",
        type=Path,
        default=Path(r"D:\ArknightsEndifieldClient_1.7.2"),
        help="Read-only isolated client root (or path to global-metadata.dat). Blocked if under Hypergryph Launcher.",
    )
    parser.add_argument(
        "--diff-proto",
        type=Path,
        default=None,
        help="Path to an existing .proto file (e.g. ef-server/proto/endfield.proto) to diff against.",
    )
    parser.add_argument(
        "--reference-proto",
        type=Path,
        default=None,
        help="Reference .proto for --emit-proto to preserve unobfuscated CS_LOGIN/SC_LOGIN field names (defaults to --diff-proto).",
    )
    parser.add_argument(
        "--write-snapshot",
        type=Path,
        default=None,
        help="Write a full extracted JSON snapshot (Proto messages, Proto enums, gameplay enums).",
    )
    parser.add_argument(
        "--diff-snapshot",
        type=Path,
        default=None,
        help="Diff against a previous JSON snapshot produced by --write-snapshot.",
    )
    parser.add_argument(
        "--emit-proto",
        type=Path,
        default=None,
        help="Emit a drop-in proto3 file containing all extracted Proto enums and messages.",
    )
    parser.add_argument(
        "--json-out",
        type=Path,
        default=None,
        help="Write structured extraction + diff report as JSON.",
    )
    parser.add_argument(
        "--md-out",
        type=Path,
        default=None,
        help="Write human-readable extraction + diff report as Markdown.",
    )
    parser.add_argument(
        "--strict-names",
        action="store_true",
        default=False,
        help="Report case/underscore and obfuscated field renames (default ignores pure case renames & login field aliases when tag & wire type match).",
    )
    parser.add_argument(
        "--ignore-case-renames",
        action="store_true",
        default=True,
        help="Ignore pure camelCase vs snake_case differences when tag & wire type match (default behavior; overridden by --strict-names).",
    )
    parser.add_argument(
        "--no-dll",
        action="store_true",
        default=False,
        help="Skip GameAssembly.dll generic resolution and run in metadata-only fallback mode.",
    )
    return parser


def main(argv: list[str] | None = None) -> int:
    t0 = time.perf_counter()
    parser = build_arg_parser()
    args = parser.parse_args(argv)

    strict_names = bool(args.strict_names)

    extracted = extract_from_client(args.client_dir, use_dll=not args.no_dll)

    proto_diff: dict[str, Any] | None = None
    if args.diff_proto is not None:
        if not args.diff_proto.is_file():
            print(f"[ERROR] --diff-proto file not found: {args.diff_proto}", file=sys.stderr)
            return 1
        proto_diff = build_proto_diff(args.diff_proto, extracted, strict_names=strict_names)

    snapshot_diff: dict[str, Any] | None = None
    if args.diff_snapshot is not None:
        if not args.diff_snapshot.is_file():
            print(f"[ERROR] --diff-snapshot file not found: {args.diff_snapshot}", file=sys.stderr)
            return 1
        snapshot_diff = build_snapshot_diff(args.diff_snapshot, extracted, strict_names=strict_names)

    if args.write_snapshot is not None:
        args.write_snapshot.parent.mkdir(parents=True, exist_ok=True)
        snap = extracted.to_snapshot(client_label=args.client_dir.name)
        args.write_snapshot.write_text(
            json.dumps(snap, indent=2, ensure_ascii=False) + "\n",
            encoding="utf-8",
            newline="\n",
        )

    if args.emit_proto is not None:
        ref_proto = args.reference_proto or args.diff_proto
        proto_text = emit_proto3(extracted, reference_proto=ref_proto)
        args.emit_proto.parent.mkdir(parents=True, exist_ok=True)
        args.emit_proto.write_text(proto_text, encoding="utf-8", newline="\n")

    elapsed = time.perf_counter() - t0

    if args.json_out is not None:
        report: dict[str, Any] = {
            "elapsed_sec": round(elapsed, 4),
            "extraction": {
                "metadata_version": extracted.metadata_version,
                "td_stride": extracted.td_stride,
                "total_types": extracted.total_types,
                "dll_resolved": extracted.dll_resolved,
                "aliases_applied": extracted.aliases_applied,
                "warnings": extracted.warnings,
                "proto_message_count": len(extracted.proto_messages),
                "proto_field_count": sum(len(m.fields) for m in extracted.proto_messages.values()),
                "proto_enum_count": len(extracted.proto_enums),
                "core_proto_enums": {
                    k: len(extracted.proto_enums[k].values)
                    for k in CORE_PROTO_ENUMS
                    if k in extracted.proto_enums
                },
                "gameplay_enums": {
                    k: {
                        "count": len(v.values),
                        "underlying_type": v.underlying_type,
                        "values": [m.to_dict() for m in v.values],
                    }
                    for k, v in sorted(extracted.gameplay_enums.items())
                },
            },
        }
        if proto_diff is not None:
            report["proto_diff"] = proto_diff
        if snapshot_diff is not None:
            report["snapshot_diff"] = snapshot_diff
        args.json_out.parent.mkdir(parents=True, exist_ok=True)
        args.json_out.write_text(
            json.dumps(report, indent=2, ensure_ascii=False) + "\n",
            encoding="utf-8",
            newline="\n",
        )

    if args.md_out is not None:
        md_text = render_markdown_report(extracted, elapsed, proto_diff, snapshot_diff)
        args.md_out.parent.mkdir(parents=True, exist_ok=True)
        args.md_out.write_text(md_text, encoding="utf-8", newline="\n")

    # Concise console summary.
    total_fields = sum(len(m.fields) for m in extracted.proto_messages.values())
    print(
        f"[il2cpp-diff] Extracted in {elapsed:.3f}s "
        f"(v{extracted.metadata_version}, stride={extracted.td_stride}B, "
        f"types={extracted.total_types}, dll_generics={'ON' if extracted.dll_resolved else 'OFF'})"
    )
    print(
        f"  Proto:    {len(extracted.proto_messages)} messages ({total_fields} fields), "
        f"{len(extracted.proto_enums)} enums "
        f"(CSMessageID={len(extracted.proto_enums.get('CSMessageID', EnumDef('CSMessageID','Proto','Int32')).values)}, "
        f"SCMessageID={len(extracted.proto_enums.get('SCMessageID', EnumDef('SCMessageID','Proto','Int32')).values)}, "
        f"CODE={len(extracted.proto_enums.get('CODE', EnumDef('CODE','Proto','Int32')).values)})"
    )
    gp_parts = [
        f"{ename}={len(extracted.gameplay_enums[f'{ns}.{ename}'].values)}"
        for ns, ename in GAMEPLAY_ENUM_TARGETS
        if f"{ns}.{ename}" in extracted.gameplay_enums
    ]
    print(f"  Gameplay: {', '.join(gp_parts)}")
    if extracted.aliases_applied:
        print(
            f"  Aliases:  {', '.join(f'{k}->{v}' for k, v in sorted(extracted.aliases_applied.items()))}"
        )
    for w in extracted.warnings:
        print(f"  [WARN] {w}", file=sys.stderr)

    def print_diff_summary(label: str, dobj: dict[str, Any]) -> None:
        ms = dobj["messages"]["summary"]
        pe = dobj["proto_enums"]["summary"]
        print(
            f"  Diff ({label}): "
            f"msgs +{ms['added_message_count']}/-{ms['removed_message_count']}/~{ms['modified_message_count']} "
            f"(tag_diffs={ms['tag_diffs']}, wire_type_diffs={ms['wire_type_diffs']}, "
            f"oneof_diffs={ms['oneof_diffs']}, renamed_fields={ms['renamed_fields']}; "
            f"ignored case={dobj['messages']['ignored_case_renames']}, "
            f"obf_login={dobj['messages']['ignored_obfuscated_renames']}) | "
            f"proto_enums +{pe['added_enum_count']}/-{pe['removed_enum_count']}/~{pe['modified_enum_count']} "
            f"(+{pe['added_value_count']}/-{pe['removed_value_count']}/renum={pe['renumbered_value_count']})"
        )
        if "gameplay_enums" in dobj:
            ge = dobj["gameplay_enums"]["summary"]
            print(
                f"  Diff ({label} gameplay_enums): "
                f"+{ge['added_enum_count']}/-{ge['removed_enum_count']}/~{ge['modified_enum_count']} "
                f"(+{ge['added_value_count']}/-{ge['removed_value_count']}/renum={ge['renumbered_value_count']})"
            )

    if proto_diff is not None:
        print_diff_summary(args.diff_proto.name, proto_diff)
    if snapshot_diff is not None:
        print_diff_summary(args.diff_snapshot.name, snapshot_diff)
    if args.write_snapshot is not None:
        print(f"  Wrote snapshot: {args.write_snapshot}")
    if args.emit_proto is not None:
        print(f"  Emitted proto3: {args.emit_proto}")
    if args.json_out is not None:
        print(f"  Wrote JSON:     {args.json_out}")
    if args.md_out is not None:
        print(f"  Wrote Markdown: {args.md_out}")

    return 0


if __name__ == "__main__":
    raise SystemExit(main())
