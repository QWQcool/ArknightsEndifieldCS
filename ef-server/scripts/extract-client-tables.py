#!/usr/bin/env python3
"""Clean-room offline 1.7.2 table extractor for Arknights: Endfield.

Reads strictly read-only from an isolated client copy (default:
D:\\ArknightsEndifieldClient_1.7.2) and extracts real 1.7.2 game data tables
into ef-server/assets/extracted/ as valid UTF-8 JSON:

  - VFS block 42A8FCA6 (Table): SparkBuffer binary tables (Data/TableCfg/*.bytes)
  - VFS block 775A31D1 (JsonData):
      * Mission & Quest runtime assets (Data/Json/MissionRuntimeAsset/*.json)
        aggregated into MissionTable.json and QuestTable.json
      * Plain UTF-8 JSON gameplay/runtime tables (DoodadGroupTable.json,
        MapRegionTable.json, MapIdTable.json, LevelBasicInfoTable.json)
      * MemoryPack FactoryChapterSimpleData_domain_{1,2}.json (+ StringPool &
        LevelData sub-factory files) decoded into FactoryChapterPanels.json

Uses the Persistent hotfix overlay over StreamingAssets, verifies BLC CRC32 and
per-file MD5 checksums, resolves I18nText entries (default CN), and skips any
table already present in ef-server/assets/tables/ or having 0 records.

Zero closed-source binaries are used. Uses `cryptography` ChaCha20 when
available, with a pure-Python RFC 8439 ChaCha20 fallback.
"""
from __future__ import annotations

import argparse
import hashlib
import json
import math
import os
import re
import shutil
import struct
import sys
import time
import zlib
from dataclasses import dataclass
from pathlib import Path
from typing import Any

# Public open-source Endfield VFS ChaCha20 key (documented by FkArkEnd / EndfieldUnpacker).
VFS_CHACHA_KEY = bytes.fromhex(
    "E95B317AC4F828569D23A86BF271DCB53E846FA75C924D671DBA8E38F4CA52E1"
)
VFS_PROTO_VERSION = 3
BLOCK_HEAD_LEN = 12

VFS_BLOCK_TABLE = "42A8FCA6"
VFS_BLOCK_JSONDATA = "775A31D1"

# Curated M1/M2 gameplay tables (non-overlapping with ef-server/assets/tables/).
CURATED_TABLES: tuple[str, ...] = (
    # Items, currencies, consumables & growth materials
    "ItemTable",
    "ItemTypeTable",
    "MoneyConfigTable",
    "MoneyExchangeTable",
    "UseItemTable",
    "UsableItemChestTable",
    "RecoverApItemTable",
    "ExpItemDataMap",
    "WeaponExpItemTable",
    "WeaponPotentialUpItemTable",
    "EquipItemTable",
    "ValuableDepot",
    "GiftItemTable",
    "OriginiumStaminaCost",
    # Character & weapon progression, breakthrough, refine, potential, equip & gems
    "CharLevelUpTable",
    "CharBreakTable",
    "CharBreakNodeTable",
    "CharacterPotentialTable",
    "PotentialTalentEffectTable",
    "CharacterConst",
    "WeaponUpgradeTemplateTable",
    "WeaponUpgradeTemplateSumTable",
    "WeaponBreakThroughTemplateTable",
    "WeaponTalentTemplateTable",
    "EquipTable",
    "EquipFormulaTable",
    "EquipEnhanceCostTable",
    "EquipSuitTable",
    "EquipConst",
    "GemTable",
    "GemEnhanceTable",
    "GemDismantleTable",
    "GemConst",
    # Shops & cash shops
    "ShopTable",
    "ShopGoodsTable",
    "ShopGroupTable",
    "ShopGroupDomainTable",
    "ShopManualRefreshTable",
    "ShopDomainConst",
    "ShopWeaponConst",
    "CashShopTable",
    "CashShopGoodsTable",
    "CashShopGroupTable",
    # Missions, dialogs, mail, adventure, check-in & system config
    "ChapterMissionChapterTable",
    "MissionChapterSelectTable",
    "MissionExtraInfoTable",
    "MissionTypeInfoTable",
    "DialogSummaryTable",
    "DialogOptionTable",
    "DialogTextTable",
    "MailTemplateTable",
    "MailSenderTable",
    "AdventureLevelTable",
    "AdventureWorldLevelTable",
    "AdventureWorldLevelUnlockTaskGroupTable",
    "AdventureTaskTable",
    "AdventureTaskGroupTable",
    "AdventureBookStageRewardTable",
    "ActivityTable",
    "CheckInRewardTable",
    "TimeRangeTable",
    "DailyActivationRewardTable",
    "BattlePassSeasonTable",
    "BattlePassTrackTable",
    "BattlePassLevelTable",
    "BattlePassTaskLabelTable",
    "BattlePassTaskGroupTable",
    "BattlePassTaskTable",
    "BattlePassConst",
    "GameSystemConfigTable",
    "GlobalConst",
    # World exploration: doodads, recycle bins, kite stations, areas & map marks
    "DoodadGeneralTable",
    "RecycleBinTable",
    "LevelId2RecycleBinsTable",
    "KiteStationLevelTable",
    "KiteStationRewardTable",
    "KiteStationConst",
    "SceneAreaTable",
    "MapMarkTempTable",
    # Dungeons, enemies, drops, rewards & world energy points
    "DungeonTable",
    "DungeonSeriesTable",
    "DungeonTypeTable",
    "DungeonRaidTable",
    "DungeonConst",
    "EnemyTable",
    "EnemyTemplateTable",
    "EnemyDisplayInfoTable",
    "RewardTable",
    "RewardDropTable",
    "WikiEnemyDropTable",
    "DropGemTable",
    "WorldEnergyPointTable",
    "WorldEnergyPointGroupTable",
    "WorldEnergyPointConst",
    "GameMechanicTable",
    "GameMechanicConditionTable",
    # Factory / AIC, tech tree (FacSTT), settlements, domain depot & spaceship
    "FactoryBuildingTable",
    "FactoryBuildingItemTable",
    "FactoryBuildingTypeToNodeType",
    "FactoryItemTable",
    "FactoryHubTable",
    "FactoryHubCraftTable",
    "FactoryMachineCraftTable",
    "FactoryMachineCrafterTable",
    "FactoryManualCraftTable",
    "FactorySpecialCraftTable",
    "FactoryFluidReactionTable",
    "FactoryMinerTable",
    "FactoryPowerStationTable",
    "FactoryPowerPoleTable",
    "FactoryStoragerTable",
    "FactoryRegionTable",
    "FactoryMainRegionTable",
    "FactoryLevelRegionTable",
    "FactoryPanelStoreTable",
    "FactorySewageTreatPlantStoreTable",
    "FactoryConst",
    "SkipChapterFactoryTable",
    "SoilMgrTable",
    "FacSTTGroupTable",
    "FacSTTLayerTable",
    "FacSTTCategoryTable",
    "FacSTTNodeTable",
    "FacSTTConditionTable",
    "FacSTTPackConditionTable",
    "FacSTTBuildingDomainLimitTechTable",
    "SettlementBasicDataTable",
    "DomainDepotTable",
    "DomainDepotLevelTable",
    "DomainDepotConst",
    "SpaceshipRoomTypeTable",
    "SpaceshipRoomLvTable",
    "SpaceshipManufactureFormulaTable",
    "SpaceshipGrowCabinFormulaTable",
    "SpaceshipConst",
)

# Plain UTF-8 JSON tables extracted directly from VFS block 775A31D1 (JsonData).
CURATED_JSON_TABLES: tuple[tuple[str, str], ...] = (
    ("Data/Json/LevelGenForRuntime/DoodadGroupTable.json", "DoodadGroupTable.json"),
    ("Data/Json/GameplayConfig/MapRegionTable.json", "MapRegionTable.json"),
    ("Data/Json/GameplayConfig/MapIdTable.json", "MapIdTable.json"),
    ("Data/Json/GameplayConfig/LevelBasicInfoTable.json", "LevelBasicInfoTable.json"),
)

FACTORY_CHAPTER_IDS: tuple[str, ...] = ("domain_1", "domain_2")

# 15 core SparkBuffer tables extracted into <assets-root>/tables/ when --include-core is set.
CORE_TABLES: tuple[str, ...] = (
    "CharacterTable",
    "CharBreakStageTable",
    "CharGrowthTable",
    "CharWpnRecommendTable",
    "DomainDataTable",
    "EnemyAttributeTemplateTable",
    "GachaCharPoolTable",
    "GachaCharPoolContentTable",
    "GachaWeaponPoolTable",
    "GachaWeaponPoolContentTable",
    "StrIdNumTable",
    "NumIdStrTable",
    "WeaponBasicTable",
    "SkillPatchTable",
    "TrackMapPointTable",
)

# Plain UTF-8 JSON core configs extracted into <assets-root>/configs/ from 775A31D1.
# Note: WorldEntityRegistry.json MUST use the exact slash path (never stale GameplayConfigWorldEntityRegistry.json).
CORE_JSON_CONFIGS: tuple[tuple[str, str], ...] = (
    ("Data/Json/GameplayConfig/LevelShortIdTable.json", "ShortEntityIdTable.json"),
    ("Data/Json/GameplayConfig/LevelMapMark.json", "MapMarkDataTable.json"),
    ("Data/Json/GameplayConfig/WorldEntityRegistry.json", "WorldEntityRegistry.json"),
    ("Data/Json/GameplayConfig/NpcProxyExDataTable.json", "NpcProxyExDataTable.json"),
)

TELEPORT_VALIDATION_PLAIN_PATH = (
    "Data/Json/GameplayConfig/LevelScriptTeleportValidationDataTable.json"
)
TELEPORT_VALIDATION_MP_PATHS: tuple[str, ...] = (
    "Data/Json/GameplayConfig/CinematicTeleportValidationDataTable.json",
    "Data/Json/GameplayConfig/CommonSysTeleportValidationDataTable.json",
    "Data/Json/GameplayConfig/GuideTeleportValidationDataTable.json",
    "Data/Json/GameplayConfig/MapTeleportValidationDataTable.json",
)

STATIC_SERVER_CONFIGS: tuple[str, ...] = (
    "GachaConfig.json",
    "CommonSkillConfig.json",
)

# Ordered list of (domain_name, has_id_list) tracked in version snapshots & diffs.
SNAPSHOT_DOMAINS: tuple[tuple[str, bool], ...] = (
    ("characters", True),
    ("weapons", True),
    ("gachaCharPools", True),
    ("gachaWeaponPools", True),
    ("levels", True),
    ("teleportPoints", True),
    ("mapMarksCount", False),
    ("worldEntitiesCount", False),
    ("items", True),
    ("shops", True),
    ("shopGoods", True),
    ("missions", True),
    ("quests", True),
    ("dungeons", True),
    ("enemies", True),
    ("rewards", True),
    ("factoryBuildings", True),
    ("facSttNodes", True),
    ("facSttLayers", True),
    ("factoryCorePanelLevels", True),
    ("doodadGroupsCount", False),
    ("mistRegionIds", True),
    ("settlements", True),
    ("domainDepots", True),
    ("kiteStations", True),
    ("recycleBins", True),
    ("sceneAreas", True),
)


# ---------------------------------------------------------------------------
# ChaCha20 (cryptography fast path + pure-Python RFC 8439 fallback)
# ---------------------------------------------------------------------------

try:
    from cryptography.hazmat.primitives.ciphers import Cipher as _Cipher
    from cryptography.hazmat.primitives.ciphers import algorithms as _algorithms

    def chacha20_xor(data: bytes, key: bytes, nonce12: bytes, counter: int = 1) -> bytes:
        nonce16 = struct.pack("<I", counter) + nonce12
        return _Cipher(_algorithms.ChaCha20(key, nonce16), mode=None).decryptor().update(data)

except ImportError:  # pragma: no cover - stdlib fallback

    def _rotl32(v: int, c: int) -> int:
        return ((v << c) & 0xFFFFFFFF) | (v >> (32 - c))

    def _quarter_round(x: list[int], a: int, b: int, c: int, d: int) -> None:
        x[a] = (x[a] + x[b]) & 0xFFFFFFFF
        x[d] = _rotl32(x[d] ^ x[a], 16)
        x[c] = (x[c] + x[d]) & 0xFFFFFFFF
        x[b] = _rotl32(x[b] ^ x[c], 12)
        x[a] = (x[a] + x[b]) & 0xFFFFFFFF
        x[d] = _rotl32(x[d] ^ x[a], 8)
        x[c] = (x[c] + x[d]) & 0xFFFFFFFF
        x[b] = _rotl32(x[b] ^ x[c], 7)

    def _chacha20_block(key: bytes, counter: int, nonce12: bytes) -> bytes:
        state = list(
            struct.unpack("<4I8II3I", b"expand 32-byte k" + key + struct.pack("<I", counter) + nonce12)
        )
        working = state.copy()
        for _ in range(10):
            _quarter_round(working, 0, 4, 8, 12)
            _quarter_round(working, 1, 5, 9, 13)
            _quarter_round(working, 2, 6, 10, 14)
            _quarter_round(working, 3, 7, 11, 15)
            _quarter_round(working, 0, 5, 10, 15)
            _quarter_round(working, 1, 6, 11, 12)
            _quarter_round(working, 2, 7, 8, 13)
            _quarter_round(working, 3, 4, 9, 14)
        out = [(working[i] + state[i]) & 0xFFFFFFFF for i in range(16)]
        return struct.pack("<16I", *out)

    def chacha20_xor(data: bytes, key: bytes, nonce12: bytes, counter: int = 1) -> bytes:
        out = bytearray(len(data))
        c = counter
        for off in range(0, len(data), 64):
            ks = _chacha20_block(key, c, nonce12)
            c = (c + 1) & 0xFFFFFFFF
            chunk = data[off : off + 64]
            for i, b in enumerate(chunk):
                out[off + i] = b ^ ks[i]
        return bytes(out)


# ---------------------------------------------------------------------------
# Beyond VFS Reader (Persistent overlay over StreamingAssets, code_ver 3..5)
# ---------------------------------------------------------------------------

@dataclass(frozen=True)
class VfsFileEntry:
    path: str
    chunk_md5: str
    data_md5: str
    offset: int
    length: int
    encrypted: bool
    iv_seed: int


class EndfieldVfsBlock:
    def __init__(self, data_root: Path, block_id: str) -> None:
        self.data_root = data_root
        self.block_id = block_id
        self.persistent_dir = data_root / "Persistent" / "VFS" / block_id
        self.streaming_dir = data_root / "StreamingAssets" / "VFS" / block_id
        self.catalog_source: str = ""
        self.catalog_version: int = 0
        self.code_version: int = 0
        self.block_name: str = ""
        self.entries: dict[str, VfsFileEntry] = {}
        self._load_catalog()

    def _load_catalog(self) -> None:
        p_blc = self.persistent_dir / f"{self.block_id}.blc"
        s_blc = self.streaming_dir / f"{self.block_id}.blc"
        if p_blc.is_file():
            blc_path = p_blc
            self.catalog_source = "Persistent"
        elif s_blc.is_file():
            blc_path = s_blc
            self.catalog_source = "StreamingAssets"
        else:
            raise FileNotFoundError(
                f"VFS catalog {self.block_id}.blc not found under {self.data_root}"
            )

        raw = blc_path.read_bytes()
        if len(raw) < BLOCK_HEAD_LEN + 4:
            raise ValueError(f"Truncated BLC catalog: {blc_path}")

        dec = chacha20_xor(raw[BLOCK_HEAD_LEN:], VFS_CHACHA_KEY, raw[:BLOCK_HEAD_LEN], counter=1)
        expected_crc = struct.unpack_from("<I", dec, len(dec) - 4)[0]
        plain = dec[:-4]
        actual_crc = zlib.crc32(plain) & 0xFFFFFFFF
        if actual_crc != expected_crc:
            raise ValueError(
                f"BLC CRC32 mismatch for {blc_path}: expected 0x{expected_crc:08x}, got 0x{actual_crc:08x}"
            )

        off = 0
        raw_ver = struct.unpack_from("<i", plain, off)[0]
        off += 4
        if raw_ver < 11:
            code_ver = raw_ver
            ver = struct.unpack_from("<i", plain, off)[0]
            off += 4
        else:
            code_ver = 3
            ver = raw_ver

        if code_ver not in (1, 2, 3, 4, 5):
            raise ValueError(f"Unsupported VFS catalog code_version={code_ver} in {blc_path}")

        self.code_version = code_ver
        self.catalog_version = ver

        name_len = struct.unpack_from("<H", plain, off)[0]
        off += 2
        self.block_name = plain[off : off + name_len].decode("utf-8")
        off += name_len

        _dir_hash, file_cnt, _chunks_len, _bt, chunk_cnt = struct.unpack_from("<qiqBi", plain, off)
        off += 25

        tag_size = 8 if code_ver >= 5 else (4 if code_ver == 4 else 0)
        for _ in range(chunk_cnt):
            chunk_md5 = plain[off : off + 16].hex().upper()
            off += 16
            off += 16  # content_md5
            off += 9   # length (i64) + chunk_bt (u8)
            off += tag_size
            fc = struct.unpack_from("<i", plain, off)[0]
            off += 4
            for _ in range(fc):
                fn_len = struct.unpack_from("<H", plain, off)[0]
                off += 2
                fn = plain[off : off + fn_len].decode("utf-8")
                off += fn_len
                off += 8   # fn_hash
                off += 16  # file_chunk_md5
                data_md5 = plain[off : off + 16].hex().upper()
                off += 16
                f_off, f_len, _f_bt, use_enc = struct.unpack_from("<qqBB", plain, off)
                off += 18
                iv_seed = 0
                if use_enc != 0:
                    iv_seed = struct.unpack_from("<q", plain, off)[0]
                    off += 8
                off += tag_size
                self.entries[fn] = VfsFileEntry(
                    path=fn,
                    chunk_md5=chunk_md5,
                    data_md5=data_md5,
                    offset=f_off,
                    length=f_len,
                    encrypted=use_enc != 0,
                    iv_seed=iv_seed,
                )

        if len(self.entries) != file_cnt:
            raise ValueError(
                f"BLC file count mismatch for {self.block_name}: parsed {len(self.entries)}, header {file_cnt}"
            )

    def _resolve_chunk(self, chunk_md5: str) -> Path:
        p_chk = self.persistent_dir / f"{chunk_md5}.chk"
        if p_chk.is_file():
            return p_chk
        s_chk = self.streaming_dir / f"{chunk_md5}.chk"
        if s_chk.is_file():
            return s_chk
        raise FileNotFoundError(
            f"Missing VFS chunk {chunk_md5}.chk for block {self.block_id} ({self.block_name})"
        )

    def read_file(self, vfs_path: str, verify_md5: bool = True) -> bytes:
        entry = self.entries[vfs_path]
        chk_path = self._resolve_chunk(entry.chunk_md5)
        with chk_path.open("rb") as f:
            f.seek(entry.offset)
            buf = f.read(entry.length)
        if len(buf) != entry.length:
            raise IOError(
                f"Short read on {vfs_path}: got {len(buf)} of {entry.length} bytes from {chk_path}"
            )
        if entry.encrypted:
            nonce = struct.pack("<iq", VFS_PROTO_VERSION, entry.iv_seed)
            buf = chacha20_xor(buf, VFS_CHACHA_KEY, nonce, counter=1)
        if verify_md5:
            actual_md5 = hashlib.md5(buf).hexdigest().upper()
            if actual_md5 != entry.data_md5:
                raise ValueError(
                    f"MD5 mismatch on {vfs_path}: expected {entry.data_md5}, got {actual_md5}"
                )
        return buf


# ---------------------------------------------------------------------------
# SparkBuffer Binary Deserializer
# ---------------------------------------------------------------------------

SPARK_BOOL = 0
SPARK_BYTE = 1
SPARK_INT = 2
SPARK_LONG = 3
SPARK_FLOAT = 4
SPARK_DOUBLE = 5
SPARK_ENUM = 6
SPARK_STRING = 7
SPARK_BEAN = 8
SPARK_ARRAY = 9
SPARK_MAP = 10

_SPARK_ALIGN = {
    SPARK_BOOL: 1,
    SPARK_BYTE: 1,
    SPARK_INT: 4,
    SPARK_LONG: 8,
    SPARK_FLOAT: 4,
    SPARK_DOUBLE: 8,
    SPARK_ENUM: 4,
    SPARK_STRING: 4,
    SPARK_BEAN: 4,
    SPARK_ARRAY: 4,
    SPARK_MAP: 4,
}
_SPARK_SIZE = dict(_SPARK_ALIGN)


def _align(pos: int, alignment: int) -> int:
    return (pos + alignment - 1) & ~(alignment - 1) if alignment > 1 else pos


def _read_cstr(data: bytes, pos: int) -> tuple[str, int]:
    end = data.index(0, pos)
    return data[pos:end].decode("utf-8"), end + 1


def parse_sparkbuffer(
    data: bytes,
    maps_as_kv: bool = False,
    flatten_i18n: bool = False,
    i18n_map: dict[int, str] | None = None,
) -> tuple[int, str, Any]:
    """Decode a SparkBuffer binary table into Python dicts/lists/primitives.

    Returns (root_type_code, root_name, decoded_value).
    Enums are emitted as integer values for consistency with C# server models.

    Options:
      maps_as_kv: When True, SparkBuffer maps are emitted as deterministically
        key-sorted [{"Key": k, "Value": v}, ...] lists preserving native int/str keys.
      flatten_i18n: When True, I18nText beans are flattened directly to strings
        ("" if id == 0 else i18n_map.get(id, text)).
      i18n_map: Optional int64 -> str localization lookup used when flatten_i18n=True.
    """
    type_defs_ptr, root_def_ptr, data_ptr = struct.unpack_from("<iii", data, 0)
    pos = _align(type_defs_ptr, 4)
    type_cnt = struct.unpack_from("<i", data, pos)[0]
    pos += 4

    beans: dict[int, tuple[str, list[tuple[str, int, int, int | None, int | None, int | None, int | None]]]] = {}
    for _ in range(type_cnt):
        tag = data[pos]
        pos += 1
        pos = _align(pos, 4)
        if tag == SPARK_BEAN:
            type_hash = struct.unpack_from("<i", data, pos)[0]
            pos += 4
            bean_name, pos = _read_cstr(data, pos)
            pos = _align(pos, 4)
            field_cnt = struct.unpack_from("<i", data, pos)[0]
            pos += 4
            fields = []
            cur_offset = 0
            for _ in range(field_cnt):
                fname, pos = _read_cstr(data, pos)
                ftype = data[pos]
                pos += 1
                sub1 = sub2 = th1 = th2 = None
                if ftype in (SPARK_ENUM, SPARK_BEAN):
                    pos = _align(pos, 4)
                    th1 = struct.unpack_from("<i", data, pos)[0]
                    pos += 4
                elif ftype == SPARK_ARRAY:
                    sub1 = data[pos]
                    pos += 1
                    if sub1 in (SPARK_ENUM, SPARK_BEAN):
                        pos = _align(pos, 4)
                        th1 = struct.unpack_from("<i", data, pos)[0]
                        pos += 4
                elif ftype == SPARK_MAP:
                    sub1 = data[pos]
                    pos += 1
                    if sub1 in (SPARK_ENUM, SPARK_BEAN):
                        pos = _align(pos, 4)
                        th1 = struct.unpack_from("<i", data, pos)[0]
                        pos += 4
                    sub2 = data[pos]
                    pos += 1
                    if sub2 in (SPARK_ENUM, SPARK_BEAN):
                        pos = _align(pos, 4)
                        th2 = struct.unpack_from("<i", data, pos)[0]
                        pos += 4
                cur_offset = _align(cur_offset, _SPARK_ALIGN[ftype])
                fields.append((fname, ftype, cur_offset, sub1, th1, sub2, th2))
                cur_offset += _SPARK_SIZE[ftype]
            beans[type_hash] = (bean_name, fields)
        elif tag == SPARK_ENUM:
            pos += 4  # type_hash
            _, pos = _read_cstr(data, pos)
            pos = _align(pos, 4)
            item_cnt = struct.unpack_from("<i", data, pos)[0]
            pos += 4
            for _ in range(item_cnt):
                _, pos = _read_cstr(data, pos)
                pos = _align(pos, 4)
                pos += 4  # enum int value
        else:
            raise ValueError(f"Unknown SparkBuffer typedef tag: {tag}")

    pos = root_def_ptr
    root_type = data[pos]
    pos += 1
    root_name, pos = _read_cstr(data, pos)
    rsub1 = rsub2 = rth1 = rth2 = None
    if root_type in (SPARK_ENUM, SPARK_BEAN):
        pos = _align(pos, 4)
        rth1 = struct.unpack_from("<i", data, pos)[0]
        pos += 4
    elif root_type == SPARK_ARRAY:
        rsub1 = data[pos]
        pos += 1
        if rsub1 in (SPARK_ENUM, SPARK_BEAN):
            pos = _align(pos, 4)
            rth1 = struct.unpack_from("<i", data, pos)[0]
            pos += 4
    elif root_type == SPARK_MAP:
        rsub1 = data[pos]
        pos += 1
        if rsub1 in (SPARK_ENUM, SPARK_BEAN):
            pos = _align(pos, 4)
            rth1 = struct.unpack_from("<i", data, pos)[0]
            pos += 4
        rsub2 = data[pos]
        pos += 1
        if rsub2 in (SPARK_ENUM, SPARK_BEAN):
            pos = _align(pos, 4)
            rth2 = struct.unpack_from("<i", data, pos)[0]
            pos += 4
    else:
        raise ValueError(f"Unsupported SparkBuffer root type: {root_type}")

    def read_elem(
        ft: int,
        p: int,
        s1: int | None = None,
        t1: int | None = None,
        s2: int | None = None,
        t2: int | None = None,
    ) -> tuple[Any, int]:
        p = _align(p, _SPARK_ALIGN[ft])
        if ft == SPARK_BOOL:
            return (data[p] != 0), p + 1
        if ft == SPARK_BYTE:
            return data[p], p + 1
        if ft == SPARK_INT:
            return struct.unpack_from("<i", data, p)[0], p + 4
        if ft == SPARK_LONG:
            return struct.unpack_from("<q", data, p)[0], p + 8
        if ft == SPARK_FLOAT:
            return struct.unpack_from("<f", data, p)[0], p + 4
        if ft == SPARK_DOUBLE:
            return struct.unpack_from("<d", data, p)[0], p + 8
        if ft == SPARK_ENUM:
            return struct.unpack_from("<i", data, p)[0], p + 4
        if ft == SPARK_STRING:
            off = struct.unpack_from("<i", data, p)[0]
            if off < 0:
                return "", p + 4
            s, _ = _read_cstr(data, off)
            return s, p + 4
        if ft == SPARK_BEAN:
            off = struct.unpack_from("<i", data, p)[0]
            if off < 0:
                if flatten_i18n and t1 is not None and t1 in beans and beans[t1][0] == "I18nText":
                    return "", p + 4
                return None, p + 4
            return read_bean(off, t1), p + 4  # type: ignore[arg-type]
        if ft == SPARK_ARRAY:
            off = struct.unpack_from("<i", data, p)[0]
            if off < 0:
                return [], p + 4
            return read_array(off, s1, t1), p + 4  # type: ignore[arg-type]
        if ft == SPARK_MAP:
            off = struct.unpack_from("<i", data, p)[0]
            if off < 0:
                return ([] if maps_as_kv else {}), p + 4
            return read_map(off, s1, t1, s2, t2), p + 4  # type: ignore[arg-type]
        raise ValueError(f"Unsupported SparkBuffer field type: {ft}")

    def read_bean(addr: int, type_hash: int) -> Any:
        bean_name, fields = beans[type_hash]
        out: dict[str, Any] = {}
        for fname, ftype, foff, s1, t1, s2, t2 in fields:
            val, _ = read_elem(ftype, addr + foff, s1, t1, s2, t2)
            out[fname] = val
        if flatten_i18n and bean_name == "I18nText":
            text_id = out.get("id", 0)
            fallback_text = out.get("text", "")
            if text_id == 0:
                return ""
            if i18n_map is not None:
                return i18n_map.get(text_id, fallback_text)
            return fallback_text
        return out

    def read_array(addr: int, elem_type: int, elem_hash: int | None) -> list[Any]:
        count = struct.unpack_from("<i", data, addr)[0]
        p = addr + 4
        res: list[Any] = []
        for _ in range(count):
            v, p = read_elem(elem_type, p, t1=elem_hash)
            res.append(v)
        return res

    def read_map(
        addr: int,
        key_type: int,
        key_hash: int | None,
        val_type: int,
        val_hash: int | None,
    ) -> dict[str, Any] | list[dict[str, Any]]:
        slots = struct.unpack_from("<i", data, addr)[0]
        p = addr + 4
        if maps_as_kv:
            pairs: list[tuple[Any, Any]] = []
            for _ in range(slots):
                soff, bsz = struct.unpack_from("<ii", data, p)
                p += 8
                if bsz <= 0:
                    continue
                ep = soff
                for _ in range(bsz):
                    k, ep = read_elem(key_type, ep, t1=key_hash)
                    v, ep = read_elem(val_type, ep, t1=val_hash)
                    pairs.append((k, v))
            try:
                pairs.sort(key=lambda kv: kv[0])
            except TypeError:
                pairs.sort(key=lambda kv: str(kv[0]))
            return [{"Key": k, "Value": v} for k, v in pairs]

        res: dict[str, Any] = {}
        for _ in range(slots):
            soff, bsz = struct.unpack_from("<ii", data, p)
            p += 8
            if bsz <= 0:
                continue
            ep = soff
            for _ in range(bsz):
                k, ep = read_elem(key_type, ep, t1=key_hash)
                v, ep = read_elem(val_type, ep, t1=val_hash)
                res[str(k)] = v
        return res

    if root_type == SPARK_BEAN:
        decoded: Any = read_bean(data_ptr, rth1)  # type: ignore[arg-type]
    elif root_type == SPARK_ARRAY:
        decoded = read_array(data_ptr, rsub1, rth1)  # type: ignore[arg-type]
    else:
        decoded = read_map(data_ptr, rsub1, rth1, rsub2, rth2)  # type: ignore[arg-type]

    return root_type, root_name, decoded


def load_i18n_map(table_vfs: EndfieldVfsBlock, lang: str) -> dict[int, str]:
    """Fast-path loader for I18nTextTable_<LANG>.bytes (int64 -> utf-8 str)."""
    vfs_path = f"Data/TableCfg/I18nTextTable_{lang}.bytes"
    if vfs_path not in table_vfs.entries:
        return {}
    data = table_vfs.read_file(vfs_path, verify_md5=True)
    _, _, data_ptr = struct.unpack_from("<iii", data, 0)
    slots = struct.unpack_from("<i", data, data_ptr)[0]
    p = data_ptr + 4
    out: dict[int, str] = {}
    for _ in range(slots):
        soff, bsz = struct.unpack_from("<ii", data, p)
        p += 8
        if bsz <= 0:
            continue
        ep = soff
        for _ in range(bsz):
            ep = (ep + 7) & ~7
            key = struct.unpack_from("<q", data, ep)[0]
            ep += 8
            str_off = struct.unpack_from("<i", data, ep)[0]
            ep += 4
            if str_off >= 0:
                end = data.index(0, str_off)
                out[key] = data[str_off:end].decode("utf-8")
    return out


def hydrate_i18n(obj: Any, i18n: dict[int, str]) -> Any:
    """Populate `text` on SparkBuffer I18nText objects ({id, text}) in place."""
    if not i18n:
        return obj
    if isinstance(obj, dict):
        if len(obj) == 2 and "id" in obj and "text" in obj and isinstance(obj["id"], int) and obj["text"] == "":
            text_id = obj["id"]
            if text_id != 0:
                resolved = i18n.get(text_id)
                if resolved is not None:
                    obj["text"] = resolved
            return obj
        for v in obj.values():
            if isinstance(v, (dict, list)):
                hydrate_i18n(v, i18n)
    elif isinstance(obj, list):
        for v in obj:
            if isinstance(v, (dict, list)):
                hydrate_i18n(v, i18n)
    return obj


# ---------------------------------------------------------------------------
# Mission & Quest Aggregation (Data/Json/MissionRuntimeAsset/*.json)
# ---------------------------------------------------------------------------

def _unwrap_const(val: Any) -> Any:
    if isinstance(val, dict) and "constValue" in val and len(val) <= 2:
        return val["constValue"]
    return val


def _short_type_name(full_type: str) -> str:
    if not full_type:
        return ""
    base = full_type.split(",", 1)[0].strip()
    return base.rsplit(".", 1)[-1]


def extract_missions_and_quests(
    json_vfs: EndfieldVfsBlock,
) -> tuple[dict[str, Any], dict[str, Any]]:
    prefix = "Data/Json/MissionRuntimeAsset/"
    meta_by_id: dict[str, dict[str, Any]] = {}
    mission_paths: list[str] = []

    for path in sorted(json_vfs.entries):
        if not path.startswith(prefix) or not path.endswith(".json"):
            continue
        if path.endswith("_meta.json"):
            meta_doc = json.loads(json_vfs.read_file(path, verify_md5=True).decode("utf-8"))
            mid = meta_doc.get("missionId")
            if mid:
                meta_by_id[mid] = meta_doc
        else:
            mission_paths.append(path)

    missions: dict[str, Any] = {}
    quests: dict[str, Any] = {}

    for path in mission_paths:
        doc = json.loads(json_vfs.read_file(path, verify_md5=True).decode("utf-8"))
        mission_id = doc.get("missionId")
        if not mission_id:
            continue

        quest_dic = doc.get("questDic") or {}
        meta = meta_by_id.get(mission_id) or {}
        name_obj = doc.get("missionName") or {}
        desc_obj = doc.get("missionDescription") or {}

        missions[mission_id] = {
            "missionId": mission_id,
            "missionType": doc.get("missionType", 0),
            "baseMissionImportance": doc.get("baseMissionImportance", 0),
            "overrideImportance": doc.get("overrideImportance", 0),
            "sortId": doc.get("sortId", 0),
            "charId": doc.get("charId", ""),
            "levelId": doc.get("levelId", ""),
            "rewardId": doc.get("rewardId", ""),
            "scope": doc.get("scope", 0),
            "missionChapterBitmask": doc.get("missionChapterBitmask", 0),
            "missionNameKey": name_obj.get("key", "") if isinstance(name_obj, dict) else "",
            "missionDescKey": desc_obj.get("key", "") if isinstance(desc_obj, dict) else "",
            "acceptMode": meta.get("acceptMode"),
            "mainPathQuests": doc.get("mainPathQuests") or [],
            "questIds": list(quest_dic.keys()),
            "questCount": len(quest_dic),
        }

        for qid, q in quest_dic.items():
            objectives_out: list[dict[str, Any]] = []
            for obj in q.get("objectiveList") or []:
                cond = obj.get("condition") or {}
                obj_desc = obj.get("description") or {}
                entry: dict[str, Any] = {
                    "uniqueId": cond.get("uniqueId", "") if isinstance(cond, dict) else "",
                    "conditionType": _short_type_name(cond.get("$type", "")) if isinstance(cond, dict) else "",
                    "multiple": bool(obj.get("multiple", False)),
                }
                if isinstance(obj_desc, dict) and obj_desc.get("key"):
                    entry["descriptionKey"] = obj_desc["key"]
                if isinstance(cond, dict):
                    if "_progressToCompare" in cond:
                        entry["progressToCompare"] = _unwrap_const(cond["_progressToCompare"])
                    if "_dialogId" in cond:
                        entry["dialogId"] = _unwrap_const(cond["_dialogId"])
                    if "_finishId" in cond:
                        entry["finishId"] = _unwrap_const(cond["_finishId"])
                    if "_mapId" in cond:
                        entry["mapId"] = _unwrap_const(cond["_mapId"])
                    if "_areaId" in cond:
                        entry["areaId"] = _unwrap_const(cond["_areaId"])
                    if "_itemId" in cond:
                        entry["itemId"] = _unwrap_const(cond["_itemId"])
                    if "_scriptId" in cond:
                        entry["scriptId"] = _unwrap_const(cond["_scriptId"])
                objectives_out.append(entry)

            quests[qid] = {
                "questId": qid,
                "missionId": mission_id,
                "questType": q.get("questType", 0),
                "rewardId": q.get("rewardId", ""),
                "objectiveConditionNum": q.get("objectiveConditionNum", 0),
                "overrideLevelId": bool(q.get("overrideLevelId", False)),
                "levelIdOverride": q.get("levelIdOverride", ""),
                "flowIndex": q.get("flowIndex", 0),
                "prevQuestIdList": q.get("prevQuestIdList") or [],
                "needItemIds": q.get("needItemIds") or [],
                "objectives": objectives_out,
            }

    return missions, quests


# ---------------------------------------------------------------------------
# StringPool (USPC + LZ4 block) & MemoryPack FactoryChapterSimpleData Decoder
# ---------------------------------------------------------------------------

def _lz4_decompress_block(src: bytes, expected_size: int) -> bytes:
    """Pure-Python LZ4 raw block decompressor (no third-party dependencies)."""
    out = bytearray()
    i = 0
    n = len(src)
    while i < n:
        token = src[i]
        i += 1
        lit_len = token >> 4
        if lit_len == 15:
            while i < n:
                b = src[i]
                i += 1
                lit_len += b
                if b != 255:
                    break
        if lit_len:
            out.extend(src[i : i + lit_len])
            i += lit_len
        if i >= n:
            break
        offset = src[i] | (src[i + 1] << 8)
        i += 2
        if offset <= 0 or offset > len(out):
            raise ValueError(f"Invalid LZ4 match offset {offset} at out_pos={len(out)}")
        match_len = (token & 0x0F) + 4
        if (token & 0x0F) == 15:
            while i < n:
                b = src[i]
                i += 1
                match_len += b
                if b != 255:
                    break
        pos = len(out) - offset
        if match_len <= offset:
            out.extend(out[pos : pos + match_len])
        else:
            pat = bytes(out[pos : pos + offset])
            full, rem = divmod(match_len, offset)
            if full:
                out.extend(pat * full)
            if rem:
                out.extend(pat[:rem])
    if len(out) != expected_size:
        raise ValueError(
            f"LZ4 decompressed size mismatch: got {len(out)}, expected {expected_size}"
        )
    return bytes(out)


def load_string_pool(json_vfs: EndfieldVfsBlock) -> list[str]:
    """Decode Data/Json/StringPool/StringPool0..N.byte (USPC/LZ4) into a flat string list."""
    chunk_re = re.compile(r"^Data/Json/StringPool/StringPool(\d+)\.byte$")
    chunks: list[tuple[int, str]] = []
    for path in json_vfs.entries:
        m = chunk_re.match(path)
        if m:
            chunks.append((int(m.group(1)), path))
    chunks.sort(key=lambda pair: pair[0])
    if not chunks:
        raise FileNotFoundError("No Data/Json/StringPool/StringPool*.byte files found in JsonData VFS")
    expected_indices = list(range(len(chunks)))
    actual_indices = [idx for idx, _ in chunks]
    if actual_indices != expected_indices:
        raise ValueError(f"Non-contiguous StringPool chunk indices: {actual_indices[:5]}..{actual_indices[-5:]}")

    strings: list[str] = []
    for _, vfs_path in chunks:
        raw = json_vfs.read_file(vfs_path, verify_md5=True)
        # StringPool0.byte has a leading 4-byte max-chunk-index prefix before the 'USPC' header.
        off = 0 if raw[:4] == b"USPC" else 4
        magic, _ver, compressed, count, uncomp_sz, comp_sz = struct.unpack_from("<4sIIIII", raw, off)
        if magic != b"USPC":
            raise ValueError(f"Invalid StringPool magic {magic!r} in {vfs_path}")
        payload = raw[off + 24 : off + 24 + comp_sz]
        dec = _lz4_decompress_block(payload, uncomp_sz) if compressed else payload
        dec_count = struct.unpack_from("<I", dec, 0)[0]
        if dec_count != count:
            raise ValueError(f"StringPool count mismatch in {vfs_path}: header={count}, body={dec_count}")
        offsets = struct.unpack_from(f"<{count}I", dec, 4)
        base = 4 + count * 4
        for o in offsets:
            slen = struct.unpack_from("<I", dec, base + o)[0]
            strings.append(dec[base + o + 4 : base + o + 4 + slen].decode("utf-8"))
    return strings


class _MemoryPackReader:
    """Minimal little-endian MemoryPack reader with StringPool string lookup."""

    def __init__(self, data: bytes, string_pool: list[str]) -> None:
        self.data = data
        self.pos = 0
        self.string_pool = string_pool

    def u8(self) -> int:
        v = self.data[self.pos]
        self.pos += 1
        return v

    def i32(self) -> int:
        v = struct.unpack_from("<i", self.data, self.pos)[0]
        self.pos += 4
        return v

    def i64(self) -> int:
        v = struct.unpack_from("<q", self.data, self.pos)[0]
        self.pos += 8
        return v

    def f32(self) -> float:
        v = struct.unpack_from("<f", self.data, self.pos)[0]
        self.pos += 4
        return v

    def sp_str(self) -> str | None:
        idx = self.i32()
        if idx == -1:
            return ""
        if idx < -1:
            return None
        return self.string_pool[idx]


def _read_mp_region_area_data(r: _MemoryPackReader) -> dict[str, Any]:
    """Decode Beyond_Gameplay_LevelFactoryRegionAreaDataForMemoryPack (6 fields)."""
    mc = r.u8()
    if mc != 6:
        raise ValueError(f"Unexpected LevelFactoryRegionAreaData memberCount={mc} at {r.pos - 1}")
    core_region_height = r.f32()
    index = r.i32()
    is_main = bool(r.u8())
    max_level = r.i32()
    lvl_cnt = r.i32()
    levels: list[dict[str, Any]] = []
    if lvl_cnt > 0:
        for _ in range(lvl_cnt):
            lmc = r.u8()
            if lmc != 2:
                raise ValueError(f"Unexpected panel level memberCount={lmc} at {r.pos - 1}")
            lv = r.i32()
            rect_cnt = r.i32()
            rects: list[dict[str, int]] = []
            if rect_cnt > 0:
                for _ in range(rect_cnt):
                    rmc = r.u8()
                    if rmc != 2:
                        raise ValueError(f"Unexpected BoundsInt memberCount={rmc} at {r.pos - 1}")
                    dx, dy, dz = r.i32(), r.i32(), r.i32()
                    sx, sy, sz = r.i32(), r.i32(), r.i32()
                    rects.append({"sx": sx, "sy": sy, "sz": sz, "dx": dx, "dy": dy, "dz": dz})
            levels.append({"level": lv, "rects": rects})
    max_cnt = r.i32()
    return {
        "coreRegionHeight": core_region_height,
        "index": index,
        "isMain": is_main,
        "maxLevel": max_level,
        "levels": levels,
        "maxCnt": max_cnt,
    }


def _parse_factory_chapter_simple_data(
    raw: bytes, string_pool: list[str]
) -> list[dict[str, Any]]:
    """Byte-exact MemoryPack decoder for FactoryChapterSimpleData_<chapter>.json."""
    r = _MemoryPackReader(raw, string_pool)
    root_mc = r.u8()
    if root_mc != 1:
        raise ValueError(f"Unexpected FactoryChapterSimpleData root memberCount={root_mc}")
    entry_cnt = r.i32()
    regions_out: list[dict[str, Any]] = []
    for _ in range(entry_cnt):
        sub_data_parent_id = r.i64()
        emc = r.u8()
        if emc != 3:
            raise ValueError(f"Unexpected sub-scene entry memberCount={emc} at {r.pos - 1}")
        level_id = r.sp_str() or ""
        mine_cnt = r.i32()
        mines: list[dict[str, Any]] = []
        if mine_cnt > 0:
            for _ in range(mine_cnt):
                mmc = r.u8()
                if mmc != 7:
                    raise ValueError(f"Unexpected mine entry memberCount={mmc} at {r.pos - 1}")
                dcnt = r.i32()
                density_level = [r.i32() for _ in range(max(0, dcnt))]
                item_id = r.sp_str() or ""
                logic_id = r.i64()
                mine_height = r.f32()
                offset = r.f32()
                proto_id = r.sp_str() or ""
                tmc = r.u8()
                if tmc != 3:
                    raise ValueError(f"Unexpected mine transform memberCount={tmc} at {r.pos - 1}")
                face = r.i32()
                pos_x, pos_z = r.i32(), r.i32()
                voxel_x, voxel_y, voxel_z = r.i32(), r.i32(), r.i32()
                mines.append(
                    {
                        "densityLevel": density_level,
                        "itemId": item_id,
                        "logicId": logic_id,
                        "mineHeight": mine_height,
                        "offset": offset,
                        "protoId": proto_id,
                        "trans": {
                            "face": face,
                            "posX": pos_x,
                            "posZ": pos_z,
                            "voxelX": voxel_x,
                            "voxelY": voxel_y,
                            "voxelZ": voxel_z,
                        },
                    }
                )
            mines.sort(key=lambda m: int(m["logicId"]))
        reg_cnt = r.i32()
        if reg_cnt > 0:
            for reg_idx in range(reg_cnt):
                rmc = r.u8()
                if rmc != 4:
                    raise ValueError(f"Unexpected region entry memberCount={rmc} at {r.pos - 1}")
                panel_cnt = r.i32()
                panels = [_read_mp_region_area_data(r) for _ in range(max(0, panel_cnt))]
                soil_cnt = r.i32()
                soil_panels = [_read_mp_region_area_data(r) for _ in range(max(0, soil_cnt))]
                _extra_id = r.i64()
                region_id = r.sp_str() or ""
                regions_out.append(
                    {
                        "subDataParentId": sub_data_parent_id,
                        "levelId": level_id,
                        "regionId": region_id,
                        "panels": panels,
                        "soilPanels": soil_panels,
                        "mines": mines if reg_idx == 0 else [],
                    }
                )
        elif mines:
            regions_out.append(
                {
                    "subDataParentId": sub_data_parent_id,
                    "levelId": level_id,
                    "regionId": "",
                    "panels": [],
                    "soilPanels": [],
                    "mines": mines,
                }
            )
    if r.pos != len(raw):
        raise ValueError(
            f"FactoryChapterSimpleData trailing bytes: consumed {r.pos} of {len(raw)}"
        )
    return regions_out


def _find_hub_inst_key(
    json_vfs: EndfieldVfsBlock,
    string_pool: list[str],
    level_id: str,
    template_id: str,
) -> str:
    """Resolve exact hub instKey (e.g. map01_lv001_sp_hub_1) from LevelData sub-factory files."""
    exact_name = f"{level_id}_{template_id}"
    prefix_name = f"{exact_name}_"
    candidates = [
        (idx, s)
        for idx, s in enumerate(string_pool)
        if s == exact_name or s.startswith(prefix_name)
    ]
    if not candidates:
        raise ValueError(f"No StringPool entry matching {exact_name}[_*] for {level_id}")

    sub_fac_paths = sorted(
        p
        for p in json_vfs.entries
        if p.startswith(f"Data/Json/LevelData/{level_id}/")
        and p.endswith(".json")
        and ("_sub_factory" in p or "_sub_fac" in p)
    )
    matched: list[str] = []
    for vfs_path in sub_fac_paths:
        raw = json_vfs.read_file(vfs_path, verify_md5=True)
        for sid, s in candidates:
            if struct.pack("<I", sid) in raw and s not in matched:
                matched.append(s)
    if len(matched) != 1:
        raise ValueError(
            f"Expected exactly 1 hub instKey for {level_id} ({template_id}), found {matched}"
        )
    return matched[0]


def _flatten_area_rects(areas: list[dict[str, Any]]) -> list[dict[str, int]]:
    """Map MemoryPack BoundsInt (sx,sy,sz,dx,dy,dz) to SCD_RECT_INT axes (x,y,z,l,w,h)."""
    rects_out: list[dict[str, int]] = []
    for area in areas:
        idx = int(area["index"])
        for lv_entry in area["levels"]:
            lv = int(lv_entry["level"])
            for rc in lv_entry["rects"]:
                rects_out.append(
                    {
                        "index": idx,
                        "level": lv,
                        "x": int(rc["sx"]),
                        "y": int(rc["sy"]),
                        "z": int(rc["sz"]),
                        "l": int(rc["dx"]),
                        "w": int(rc["dz"]),
                        "h": int(rc["dy"]),
                    }
                )
    rects_out.sort(key=lambda r: (r["index"], r["level"], r["x"], r["z"]))
    return rects_out


def extract_factory_chapter_panels(
    json_vfs: EndfieldVfsBlock,
    table_vfs: EndfieldVfsBlock,
    map_id_table: dict[str, Any],
    level_basic_info: dict[str, Any],
    string_pool: list[str] | None = None,
) -> dict[str, Any]:
    """Decode FactoryChapterSimpleData_domain_{1,2}.json into FactoryChapterPanels.json."""
    if string_pool is None:
        string_pool = load_string_pool(json_vfs)

    # Read hub footprints (width, depth) & requireHubBuildingId directly from 1.7.2 TableCfg.
    _, _, building_table = parse_sparkbuffer(
        table_vfs.read_file("Data/TableCfg/FactoryBuildingTable.bytes", verify_md5=True)
    )
    _, _, main_region_table = parse_sparkbuffer(
        table_vfs.read_file("Data/TableCfg/FactoryMainRegionTable.bytes", verify_md5=True)
    )
    map_str_to_num: dict[str, int] = map_id_table.get("mapIdStrToNum") or {}

    chapters_out: dict[str, Any] = {}
    for chapter_id in FACTORY_CHAPTER_IDS:
        vfs_path = (
            f"Data/Json/LevelGenForRuntime/FactoryChapterSimpleData/"
            f"FactoryChapterSimpleData_{chapter_id}.json"
        )
        raw = json_vfs.read_file(vfs_path, verify_md5=True)
        parsed_regions = _parse_factory_chapter_simple_data(raw, string_pool)

        # Group by levelId (each open-world level has 1 factory region).
        by_level: dict[str, dict[str, Any]] = {}
        for reg in parsed_regions:
            lid = reg["levelId"]
            if lid in by_level:
                raise ValueError(f"Duplicate factory region for {lid} in {chapter_id}")
            by_level[lid] = reg

        # Resolve mapId from MapIdTable using the level prefix (map01 -> 2, map02 -> 85).
        prefixes = {lid.split("_", 1)[0] for lid in by_level}
        if len(prefixes) != 1:
            raise ValueError(f"Expected 1 map prefix in {chapter_id}, got {sorted(prefixes)}")
        map_prefix = next(iter(prefixes))
        if map_prefix not in map_str_to_num:
            raise KeyError(f"Map prefix {map_prefix!r} not found in MapIdTable.mapIdStrToNum")
        map_id = int(map_str_to_num[map_prefix])

        levels_out: list[dict[str, Any]] = []
        for level_id in sorted(by_level):
            reg = by_level[level_id]
            lbi = level_basic_info.get(level_id)
            if not isinstance(lbi, dict) or "idNum" not in lbi:
                raise KeyError(f"Level {level_id!r} missing from LevelBasicInfoTable.json")
            scene_id = int(lbi["idNum"])

            raw_panels = reg["panels"]
            raw_soil = reg["soilPanels"]
            panels = _flatten_area_rects(raw_panels)
            soil_panels = _flatten_area_rects(raw_soil)

            core_region_height = float(raw_panels[0]["coreRegionHeight"]) if raw_panels else 0.0

            default_hub: dict[str, Any] | None = None
            if raw_panels:
                primary = raw_panels[0]
                template_id = "sp_hub_1" if primary["isMain"] else "sp_sub_hub_1"
                # Cross-check against FactoryMainRegionTable.
                mr_entry = main_region_table.get(level_id)
                if isinstance(mr_entry, dict) and mr_entry.get("list"):
                    expected_tpl = mr_entry["list"][0].get("requireHubBuildingId")
                    if expected_tpl and expected_tpl != template_id:
                        raise ValueError(
                            f"Hub template mismatch on {level_id}: binary={template_id}, table={expected_tpl}"
                        )
                bld = building_table.get(template_id) or {}
                rng = bld.get("range") or {}
                hub_w = int(rng.get("width", 9))
                hub_d = int(rng.get("depth", 9))

                lv1_candidates = [p for p in panels if p["index"] == int(primary["index"]) and p["level"] == 1]
                if len(lv1_candidates) != 1:
                    raise ValueError(f"Expected 1 Lv1 panel for {level_id}, found {len(lv1_candidates)}")
                lv1 = lv1_candidates[0]
                inst_key = _find_hub_inst_key(json_vfs, string_pool, level_id, template_id)
                default_hub = {
                    "templateId": template_id,
                    "instKey": inst_key,
                    "x": lv1["x"] + (lv1["l"] - hub_w) // 2,
                    "y": math.floor(core_region_height),
                    "z": lv1["z"] + (lv1["w"] - hub_d) // 2,
                }

            levels_out.append(
                {
                    "chapterId": chapter_id,
                    "mapId": map_id,
                    "levelId": level_id,
                    "sceneId": scene_id,
                    "regionId": reg["regionId"],
                    "coreRegionHeight": core_region_height,
                    "panels": panels,
                    "soilPanels": soil_panels,
                    "defaultHub": default_hub,
                    "mines": list(reg.get("mines") or []),
                }
            )

        chapters_out[chapter_id] = {
            "chapterId": chapter_id,
            "mapId": map_id,
            "levels": levels_out,
        }

    return chapters_out


BUS_TEMPLATE_DIMENSIONS: dict[str, tuple[int, int, int]] = {
    "region_102_bus_1_1": (4, 3, 28),
    "region_102_bus_1_2": (4, 3, 24),
    "region_102_bus_1_3": (4, 3, 24),
    "region_102_bus_1_4": (4, 3, 8),
}


def _try_parse_level_factory_region_data(
    raw: bytes,
    start_pos: int,
    string_pool: list[str],
) -> tuple[dict[str, Any], int] | None:
    """Byte-exact 27-field (0x1B) Beyond_Gameplay_LevelFactoryRegionDataForMemoryPack decoder."""
    if start_pos + 85 > len(raw) or raw[start_pos] != 0x1B:
        return None
    r = _MemoryPackReader(raw, string_pool)
    r.pos = start_pos + 1
    try:
        # 14 LevelEntityData base fields (fixed 80 bytes):
        _aoi = r.i32()
        _script_id = r.i64()
        _create_state = r.i32()
        _dep_grp = r.i64()
        ent_key = r.sp_str()
        if ent_key is None:
            return None
        ent_type = r.i32()
        if r.u8() not in (0, 1) or r.u8() not in (0, 1):
            return None
        level_logic_id = struct.unpack_from("<Q", r.data, r.pos)[0]
        r.pos += 8
        if r.u8() not in (0, 1):
            return None
        r.pos += 36  # position(12) + rotation(12) + scale(12)
        if r.u8() not in (0, 1):
            return None
        if r.pos != start_pos + 81:
            return None

        # 14: areas
        areas_cnt = r.i32()
        if areas_cnt < -1 or areas_cnt > 64:
            return None
        for _ in range(max(0, areas_cnt)):
            _read_mp_region_area_data(r)

        # 15: buildableRange (mc == 8)
        br_cnt = r.i32()
        if br_cnt < -1 or br_cnt > 64:
            return None
        for _ in range(max(0, br_cnt)):
            if r.u8() != 8:
                return None
            _ = r.i32()
            for _ in range(2):
                mcnt = r.i32()
                if mcnt < -1 or mcnt > 200000:
                    return None
                for _ in range(max(0, mcnt)):
                    if r.u8() != 2:
                        return None
                    r.pos += 12
            r.pos += 20

        # 16: buses (List<LevelFactoryRegionBusData>, mc == 6, 46 bytes each)
        bus_cnt = r.i32()
        if bus_cnt < -1 or bus_cnt > 128:
            return None
        buses: list[dict[str, Any]] = []
        for _ in range(max(0, bus_cnt)):
            if r.u8() != 6:
                return None
            ax, ay, az = r.f32(), r.f32(), r.f32()
            has_arc_b = r.u8()
            if has_arc_b not in (0, 1):
                return None
            inst_key = r.sp_str()
            tpl_id = r.sp_str()
            if inst_key is None or tpl_id is None:
                return None
            wx, wy, wz = r.f32(), r.f32(), r.f32()
            rx, ry, rz = r.f32(), r.f32(), r.f32()
            buses.append(
                {
                    "instKey": inst_key,
                    "templateId": tpl_id,
                    "worldPosition": [wx, wy, wz],
                    "worldRotation": [rx, ry, rz],
                    "hasArc": bool(has_arc_b),
                    "arcPosition": [ax, ay, az],
                }
            )

        # 17: cropPanels
        crop_cnt = r.i32()
        if crop_cnt < -1 or crop_cnt > 64:
            return None
        for _ in range(max(0, crop_cnt)):
            _read_mp_region_area_data(r)

        # 18: dynamicEntityId (u64)
        dyn_id = struct.unpack_from("<Q", r.data, r.pos)[0]
        r.pos += 8

        # 19: initialBelts
        ibelt_cnt = r.i32()
        if ibelt_cnt < -1 or ibelt_cnt > 1024:
            return None
        for _ in range(max(0, ibelt_cnt)):
            if r.u8() != 2:
                return None
            _ = r.sp_str()
            gp_mc = r.u8()
            if gp_mc == 3:
                _ = r.i32()
                scnt = r.i32()
                if scnt < -1 or scnt > 10000:
                    return None
                if scnt > 0:
                    r.pos += scnt * 8
                r.pos += 8
            elif gp_mc != 0xFF:
                return None

        # 20: initialBuildings
        ibld_cnt = r.i32()
        if ibld_cnt < -1 or ibld_cnt > 2048:
            return None
        for _ in range(max(0, ibld_cnt)):
            if r.u8() != 4:
                return None
            if r.u8() not in (0, 1):
                return None
            _ = r.sp_str()
            rcnt = r.i32()
            if rcnt < -1 or rcnt > 64:
                return None
            for _ in range(max(0, rcnt)):
                if r.u8() != 2:
                    return None
                r.pos += 8
            tmc = r.u8()
            if tmc == 3:
                r.pos += 24
            elif tmc != 0xFF:
                return None

        # 21: isMainRegion
        is_main = r.u8()
        if is_main not in (0, 1):
            return None

        # 22: mines
        mine_cnt = r.i32()
        if mine_cnt < -1 or mine_cnt > 2048:
            return None
        for _ in range(max(0, mine_cnt)):
            if r.u8() != 7:
                return None
            dcnt = r.i32()
            if dcnt < -1 or dcnt > 64:
                return None
            if dcnt > 0:
                r.pos += dcnt * 4
            _ = r.sp_str()
            r.pos += 16
            _ = r.sp_str()
            if r.u8() != 3:
                return None
            r.pos += 24

        # 23: powerStorageCapacity
        pwr_cap = r.i32()

        # 24: regionId
        reg_id = r.sp_str()
        if not reg_id:
            return None

        # 25: roads
        road_cnt = r.i32()
        if road_cnt < -1 or road_cnt > 1024:
            return None
        for _ in range(max(0, road_cnt)):
            gmc = r.u8()
            if gmc == 3:
                _ = r.i32()
                scnt = r.i32()
                if scnt < -1 or scnt > 10000:
                    return None
                if scnt > 0:
                    r.pos += scnt * 8
                r.pos += 8
            elif gmc != 0xFF:
                return None

        # 26: settlementAreas
        sa_cnt = r.i32()
        if sa_cnt < -1 or sa_cnt > 128:
            return None
        for _ in range(max(0, sa_cnt)):
            if r.u8() != 2:
                return None
            _ = r.sp_str()
            acnt = r.i32()
            if acnt < -1 or acnt > 128:
                return None
            for _ in range(max(0, acnt)):
                if r.u8() != 2:
                    return None
                r.pos += 24

        return (
            {
                "regionId": reg_id,
                "levelLogicId": level_logic_id,
                "entityType": ent_type,
                "dynamicEntityId": dyn_id,
                "isMainRegion": bool(is_main),
                "powerStorageCapacity": pwr_cap,
                "buses": buses,
            },
            r.pos,
        )
    except Exception:
        return None


def extract_factory_bus_structures(
    json_vfs: EndfieldVfsBlock,
    table_vfs: EndfieldVfsBlock,
    map_id_table: dict[str, Any],
    level_basic_info: dict[str, Any],
    string_pool: list[str] | None = None,
) -> dict[str, Any]:
    """Decode preset LevelFactoryRegionBusData instances from LevelData sub-factory files."""
    if string_pool is None:
        string_pool = load_string_pool(json_vfs)

    _, _, bus_tpl_table = parse_sparkbuffer(
        table_vfs.read_file("Data/TableCfg/FactoryBusStructureTable.bytes", verify_md5=True)
    )
    _, _, panel_store_table = parse_sparkbuffer(
        table_vfs.read_file("Data/TableCfg/FactoryPanelStoreTable.bytes", verify_md5=True)
    )
    valid_templates = set(bus_tpl_table.keys()) if isinstance(bus_tpl_table, dict) else set()
    map_str_to_num: dict[str, int] = map_id_table.get("mapIdStrToNum") or {}

    bus_table_out: dict[str, Any] = {}
    for chapter_id in FACTORY_CHAPTER_IDS:
        vfs_path = (
            f"Data/Json/LevelGenForRuntime/FactoryChapterSimpleData/"
            f"FactoryChapterSimpleData_{chapter_id}.json"
        )
        raw_ch = json_vfs.read_file(vfs_path, verify_md5=True)
        regs = _parse_factory_chapter_simple_data(raw_ch, string_pool)

        for reg in sorted(regs, key=lambda x: x["levelId"]):
            lid = reg["levelId"]
            expected_rid = reg["regionId"]
            if not expected_rid:
                continue

            map_prefix = lid.split("_", 1)[0]
            if map_prefix not in map_str_to_num:
                raise KeyError(f"Map prefix {map_prefix!r} not found in MapIdTable.mapIdStrToNum")
            chapter_map_id = int(map_str_to_num[map_prefix])

            lbi = level_basic_info.get(lid)
            if not isinstance(lbi, dict) or "idNum" not in lbi:
                raise KeyError(f"Level {lid!r} missing from LevelBasicInfoTable.json")
            scene_id = int(lbi["idNum"])

            sub_paths = sorted(
                p
                for p in json_vfs.entries
                if p.startswith(f"Data/Json/LevelData/{lid}/")
                and p.endswith(".json")
                and ("_sub_factory" in p or "_sub_fac" in p)
            )
            matched: list[dict[str, Any]] = []
            for spath in sub_paths:
                sraw = json_vfs.read_file(spath, verify_md5=True)
                pos = 0
                while True:
                    idx = sraw.find(b"\x1b", pos)
                    if idx == -1:
                        break
                    parsed = _try_parse_level_factory_region_data(sraw, idx, string_pool)
                    if parsed is not None and parsed[0]["regionId"] == expected_rid:
                        matched.append(parsed[0])
                        pos = parsed[1]
                    else:
                        pos = idx + 1

            if len(matched) != 1:
                raise ValueError(
                    f"Expected 1 LevelFactoryRegionData match for {lid} ({expected_rid}), got {len(matched)}"
                )

            for b in matched[0]["buses"]:
                ik = str(b["instKey"])
                tpl = str(b["templateId"])
                if valid_templates and tpl not in valid_templates:
                    raise ValueError(f"Bus {ik!r} uses unknown templateId {tpl!r}")
                if tpl not in BUS_TEMPLATE_DIMENSIONS:
                    raise KeyError(f"Missing dimensions for bus template {tpl!r}")

                w, h, d = BUS_TEMPLATE_DIMENSIONS[tpl]
                wx, wy, wz = [int(round(v)) for v in b["worldPosition"]]
                rx, ry, rz = [int(round(v)) for v in b["worldRotation"]]
                ax, ay, az = [int(round(v)) for v in b["arcPosition"]]
                rot_norm = ((ry % 360) + 360) % 360
                span_x = d if rot_norm in (90, 270) else w
                span_y = h
                span_z = w if rot_norm in (90, 270) else d
                min_x, max_x = wx - span_x // 2, wx + span_x // 2 - 1
                min_y, max_y = wy, wy + span_y - 1
                min_z, max_z = wz - span_z // 2, wz + span_z // 2 - 1
                if (min_x + max_x + 1) * 0.5 != b["worldPosition"][0] or min_y != b["worldPosition"][1] or (min_z + max_z + 1) * 0.5 != b["worldPosition"][2]:
                    raise ValueError(f"Bus {ik!r} AABB center mismatch vs worldPosition {b['worldPosition']}")

                bus_table_out[ik] = {
                    "id": ik,
                    "instKey": ik,
                    "templateId": tpl,
                    "chapterId": chapter_id,
                    "levelId": lid,
                    "regionId": expected_rid,
                    "mapId": chapter_map_id,
                    "sceneId": scene_id,
                    "nodeType": 2,
                    "worldPosition": {"x": wx, "y": wy, "z": wz},
                    "worldRotation": {"x": rx, "y": ry, "z": rz},
                    "hasArc": bool(b["hasArc"]),
                    "arcPosition": {"x": ax, "y": ay, "z": az},
                    "minPoint": {"x": min_x, "y": min_y, "z": min_z},
                    "maxPoint": {"x": max_x, "y": max_y, "z": max_z},
                    "size": {"x": span_x, "y": span_y, "z": span_z},
                }

    if isinstance(panel_store_table, dict):
        for good_id in sorted(panel_store_table):
            good = panel_store_table[good_id]
            if not isinstance(good, dict):
                continue
            actions = good.get("actions") or []
            params_list = good.get("actionParamsList") or []
            for idx, act in enumerate(actions):
                if act != 5114 or idx >= len(params_list):
                    continue
                ap_wrap = params_list[idx]
                ap = ap_wrap.get("actionParams") if isinstance(ap_wrap, dict) else None
                if not isinstance(ap, list) or len(ap) < 2:
                    continue
                lid, bid = str(ap[0]), str(ap[1])
                entry = bus_table_out.get(bid)
                if entry is None:
                    raise KeyError(
                        f"Panel store good {good_id!r} references missing busLineId {bid!r}"
                    )
                if entry["levelId"] != lid:
                    raise ValueError(
                        f"Panel store good {good_id!r} level mismatch for {bid!r}: {entry['levelId']!r} != {lid!r}"
                    )
                entry["panelStoreGoodId"] = str(good_id)

    return {k: bus_table_out[k] for k in sorted(bus_table_out)}


def _parse_interactive_template_property_map(
    raw: bytes,
    string_pool: list[str],
) -> dict[int, str]:
    """Decode InteractiveTemplateData.propertyIdToKeyMap paired with propertyKeyToIdMap."""
    n_pool = len(string_pool)
    for off in range(len(raw) - 10):
        if raw[off] != 1:
            continue
        cnt = struct.unpack_from("<i", raw, off + 1)[0]
        if not (1 <= cnt <= 64):
            continue
        end1 = off + 5 + cnt * 8
        end2 = end1 + 5 + cnt * 8
        if end2 > len(raw) or raw[end1] != 1:
            continue
        cnt2 = struct.unpack_from("<i", raw, end1 + 1)[0]
        if cnt2 != cnt:
            continue
        m1: dict[int, int] = {}
        ok = True
        for i in range(cnt):
            pid, sid = struct.unpack_from("<ii", raw, off + 5 + i * 8)
            if not (0 < pid < 100000 and 0 <= sid < n_pool):
                ok = False
                break
            m1[pid] = sid
        if not ok or len(m1) != cnt:
            continue
        m2: dict[int, int] = {}
        for i in range(cnt):
            sid, pid = struct.unpack_from("<ii", raw, end1 + 5 + i * 8)
            m2[pid] = sid
        if m1 == m2:
            return {pid: string_pool[sid] for pid, sid in sorted(m1.items())}
    raise ValueError("Failed to locate paired propertyIdToKeyMap / propertyKeyToIdMap")


def extract_interactive_fac_wrappers(
    table_vfs: EndfieldVfsBlock,
    json_vfs: EndfieldVfsBlock,
    string_pool: list[str] | None = None,
) -> dict[str, Any]:
    """Decode InteractiveFacWrapperTable.bytes + per-template factory_inst_id property key."""
    if string_pool is None:
        string_pool = load_string_pool(json_vfs)

    _, _, wrapper_tbl = parse_sparkbuffer(
        table_vfs.read_file("Data/TableCfg/InteractiveFacWrapperTable.bytes", verify_md5=True)
    )
    if not isinstance(wrapper_tbl, dict) or not wrapper_tbl:
        raise ValueError("InteractiveFacWrapperTable.bytes decoded empty or non-dict")

    tpl_to_fkey: dict[str, int] = {}
    enriched: dict[str, Any] = {}
    for building_id in sorted(wrapper_tbl):
        row = wrapper_tbl[building_id]
        if not isinstance(row, dict) or not row.get("interactiveTemplateId"):
            raise ValueError(f"Invalid InteractiveFacWrapperTable row for {building_id!r}: {row!r}")
        itpl = str(row["interactiveTemplateId"])
        if itpl not in tpl_to_fkey:
            vfs_path = f"Data/Json/Interactive/InteractiveData/data_{itpl}.json"
            if vfs_path not in json_vfs.entries:
                raise FileNotFoundError(f"Missing interactive template data {vfs_path!r}")
            raw_int = json_vfs.read_file(vfs_path, verify_md5=True)
            pmap = _parse_interactive_template_property_map(raw_int, string_pool)
            f_keys = [pid for pid, key in pmap.items() if key == "factory_inst_id"]
            if len(f_keys) != 1:
                raise ValueError(
                    f"Expected exactly 1 'factory_inst_id' key in {itpl!r}, got {f_keys} ({pmap})"
                )
            tpl_to_fkey[itpl] = int(f_keys[0])

        enriched[str(building_id)] = {
            "interactiveTemplateId": itpl,
            "factoryInstIdPropertyKey": tpl_to_fkey[itpl],
        }

    return enriched


# ---------------------------------------------------------------------------
# Core Config MemoryPack Decoders & Core Asset Extraction (--include-core)
# ---------------------------------------------------------------------------

def extract_teleport_validation_table(
    json_vfs: EndfieldVfsBlock,
    string_pool: list[str],
) -> dict[str, Any]:
    """Merge LevelScript plain JSON + 4 MemoryPack TeleportValidationDataTable files."""
    if TELEPORT_VALIDATION_PLAIN_PATH not in json_vfs.entries:
        raise FileNotFoundError(f"Missing VFS file: {TELEPORT_VALIDATION_PLAIN_PATH}")
    plain_doc = json.loads(
        json_vfs.read_file(TELEPORT_VALIDATION_PLAIN_PATH, verify_md5=True).decode("utf-8-sig")
    )
    merged: dict[str, Any] = dict(plain_doc.get("teleportValidationDatas") or {})

    for vfs_path in TELEPORT_VALIDATION_MP_PATHS:
        if vfs_path not in json_vfs.entries:
            raise FileNotFoundError(f"Missing VFS file: {vfs_path}")
        raw = json_vfs.read_file(vfs_path, verify_md5=True)
        r = _MemoryPackReader(raw, string_pool)
        root_mc = r.u8()
        if root_mc != 1:
            raise ValueError(f"Unexpected TeleportValidation root memberCount={root_mc} in {vfs_path}")
        count = r.i32()
        for _ in range(max(0, count)):
            key = r.sp_str()
            if key is None:
                raise ValueError(f"Null key in {vfs_path} at pos={r.pos}")
            entry_mc = r.u8()
            if entry_mc != 10:
                raise ValueError(
                    f"Unexpected TeleportValidation entry memberCount={entry_mc} in {vfs_path} at {r.pos - 1}"
                )
            deviation = r.f32()
            entry_id = r.sp_str()
            keep_anim = bool(r.u8())
            keep_cam = bool(r.u8())
            px, py, pz = r.f32(), r.f32(), r.f32()
            rx, ry, rz = r.f32(), r.f32(), r.f32()
            scene_id = r.sp_str()
            sub_data_parent_id = r.i64()
            teleport_reason = r.i32()
            ui_type_out = r.i32()
            merged[key] = {
                "subDataParentId": sub_data_parent_id,
                "id": entry_id,
                "teleportReason": teleport_reason,
                "sceneId": scene_id,
                "position": {"x": px, "y": py, "z": pz},
                "rotationEuler": {"x": rx, "y": ry, "z": rz},
                "uiTypeOut": ui_type_out,
                "deviation": deviation,
                "keepAnim": keep_anim,
                "keepCam": keep_cam,
            }
        if r.pos != len(raw):
            raise ValueError(
                f"TeleportValidation trailing bytes in {vfs_path}: consumed {r.pos} of {len(raw)}"
            )

    return {"teleportValidationDatas": merged}


def extract_level_config_table(
    json_vfs: EndfieldVfsBlock,
    string_pool: list[str],
) -> dict[str, Any]:
    """Decode all MemoryPack Data/Json/LevelConfig/*.json files into {m_id: obj, ...}."""
    prefix = "Data/Json/LevelConfig/"
    level_paths = sorted(
        p for p in json_vfs.entries if p.startswith(prefix) and p.endswith(".json")
    )
    if not level_paths:
        raise FileNotFoundError("No Data/Json/LevelConfig/*.json files found in JsonData VFS")

    levels: dict[str, Any] = {}
    for vfs_path in level_paths:
        raw = json_vfs.read_file(vfs_path, verify_md5=True)
        r = _MemoryPackReader(raw, string_pool)
        mc = r.u8()
        if mc != 18:
            raise ValueError(f"Unexpected LevelConfig memberCount={mc} in {vfs_path}")

        ds_mc = r.u8()
        if ds_mc == 255:
            default_state: dict[str, Any] | None = None
        else:
            if ds_mc != 3:
                raise ValueError(f"Unexpected LevelConfig m_defaultState memberCount={ds_mc} in {vfs_path}")
            exported_scene_cfg = r.sp_str()
            ds_name = r.sp_str()
            source_scene_name = r.sp_str()
            default_state = {
                "name": ds_name,
                "sourceSceneName": source_scene_name,
                "exportedSceneConfigPath": exported_scene_cfg,
            }

        dim_source_level_id = r.sp_str()
        enable_snow = bool(r.u8())
        m_id = r.sp_str()
        if not m_id:
            raise ValueError(f"Empty/null m_id in {vfs_path}")
        m_id_num = r.i32()
        is_dim_level = bool(r.u8())
        is_seamless = bool(r.u8())

        internal_i64_cnt = r.i32()
        if internal_i64_cnt > 0:
            r.pos += 8 * internal_i64_cnt

        grid_cnt = r.i32()
        level_grids: list[dict[str, int]] = []
        if grid_cnt > 0:
            for _ in range(grid_cnt):
                gx = r.i32()
                gy = r.i32()
                level_grids.append({"x": gx, "y": gy})

        map_id_str = r.sp_str()
        ipx, ipy, ipz = r.f32(), r.f32(), r.f32()
        irx, iry, irz = r.f32(), r.f32(), r.f32()
        lbx, lby = r.f32(), r.f32()
        rtx, rty = r.f32(), r.f32()
        scope = r.i32()
        spx, spy, spz = r.f32(), r.f32(), r.f32()
        water_start_audio = r.sp_str()
        water_stop_audio = r.sp_str()

        if r.pos != len(raw):
            raise ValueError(
                f"LevelConfig trailing bytes in {vfs_path}: consumed {r.pos} of {len(raw)}"
            )

        levels[m_id] = {
            "m_id": m_id,
            "m_idNum": m_id_num,
            "m_scope": scope,
            "m_isSeamless": is_seamless,
            "m_mapIdStr": map_id_str,
            "m_isDimensionLevel": is_dim_level,
            "m_dimensionSourceLevelId": dim_source_level_id,
            "m_startPos": {"x": spx, "y": spy, "z": spz},
            "m_playerInitPos": {"x": ipx, "y": ipy, "z": ipz},
            "m_playerInitRot": {"x": irx, "y": iry, "z": irz},
            "m_defaultState": default_state,
            "m_levelGrids": level_grids,
            "m_rectLeftBottom": {"x": lbx, "y": lby},
            "m_rectRightTop": {"x": rtx, "y": rty},
            "m_waterStartAudio": water_start_audio,
            "m_waterStopAudio": water_stop_audio,
            "m_enableFactoryBuildingSnowCoverage": enable_snow,
        }

    return levels


def _validate_common_skill_config(
    configs_dir: Path,
    str_id_num_entries: list[dict[str, Any]],
) -> None:
    """Validate that all skillIds in CommonSkillConfig.json exist in StrIdNumTable['skill_id']."""
    cfg_path = configs_dir / "CommonSkillConfig.json"
    if not cfg_path.is_file():
        return
    try:
        cfg = json.loads(cfg_path.read_text(encoding="utf-8-sig"))
    except Exception as exc:  # noqa: BLE001
        print(f"[extract] WARNING: failed to parse {cfg_path}: {exc}", file=sys.stderr)
        return

    skill_id_set: set[str] = set()
    for entry in str_id_num_entries:
        if entry.get("Key") == "skill_id":
            val = entry.get("Value") or {}
            dic = val.get("dic") or []
            if isinstance(dic, list):
                skill_id_set = {str(kv["Key"]) for kv in dic if isinstance(kv, dict) and "Key" in kv}
            elif isinstance(dic, dict):
                skill_id_set = set(dic.keys())
            break

    char_skills = (
        ((cfg.get("config") or {}).get("Character") or {}).get("skillConfigs") or []
    )
    configured = [
        str(item["skillId"])
        for item in char_skills
        if isinstance(item, dict) and item.get("skillId")
    ]
    missing_skills = [sid for sid in configured if sid not in skill_id_set]
    if missing_skills:
        print(
            f"[extract] WARNING: CommonSkillConfig.json skillId(s) missing from "
            f"StrIdNumTable['skill_id']: {', '.join(missing_skills)}",
            file=sys.stderr,
        )
    else:
        print(
            f"[extract] Validated CommonSkillConfig.json "
            f"({len(configured)}/{len(configured)} skillIds present in StrIdNumTable['skill_id'])"
        )


def _ensure_static_server_configs(ef_root: Path, configs_dir: Path) -> None:
    """Preserve existing GachaConfig.json & CommonSkillConfig.json; copy only if missing."""
    configs_dir.mkdir(parents=True, exist_ok=True)
    fallback_dirs = [
        ef_root / "configs",
        ef_root.parent / "server" / "assets" / "configs",
    ]
    for filename in STATIC_SERVER_CONFIGS:
        dst = configs_dir / filename
        if dst.is_file():
            continue
        copied = False
        for src_dir in fallback_dirs:
            src = src_dir / filename
            if src.is_file():
                shutil.copy2(src, dst)
                print(f"[extract] Copied missing static config {filename} from {src}")
                copied = True
                break
        if not copied:
            print(
                f"[extract] WARNING: static config {filename} not found in {configs_dir} "
                f"or fallback dirs ({', '.join(str(d) for d in fallback_dirs)})",
                file=sys.stderr,
            )


def extract_core_assets(
    ef_root: Path,
    assets_root: Path,
    table_vfs: EndfieldVfsBlock,
    json_vfs: EndfieldVfsBlock,
    string_pool: list[str],
    pretty: bool,
    existing_i18n_lang: str,
    existing_i18n: dict[int, str],
) -> tuple[int, dict[str, Any]]:
    """Extract all 21 offline VFS core files into <assets-root>/tables/ and <assets-root>/configs/."""
    tables_dir = assets_root / "tables"
    configs_dir = assets_root / "configs"
    tables_dir.mkdir(parents=True, exist_ok=True)
    configs_dir.mkdir(parents=True, exist_ok=True)

    # Load EN I18n for core tables (fallback to CN) so English fields match server/assets/tables/.
    core_i18n: dict[int, str]
    core_i18n_lang = "EN"
    if existing_i18n_lang == "EN" and existing_i18n:
        core_i18n = existing_i18n
    else:
        core_i18n = load_i18n_map(table_vfs, "EN")
        if not core_i18n:
            core_i18n_lang = "CN"
            core_i18n = existing_i18n if (existing_i18n_lang == "CN" and existing_i18n) else load_i18n_map(table_vfs, "CN")
    print(f"[extract] Core tables using I18nTextTable_{core_i18n_lang} ({len(core_i18n):,} strings)")

    cache: dict[str, Any] = {}
    core_count = 0

    # 1. 15 core SparkBuffer tables -> <assets-root>/tables/<Name>.json
    for table_name in CORE_TABLES:
        vfs_path = f"Data/TableCfg/{table_name}.bytes"
        if vfs_path not in table_vfs.entries:
            raise FileNotFoundError(f"Missing core table in Table VFS: {vfs_path}")
        raw = table_vfs.read_file(vfs_path, verify_md5=True)
        _, _, decoded = parse_sparkbuffer(
            raw, maps_as_kv=True, flatten_i18n=True, i18n_map=core_i18n
        )
        _write_and_verify_json(tables_dir / f"{table_name}.json", decoded, pretty=pretty)
        cache[f"tables/{table_name}.json"] = decoded
        core_count += 1

    # 2. ActivityConst.json -> <assets-root>/configs/ActivityConst.json (SparkBuffer root bean)
    ac_vfs_path = "Data/TableCfg/ActivityConst.bytes"
    if ac_vfs_path not in table_vfs.entries:
        raise FileNotFoundError(f"Missing core config in Table VFS: {ac_vfs_path}")
    _, _, activity_const = parse_sparkbuffer(
        table_vfs.read_file(ac_vfs_path, verify_md5=True),
        maps_as_kv=False,
        flatten_i18n=True,
        i18n_map=core_i18n,
    )
    _write_and_verify_json(configs_dir / "ActivityConst.json", activity_const, pretty=pretty)
    cache["configs/ActivityConst.json"] = activity_const
    core_count += 1

    # 3. Plain UTF-8 JSON core configs -> <assets-root>/configs/
    for vfs_path, out_name in CORE_JSON_CONFIGS:
        if vfs_path not in json_vfs.entries:
            raise FileNotFoundError(f"Missing core config in JsonData VFS: {vfs_path}")
        doc = json.loads(json_vfs.read_file(vfs_path, verify_md5=True).decode("utf-8-sig"))
        _write_and_verify_json(configs_dir / out_name, doc, pretty=pretty)
        cache[f"configs/{out_name}"] = doc
        core_count += 1

    # 4. TeleportValidationDataTable.json (plain + 4 MemoryPack merged)
    teleport_doc = extract_teleport_validation_table(json_vfs, string_pool)
    _write_and_verify_json(configs_dir / "TeleportValidationDataTable.json", teleport_doc, pretty=pretty)
    cache["configs/TeleportValidationDataTable.json"] = teleport_doc
    core_count += 1

    # 5. LevelConfigTable.json (all MemoryPack Data/Json/LevelConfig/*.json aggregated)
    level_cfg_doc = extract_level_config_table(json_vfs, string_pool)
    _write_and_verify_json(configs_dir / "LevelConfigTable.json", level_cfg_doc, pretty=pretty)
    cache["configs/LevelConfigTable.json"] = level_cfg_doc
    core_count += 1

    # 6. Preserve static server configs & validate CommonSkillConfig.json skillIds
    _ensure_static_server_configs(ef_root, configs_dir)
    str_id_num_data = cache.get("tables/StrIdNumTable.json")
    if isinstance(str_id_num_data, list):
        _validate_common_skill_config(configs_dir, str_id_num_data)

    print(
        f"[extract] Extracted {core_count} core files to {tables_dir} & {configs_dir} "
        f"(levels={len(level_cfg_doc)}, teleports={len(teleport_doc['teleportValidationDatas'])}, "
        f"worldEntities={len(cache['configs/WorldEntityRegistry.json'].get('worldEntityBriefInfos') or {})}, "
        f"mapMarks={sum(len(v) for v in (cache['configs/MapMarkDataTable.json'] or {}).values())})"
    )
    return core_count, cache


# ---------------------------------------------------------------------------
# Version Snapshot & Diff (--write-snapshot, --diff-snapshot, --diff-md)
# ---------------------------------------------------------------------------

def _load_cached_or_disk(cache: dict[str, Any], key: str, path: Path) -> Any:
    if key in cache:
        return cache[key]
    if path.is_file():
        return json.loads(path.read_text(encoding="utf-8-sig"))
    return None


def _extract_keys_sorted(doc: Any) -> list[str]:
    if isinstance(doc, list):
        keys = [str(e["Key"]) for e in doc if isinstance(e, dict) and "Key" in e]
        return sorted(set(keys))
    if isinstance(doc, dict):
        return sorted(str(k) for k in doc.keys())
    return []


def build_snapshot(
    assets_root: Path,
    out_dir: Path,
    table_vfs: EndfieldVfsBlock,
    json_vfs: EndfieldVfsBlock | None,
    cache: dict[str, Any],
) -> dict[str, Any]:
    """Build a compact, deterministic JSON snapshot summarizing key gameplay domains."""
    tables_dir = assets_root / "tables"
    configs_dir = assets_root / "configs"

    def tbl(name: str) -> Any:
        return _load_cached_or_disk(cache, f"tables/{name}", tables_dir / name)

    def cfg(name: str) -> Any:
        return _load_cached_or_disk(cache, f"configs/{name}", configs_dir / name)

    def ext(name: str) -> Any:
        return _load_cached_or_disk(cache, f"extracted/{name}", out_dir / name)

    characters = _extract_keys_sorted(tbl("CharacterTable.json"))
    weapons = _extract_keys_sorted(tbl("WeaponBasicTable.json"))
    gacha_char_pools = _extract_keys_sorted(tbl("GachaCharPoolTable.json"))
    gacha_weapon_pools = _extract_keys_sorted(tbl("GachaWeaponPoolTable.json"))
    levels = _extract_keys_sorted(cfg("LevelConfigTable.json"))

    tp_doc = cfg("TeleportValidationDataTable.json") or {}
    teleport_points = _extract_keys_sorted(tp_doc.get("teleportValidationDatas") or {})

    mm_doc = cfg("MapMarkDataTable.json") or {}
    map_marks_count = (
        sum(len(v) for v in mm_doc.values() if isinstance(v, list))
        if isinstance(mm_doc, dict)
        else 0
    )

    we_doc = cfg("WorldEntityRegistry.json") or {}
    we_infos = we_doc.get("worldEntityBriefInfos") if isinstance(we_doc, dict) else None
    world_entities_count = len(we_infos) if isinstance(we_infos, dict) else 0

    items = _extract_keys_sorted(ext("ItemTable.json"))
    shops = _extract_keys_sorted(ext("ShopTable.json"))
    shop_goods = _extract_keys_sorted(ext("ShopGoodsTable.json"))
    missions = _extract_keys_sorted(ext("MissionTable.json"))
    quests = _extract_keys_sorted(ext("QuestTable.json"))
    dungeons = _extract_keys_sorted(ext("DungeonTable.json"))
    enemies = _extract_keys_sorted(ext("EnemyTable.json"))
    rewards = _extract_keys_sorted(ext("RewardTable.json"))
    factory_buildings = _extract_keys_sorted(ext("FactoryBuildingTable.json"))
    fac_stt_nodes = _extract_keys_sorted(ext("FacSTTNodeTable.json"))
    fac_stt_layers = _extract_keys_sorted(ext("FacSTTLayerTable.json"))

    panels_doc = ext("FactoryChapterPanels.json") or {}
    factory_core_panel_levels = sorted(
        {
            str(lv["levelId"])
            for ch in (panels_doc.values() if isinstance(panels_doc, dict) else [])
            if isinstance(ch, dict)
            for lv in (ch.get("levels") or [])
            if isinstance(lv, dict) and lv.get("panels") and lv.get("levelId")
        }
    )

    dg_doc = ext("DoodadGroupTable.json") or {}
    doodad_groups_count = (
        sum(len(v) for v in dg_doc.values() if isinstance(v, list))
        if isinstance(dg_doc, dict)
        else 0
    )

    mr_doc = ext("MapRegionTable.json") or {}
    mist_region_ids = sorted(
        {
            int(reg["mapRegionId"])
            for regs in (mr_doc.values() if isinstance(mr_doc, dict) else [])
            if isinstance(regs, list)
            for reg in regs
            if isinstance(reg, dict) and reg.get("isMist") and "mapRegionId" in reg
        }
    )

    settlements = _extract_keys_sorted(ext("SettlementBasicDataTable.json"))
    domain_depots = _extract_keys_sorted(ext("DomainDepotTable.json"))
    kite_stations = _extract_keys_sorted(ext("KiteStationLevelTable.json"))
    recycle_bins = _extract_keys_sorted(ext("RecycleBinTable.json"))
    scene_areas = _extract_keys_sorted(ext("SceneAreaTable.json"))

    ids_section: dict[str, list[Any]] = {
        "characters": characters,
        "weapons": weapons,
        "gachaCharPools": gacha_char_pools,
        "gachaWeaponPools": gacha_weapon_pools,
        "levels": levels,
        "teleportPoints": teleport_points,
        "items": items,
        "shops": shops,
        "shopGoods": shop_goods,
        "missions": missions,
        "quests": quests,
        "dungeons": dungeons,
        "enemies": enemies,
        "rewards": rewards,
        "factoryBuildings": factory_buildings,
        "facSttNodes": fac_stt_nodes,
        "facSttLayers": fac_stt_layers,
        "factoryCorePanelLevels": factory_core_panel_levels,
        "mistRegionIds": mist_region_ids,
        "settlements": settlements,
        "domainDepots": domain_depots,
        "kiteStations": kite_stations,
        "recycleBins": recycle_bins,
        "sceneAreas": scene_areas,
    }

    counts_section: dict[str, int] = {
        "characters": len(characters),
        "weapons": len(weapons),
        "gachaCharPools": len(gacha_char_pools),
        "gachaWeaponPools": len(gacha_weapon_pools),
        "levels": len(levels),
        "teleportPoints": len(teleport_points),
        "mapMarksCount": map_marks_count,
        "worldEntitiesCount": world_entities_count,
        "items": len(items),
        "shops": len(shops),
        "shopGoods": len(shop_goods),
        "missions": len(missions),
        "quests": len(quests),
        "dungeons": len(dungeons),
        "enemies": len(enemies),
        "rewards": len(rewards),
        "factoryBuildings": len(factory_buildings),
        "facSttNodes": len(fac_stt_nodes),
        "facSttLayers": len(fac_stt_layers),
        "factoryCorePanelLevels": len(factory_core_panel_levels),
        "doodadGroupsCount": doodad_groups_count,
        "mistRegionIds": len(mist_region_ids),
        "settlements": len(settlements),
        "domainDepots": len(domain_depots),
        "kiteStations": len(kite_stations),
        "recycleBins": len(recycle_bins),
        "sceneAreas": len(scene_areas),
    }

    vfs_meta: dict[str, Any] = {
        "tableCatalogSource": table_vfs.catalog_source,
        "tableCatalogVersion": table_vfs.catalog_version,
        "tableCodeVersion": table_vfs.code_version,
    }
    if json_vfs is not None:
        vfs_meta["jsonDataCatalogSource"] = json_vfs.catalog_source
        vfs_meta["jsonDataCatalogVersion"] = json_vfs.catalog_version
        vfs_meta["jsonDataCodeVersion"] = json_vfs.code_version

    return {
        "schemaVersion": 1,
        "vfs": vfs_meta,
        "counts": counts_section,
        "ids": ids_section,
    }


def compute_snapshot_diff(
    old_snap: dict[str, Any],
    new_snap: dict[str, Any],
) -> dict[str, Any]:
    """Compute added/removed IDs and count deltas across all snapshot domains."""
    old_counts = old_snap.get("counts") or {}
    new_counts = new_snap.get("counts") or {}
    old_ids_map = old_snap.get("ids") or {}
    new_ids_map = new_snap.get("ids") or {}

    ordered_names = [name for name, _ in SNAPSHOT_DOMAINS]
    for extra in sorted((set(old_counts) | set(new_counts)) - set(ordered_names)):
        ordered_names.append(extra)

    domains: list[dict[str, Any]] = []
    for name in ordered_names:
        has_ids = name in old_ids_map or name in new_ids_map
        old_val = int(old_counts.get(name, 0))
        new_val = int(new_counts.get(name, 0))
        delta = new_val - old_val
        added: list[Any] = []
        removed: list[Any] = []
        if has_ids:
            o_list = old_ids_map.get(name) or []
            n_list = new_ids_map.get(name) or []
            o_set = set(o_list)
            n_set = set(n_list)
            try:
                added = sorted(n_set - o_set)
                removed = sorted(o_set - n_set)
            except TypeError:
                added = sorted(n_set - o_set, key=str)
                removed = sorted(o_set - n_set, key=str)
        domains.append(
            {
                "name": name,
                "hasIds": has_ids,
                "oldCount": old_val,
                "newCount": new_val,
                "delta": delta,
                "added": added,
                "removed": removed,
                "changed": (delta != 0) or bool(added) or bool(removed),
            }
        )

    return {
        "oldVfs": old_snap.get("vfs") or {},
        "newVfs": new_snap.get("vfs") or {},
        "domains": domains,
    }


def format_diff_console(diff: dict[str, Any]) -> str:
    old_vfs = diff["oldVfs"]
    new_vfs = diff["newVfs"]
    lines = [
        "[diff] Snapshot comparison:",
        f"  Table VFS:    {old_vfs.get('tableCatalogVersion', '?')} -> {new_vfs.get('tableCatalogVersion', '?')}",
        f"  JsonData VFS: {old_vfs.get('jsonDataCatalogVersion', '?')} -> {new_vfs.get('jsonDataCatalogVersion', '?')}",
    ]
    changed = [d for d in diff["domains"] if d["changed"]]
    if not changed:
        lines.append(f"  No changes across all {len(diff['domains'])} tracked domains.")
        return "\n".join(lines)

    lines.append(f"  Changed domains: {len(changed)} / {len(diff['domains'])}")
    for d in changed:
        sign = "+" if d["delta"] > 0 else ""
        detail = f"{d['oldCount']} -> {d['newCount']} ({sign}{d['delta']})"
        if d["hasIds"]:
            detail += f" [+{len(d['added'])} / -{len(d['removed'])}]"
        lines.append(f"  - {d['name']}: {detail}")
        if d["added"]:
            sample = ", ".join(str(x) for x in d["added"][:8])
            more = f" ... (+{len(d['added']) - 8} more)" if len(d["added"]) > 8 else ""
            lines.append(f"      added:   {sample}{more}")
        if d["removed"]:
            sample = ", ".join(str(x) for x in d["removed"][:8])
            more = f" ... (+{len(d['removed']) - 8} more)" if len(d["removed"]) > 8 else ""
            lines.append(f"      removed: {sample}{more}")
    return "\n".join(lines)


def format_diff_markdown(diff: dict[str, Any], max_ids_per_list: int = 200) -> str:
    old_vfs = diff["oldVfs"]
    new_vfs = diff["newVfs"]
    changed = [d for d in diff["domains"] if d["changed"]]

    lines: list[str] = [
        "# Endfield Table & Config Snapshot Diff",
        "",
        "## VFS Catalog Versions",
        "",
        "| VFS Block | Old Version | New Version |",
        "| --- | ---: | ---: |",
        f"| Table (`42A8FCA6`) | `{old_vfs.get('tableCatalogVersion', 'n/a')}` ({old_vfs.get('tableCatalogSource', '?')}) | `{new_vfs.get('tableCatalogVersion', 'n/a')}` ({new_vfs.get('tableCatalogSource', '?')}) |",
        f"| JsonData (`775A31D1`) | `{old_vfs.get('jsonDataCatalogVersion', 'n/a')}` ({old_vfs.get('jsonDataCatalogSource', '?')}) | `{new_vfs.get('jsonDataCatalogVersion', 'n/a')}` ({new_vfs.get('jsonDataCatalogSource', '?')}) |",
        "",
        f"## Domain Summary ({len(changed)} changed / {len(diff['domains'])} total)",
        "",
        "| Domain | Old | New | Delta | Added | Removed |",
        "| --- | ---: | ---: | ---: | ---: | ---: |",
    ]

    for d in diff["domains"]:
        delta_str = f"+{d['delta']}" if d["delta"] > 0 else str(d["delta"])
        added_str = f"+{len(d['added'])}" if d["hasIds"] else "-"
        removed_str = f"-{len(d['removed'])}" if d["hasIds"] else "-"
        name_fmt = f"**{d['name']}**" if d["changed"] else d["name"]
        lines.append(
            f"| {name_fmt} | {d['oldCount']} | {d['newCount']} | {delta_str} | {added_str} | {removed_str} |"
        )

    id_changes = [d for d in changed if d["hasIds"] and (d["added"] or d["removed"])]
    if id_changes:
        lines.extend(["", "## Detailed ID Changes", ""])
        for d in id_changes:
            lines.append(f"### `{d['name']}` ({d['oldCount']} -> {d['newCount']})")
            lines.append("")
            if d["added"]:
                shown = d["added"][:max_ids_per_list]
                lines.append(f"**Added ({len(d['added'])}):**")
                lines.append("")
                lines.append(", ".join(f"`{x}`" for x in shown))
                if len(d["added"]) > max_ids_per_list:
                    lines.append(f"*(... and {len(d['added']) - max_ids_per_list} more)*")
                lines.append("")
            if d["removed"]:
                shown = d["removed"][:max_ids_per_list]
                lines.append(f"**Removed ({len(d['removed'])}):**")
                lines.append("")
                lines.append(", ".join(f"`{x}`" for x in shown))
                if len(d["removed"]) > max_ids_per_list:
                    lines.append(f"*(... and {len(d['removed']) - max_ids_per_list} more)*")
                lines.append("")

    return "\n".join(lines).rstrip() + "\n"


# ---------------------------------------------------------------------------
# Main CLI
# ---------------------------------------------------------------------------

def _assert_safe_client_dir(client_dir: Path) -> Path:
    resolved = client_dir.resolve()
    data_root = resolved / "Endfield_Data"
    if not data_root.is_dir():
        raise FileNotFoundError(f"Endfield_Data directory not found under {resolved}")
    return data_root


def _write_and_verify_json(dst: Path, payload: Any, pretty: bool) -> int:
    dst.parent.mkdir(parents=True, exist_ok=True)
    text = (
        json.dumps(payload, ensure_ascii=False, indent=2, sort_keys=True)
        if pretty
        else json.dumps(payload, ensure_ascii=False, separators=(",", ":"), sort_keys=True)
    )
    dst.write_text(text + "\n", encoding="utf-8")
    # Re-parse to guarantee valid UTF-8 JSON and non-empty records.
    reloaded = json.loads(dst.read_text(encoding="utf-8"))
    count = len(reloaded) if isinstance(reloaded, (dict, list)) else 1
    if count <= 0:
        dst.unlink(missing_ok=True)
        raise ValueError(f"Empty payload written for {dst.name}")
    return count


def main() -> int:
    ef_root = Path(__file__).resolve().parent.parent
    parser = argparse.ArgumentParser(
        description="Extract 1.7.2 Endfield game tables offline into ef-server/assets/."
    )
    parser.add_argument(
        "--client-dir",
        type=Path,
        default=Path(r"D:\ArknightsEndifieldClient_1.7.2"),
        help="Isolated 1.7.2 client root (read-only)",
    )
    parser.add_argument(
        "--assets-root",
        type=Path,
        default=ef_root / "assets",
        help="Root assets directory (default: ef-server/assets)",
    )
    parser.add_argument(
        "--out-dir",
        type=Path,
        default=None,
        help="Output directory for extended extracted JSON files (default: <assets-root>/extracted)",
    )
    parser.add_argument(
        "--existing-tables-dir",
        type=Path,
        default=None,
        help="Skip tables already present here unless --include-existing is set (default: <assets-root>/tables)",
    )
    parser.add_argument(
        "--include-core",
        action="store_true",
        help="Also extract all 21 offline VFS core tables/configs into <assets-root>/tables/ & configs/",
    )
    parser.add_argument(
        "--include-existing",
        action="store_true",
        help="Also extract tables that already exist in --existing-tables-dir",
    )
    parser.add_argument(
        "--all",
        action="store_true",
        help="Extract all non-empty SparkBuffer TableCfg tables (except I18nTextTable_*)",
    )
    parser.add_argument(
        "--tables",
        type=str,
        default="",
        help="Comma-separated list of specific TableCfg table names to extract",
    )
    parser.add_argument(
        "--lang",
        type=str,
        default="CN",
        choices=("CN", "EN", "none"),
        help="Resolve I18nText {id, text} strings using I18nTextTable_<LANG> (default: CN)",
    )
    parser.add_argument(
        "--compact",
        action="store_true",
        help="Write minified JSON instead of 2-space indented JSON",
    )
    parser.add_argument(
        "--no-missions",
        action="store_true",
        help="Skip extracting MissionTable.json and QuestTable.json from JsonData",
    )
    parser.add_argument(
        "--only-bus-structures",
        action="store_true",
        help="Extract only FactoryBusStructureTable.json from JsonData LevelData sub-factory files",
    )
    parser.add_argument(
        "--only-interactive-fac-wrappers",
        action="store_true",
        help="Extract only InteractiveFacWrapperTable.json from TableCfg + JsonData InteractiveData",
    )
    parser.add_argument(
        "--write-snapshot",
        type=Path,
        default=None,
        help="Write deterministic version snapshot JSON summarizing counts and sorted IDs",
    )
    parser.add_argument(
        "--diff-snapshot",
        type=Path,
        default=None,
        help="Compare current snapshot against an older snapshot JSON and report deltas",
    )
    parser.add_argument(
        "--diff-md",
        type=Path,
        default=None,
        help="Write Markdown diff report (requires --diff-snapshot)",
    )
    args = parser.parse_args()

    assets_root = args.assets_root.resolve()
    out_dir = args.out_dir.resolve() if args.out_dir is not None else (assets_root / "extracted")
    existing_tables_dir = (
        args.existing_tables_dir.resolve()
        if args.existing_tables_dir is not None
        else (assets_root / "tables")
    )

    t0 = time.perf_counter()
    data_root = _assert_safe_client_dir(args.client_dir)

    table_vfs = EndfieldVfsBlock(data_root, VFS_BLOCK_TABLE)
    print(
        f"[extract] Loaded Table VFS ({table_vfs.catalog_source}, ver={table_vfs.catalog_version}, "
        f"code_ver={table_vfs.code_version}, {len(table_vfs.entries)} files)"
    )

    i18n: dict[int, str] = {}
    if args.lang != "none":
        i18n = load_i18n_map(table_vfs, args.lang)
        print(f"[extract] Loaded I18nTextTable_{args.lang} ({len(i18n):,} localized strings)")

    pretty = not args.compact
    json_vfs: EndfieldVfsBlock | None = None
    string_pool: list[str] | None = None
    snapshot_cache: dict[str, Any] = {}
    core_extracted = 0

    need_json_vfs = (
        args.include_core
        or args.only_bus_structures
        or args.only_interactive_fac_wrappers
        or (not args.tables)
    )
    if need_json_vfs:
        json_vfs = EndfieldVfsBlock(data_root, VFS_BLOCK_JSONDATA)
        print(
            f"[extract] Loaded JsonData VFS ({json_vfs.catalog_source}, ver={json_vfs.catalog_version}, "
            f"{len(json_vfs.entries)} files)"
        )

    if args.include_core:
        assert json_vfs is not None
        string_pool = load_string_pool(json_vfs)
        core_extracted, core_cache = extract_core_assets(
            ef_root=ef_root,
            assets_root=assets_root,
            table_vfs=table_vfs,
            json_vfs=json_vfs,
            string_pool=string_pool,
            pretty=pretty,
            existing_i18n_lang=args.lang,
            existing_i18n=i18n,
        )
        snapshot_cache.update(core_cache)

    existing_names: set[str] = set()
    if not args.include_existing and existing_tables_dir.is_dir():
        existing_names = {p.stem for p in existing_tables_dir.glob("*.json")}

    if args.only_bus_structures or args.only_interactive_fac_wrappers:
        selected = []
    elif args.tables:
        selected = [t.strip() for t in args.tables.split(",") if t.strip()]
    elif args.all:
        selected = sorted(
            Path(p).stem
            for p in table_vfs.entries
            if p.startswith("Data/TableCfg/")
            and p.endswith(".bytes")
            and not Path(p).stem.startswith("I18nTextTable_")
        )
    else:
        selected = list(CURATED_TABLES)

    extracted = 0
    skipped_existing = 0
    skipped_empty = 0
    missing: list[str] = []

    out_dir.mkdir(parents=True, exist_ok=True)

    for table_name in selected:
        if table_name in existing_names:
            skipped_existing += 1
            continue
        vfs_path = f"Data/TableCfg/{table_name}.bytes"
        if vfs_path not in table_vfs.entries:
            missing.append(table_name)
            continue

        raw = table_vfs.read_file(vfs_path, verify_md5=True)
        _, _, decoded = parse_sparkbuffer(raw)
        if isinstance(decoded, (dict, list)) and len(decoded) == 0:
            skipped_empty += 1
            continue

        if i18n:
            hydrate_i18n(decoded, i18n)

        dst = out_dir / f"{table_name}.json"
        _write_and_verify_json(dst, decoded, pretty=pretty)
        snapshot_cache[f"extracted/{table_name}.json"] = decoded
        extracted += 1

    if args.only_bus_structures:
        assert json_vfs is not None
        map_id_doc = json.loads(
            json_vfs.read_file("Data/Json/GameplayConfig/MapIdTable.json", verify_md5=True).decode("utf-8-sig")
        )
        level_basic_doc = json.loads(
            json_vfs.read_file("Data/Json/GameplayConfig/LevelBasicInfoTable.json", verify_md5=True).decode("utf-8-sig")
        )
        if string_pool is None:
            string_pool = load_string_pool(json_vfs)
        bus_structures = extract_factory_bus_structures(
            json_vfs, table_vfs, map_id_doc, level_basic_doc, string_pool=string_pool
        )
        bus_cnt = _write_and_verify_json(
            out_dir / "FactoryBusStructureTable.json", bus_structures, pretty=pretty
        )
        snapshot_cache["extracted/FactoryBusStructureTable.json"] = bus_structures
        extracted += 1
        print(f"[extract] Decoded FactoryBusStructureTable.json ({bus_cnt} preset bus structures)")
    elif args.only_interactive_fac_wrappers:
        assert json_vfs is not None
        if string_pool is None:
            string_pool = load_string_pool(json_vfs)
        fac_wrappers = extract_interactive_fac_wrappers(
            table_vfs, json_vfs, string_pool=string_pool
        )
        wrap_cnt = _write_and_verify_json(
            out_dir / "InteractiveFacWrapperTable.json", fac_wrappers, pretty=pretty
        )
        snapshot_cache["extracted/InteractiveFacWrapperTable.json"] = fac_wrappers
        extracted += 1
        print(f"[extract] Decoded InteractiveFacWrapperTable.json ({wrap_cnt} factory wrapper buildings)")
    elif not args.tables:
        assert json_vfs is not None
        if not args.no_missions:
            missions, quests = extract_missions_and_quests(json_vfs)
            m_cnt = _write_and_verify_json(out_dir / "MissionTable.json", missions, pretty=pretty)
            q_cnt = _write_and_verify_json(out_dir / "QuestTable.json", quests, pretty=pretty)
            snapshot_cache["extracted/MissionTable.json"] = missions
            snapshot_cache["extracted/QuestTable.json"] = quests
            extracted += 2
            print(f"[extract] Aggregated MissionTable.json ({m_cnt} missions) and QuestTable.json ({q_cnt} quests)")

        loaded_json_tables: dict[str, Any] = {}
        for vfs_path, out_name in CURATED_JSON_TABLES:
            stem = Path(out_name).stem
            if stem in existing_names:
                skipped_existing += 1
                continue
            if vfs_path not in json_vfs.entries:
                missing.append(stem)
                continue
            raw_json = json_vfs.read_file(vfs_path, verify_md5=True)
            doc = json.loads(raw_json.decode("utf-8-sig"))
            loaded_json_tables[out_name] = doc
            cnt = _write_and_verify_json(out_dir / out_name, doc, pretty=pretty)
            snapshot_cache[f"extracted/{out_name}"] = doc
            extracted += 1
            print(f"[extract] Extracted JsonData {out_name} ({cnt} top-level entries)")

        if "FactoryChapterPanels" not in existing_names:
            map_id_doc = loaded_json_tables.get("MapIdTable.json")
            if map_id_doc is None:
                map_id_doc = json.loads(
                    json_vfs.read_file("Data/Json/GameplayConfig/MapIdTable.json", verify_md5=True).decode("utf-8-sig")
                )
            level_basic_doc = loaded_json_tables.get("LevelBasicInfoTable.json")
            if level_basic_doc is None:
                level_basic_doc = json.loads(
                    json_vfs.read_file("Data/Json/GameplayConfig/LevelBasicInfoTable.json", verify_md5=True).decode("utf-8-sig")
                )
            if string_pool is None:
                string_pool = load_string_pool(json_vfs)
            chapter_panels = extract_factory_chapter_panels(
                json_vfs, table_vfs, map_id_doc, level_basic_doc, string_pool=string_pool
            )
            _write_and_verify_json(out_dir / "FactoryChapterPanels.json", chapter_panels, pretty=pretty)
            snapshot_cache["extracted/FactoryChapterPanels.json"] = chapter_panels
            extracted += 1
            core_cnt = sum(
                1 for ch in chapter_panels.values() for lv in ch["levels"] if lv["panels"]
            )
            soil_cnt = sum(
                1 for ch in chapter_panels.values() for lv in ch["levels"] if lv["soilPanels"]
            )
            mine_total = sum(
                len(lv.get("mines") or []) for ch in chapter_panels.values() for lv in ch["levels"]
            )
            total_lv = sum(len(ch["levels"]) for ch in chapter_panels.values())
            print(
                f"[extract] Decoded FactoryChapterPanels.json "
                f"({len(chapter_panels)} chapters, {total_lv} levels, {core_cnt} core-zone maps, {soil_cnt} soil maps, {mine_total} mines)"
            )

        if "FactoryBusStructureTable" not in existing_names:
            map_id_doc = loaded_json_tables.get("MapIdTable.json")
            if map_id_doc is None:
                map_id_doc = json.loads(
                    json_vfs.read_file("Data/Json/GameplayConfig/MapIdTable.json", verify_md5=True).decode("utf-8-sig")
                )
            level_basic_doc = loaded_json_tables.get("LevelBasicInfoTable.json")
            if level_basic_doc is None:
                level_basic_doc = json.loads(
                    json_vfs.read_file("Data/Json/GameplayConfig/LevelBasicInfoTable.json", verify_md5=True).decode("utf-8-sig")
                )
            if string_pool is None:
                string_pool = load_string_pool(json_vfs)
            bus_structures = extract_factory_bus_structures(
                json_vfs, table_vfs, map_id_doc, level_basic_doc, string_pool=string_pool
            )
            bus_cnt = _write_and_verify_json(
                out_dir / "FactoryBusStructureTable.json", bus_structures, pretty=pretty
            )
            snapshot_cache["extracted/FactoryBusStructureTable.json"] = bus_structures
            extracted += 1
            print(f"[extract] Decoded FactoryBusStructureTable.json ({bus_cnt} preset bus structures)")

        if "InteractiveFacWrapperTable" not in existing_names:
            if string_pool is None:
                string_pool = load_string_pool(json_vfs)
            fac_wrappers = extract_interactive_fac_wrappers(
                table_vfs, json_vfs, string_pool=string_pool
            )
            wrap_cnt = _write_and_verify_json(
                out_dir / "InteractiveFacWrapperTable.json", fac_wrappers, pretty=pretty
            )
            snapshot_cache["extracted/InteractiveFacWrapperTable.json"] = fac_wrappers
            extracted += 1
            print(f"[extract] Decoded InteractiveFacWrapperTable.json ({wrap_cnt} factory wrapper buildings)")

    if args.write_snapshot or args.diff_snapshot or args.diff_md:
        snapshot = build_snapshot(
            assets_root=assets_root,
            out_dir=out_dir,
            table_vfs=table_vfs,
            json_vfs=json_vfs,
            cache=snapshot_cache,
        )
        if args.write_snapshot is not None:
            _write_and_verify_json(args.write_snapshot, snapshot, pretty=pretty)
            print(f"[snapshot] Wrote deterministic snapshot to {args.write_snapshot}")
        if args.diff_snapshot is not None:
            old_snap = json.loads(args.diff_snapshot.read_text(encoding="utf-8-sig"))
            diff = compute_snapshot_diff(old_snap, snapshot)
            print(format_diff_console(diff))
            if args.diff_md is not None:
                args.diff_md.parent.mkdir(parents=True, exist_ok=True)
                args.diff_md.write_text(format_diff_markdown(diff), encoding="utf-8")
                print(f"[diff] Wrote Markdown diff report to {args.diff_md}")
        elif args.diff_md is not None:
            print("[diff] WARNING: --diff-md ignored because --diff-snapshot was not provided", file=sys.stderr)

    elapsed = time.perf_counter() - t0
    core_msg = f" + {core_extracted} core files" if args.include_core else ""
    print(
        f"[extract] Done in {elapsed:.2f}s: {extracted} extracted to {out_dir}{core_msg} "
        f"(skipped_existing={skipped_existing}, skipped_empty={skipped_empty}, missing={len(missing)})"
    )
    if missing:
        print(f"[extract] WARNING: missing tables: {', '.join(missing)}", file=sys.stderr)
        return 1
    return 0


if __name__ == "__main__":
    raise SystemExit(main())
