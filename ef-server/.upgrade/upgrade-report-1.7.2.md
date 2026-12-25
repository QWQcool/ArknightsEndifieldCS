# Endfield Version Upgrade Report - `1.7.2`

| Field | Value |
| :--- | :--- |
| **Overall Status** | **PASS** |
| **Target Client Version** | `1.7.2` |
| **Resource Version** | `initial_12641590-7_main_12641590-7` |
| **Region / AppId** | `CN` / `3` |
| **Client Dir** | `D:\ArknightsEndifieldClient_1.7.2` |
| **Baseline Compared** | `1.7.2` (`D:\ArknightsEndifieldCS\ef-server\.upgrade\snapshots\1.7.2`) |
| **Snapshot Archived** | `D:\ArknightsEndifieldCS\ef-server\.upgrade\snapshots\1.7.2` |
| **EmitProto Mode** | `Disabled` |
| **Generated At** | `2026-12-25 15:18:47 +08:00` |

## 1. Client Inspection & LR/C Compatibility Preflight

- **Overall**: `PASS` (Fatal: `0`, Warnings: `0`, Elapsed: `0.25s`)
- **Client Dir**: `D:\ArknightsEndifieldClient_1.7.2`
- **LR/C DLL**: `D:\ArknightsEndifieldCS\client\zig-out\bin\gfsdk.dll`

### Extracted Client Metadata

| Field | Value |
| :--- | :--- |
| `clientVersion` | `1.7.2` |
| `bundleVersion` (PlayerSettings) | `1.7.2` (cross-check: `MATCH`) |
| `gameVersion` | `1.7` |
| `unityVersion` | `2021.3.34f5` |
| `devVersion` | `1.7.2-11793826-1-Release_v1d7` |
| `branch` | `Release_v1d7` (`1.7`) |
| `lastCL` / `lastEngineCL` | `11793826` / `` |
| `region` / `appId` | `CN` / `3` (`game-config.hypergryph.com`) |
| `initialResVersion` | `12641590-7` (Persistent/index_initial.json) |
| `mainResVersion` | `12641590-7` (Persistent/index_main.json) |
| `resVersion` | `initial_12641590-7_main_12641590-7` |
| `game_files` MD5 | `accfe4e3b6af7344fc43b799fe2640bf` |

### Compatibility Preflight Checks

| # | Check | Status | Time | Summary |
| :-: | :--- | :-: | --: | :--- |
| 1 | SDK PE Export Parity | **PASS** | 1.2ms | official 24/24, u8 IAT 21/21, CN(HgSdkLogOutAndRemove+beyond.hycdn.cn) OK |
| 2 | OneChannelLC.dll Ordinal Hook | **PASS** | 0.2ms | ordinals #1/#2 present (3 total), steal_length=14B >= 12B (4 insns) |
| 3 | GameAssembly.dll il2cpp_* Exports | **PASS** | 0.6ms | 34/34 required il2cpp_* exports present (417 total) |
| 4 | IL2CPP global-metadata.dat Hooks | **PASS** | 9.0ms | critical 6/6, optional 7/7 (v29, td_stride=92B) |
| 5 | VFS ChaCha20 BLC Probe | **PASS** | 214.4ms | 4/4 BLCs decrypted & parsed [S:Table(v5,799f,full+crc32), S:JsonData(v5,43205f,prefix-64KiB), P:Table(v5,799f,full+crc32), P:JsonData(v5,43273f,prefix-64KiB)] |

## 2. Game Tables & Configs Diff (Core 21 + Extended 133)

### VFS Catalog Versions

| VFS Block | Old Version | New Version |
| --- | ---: | ---: |
| Table (`42A8FCA6`) | `29645590` (Persistent) | `29645590` (Persistent) |
| JsonData (`775A31D1`) | `29645590` (Persistent) | `29645590` (Persistent) |

### Domain Summary (0 changed / 27 total)

| Domain | Old | New | Delta | Added | Removed |
| --- | ---: | ---: | ---: | ---: | ---: |
| characters | 38 | 38 | 0 | +0 | -0 |
| weapons | 88 | 88 | 0 | +0 | -0 |
| gachaCharPools | 21 | 21 | 0 | +0 | -0 |
| gachaWeaponPools | 25 | 25 | 0 | +0 | -0 |
| levels | 261 | 261 | 0 | +0 | -0 |
| teleportPoints | 1138 | 1138 | 0 | +0 | -0 |
| mapMarksCount | 2686 | 2686 | 0 | - | - |
| worldEntitiesCount | 22610 | 22610 | 0 | - | - |
| items | 3334 | 3334 | 0 | +0 | -0 |
| shops | 37 | 37 | 0 | +0 | -0 |
| shopGoods | 1133 | 1133 | 0 | +0 | -0 |
| missions | 591 | 591 | 0 | +0 | -0 |
| quests | 5314 | 5314 | 0 | +0 | -0 |
| dungeons | 481 | 481 | 0 | +0 | -0 |
| enemies | 440 | 440 | 0 | +0 | -0 |
| rewards | 8692 | 8692 | 0 | +0 | -0 |
| factoryBuildings | 136 | 136 | 0 | +0 | -0 |
| facSttNodes | 91 | 91 | 0 | +0 | -0 |
| facSttLayers | 6 | 6 | 0 | +0 | -0 |
| factoryCorePanelLevels | 9 | 9 | 0 | +0 | -0 |
| doodadGroupsCount | 358 | 358 | 0 | - | - |
| mistRegionIds | 197 | 197 | 0 | +0 | -0 |
| settlements | 6 | 6 | 0 | +0 | -0 |
| domainDepots | 5 | 5 | 0 | +0 | -0 |
| kiteStations | 2 | 2 | 0 | +0 | -0 |
| recycleBins | 16 | 16 | 0 | +0 | -0 |
| sceneAreas | 79 | 79 | 0 | +0 | -0 |

## 3. IL2CPP Protobuf & Gameplay Enum Diff

### Extraction Summary

| Metric | Value |
| :--- | :--- |
| Metadata Version | `29` (stride `92B`, `62019` total types) |
| GameAssembly.dll Generic Resolution | `enabled (100%)` |
| Protobuf Messages | `2277` (`6510` fields) |
| Protobuf Enums | `146` |
| Obfuscation Aliases Applied | `MSG_A1 -> CS_LOGIN, MSG_B1 -> SC_LOGIN` |
| Elapsed | `0.283s` |

#### Critical Protocol & Gameplay Enums

| Enum | Values |
| :--- | ---: |
| `Proto.CSMessageID` | `620` |
| `Proto.SCMessageID` | `797` |
| `Proto.CODE` | `874` |
| `Beyond.GEnums.UnlockSystemType` | `116` |
| `Beyond.GEnums.BitsetType` | `109` |
| `Beyond.GEnums.FCNodeType` | `57` |
| `Beyond.GEnums.FCComponentType` | `56` |
| `Beyond.GEnums.FCComponentPos` | `94` |
| `Beyond.GEnums.FacBuildingType` | `48` |
| `Beyond.Gameplay.TechState` | `2` |
| `Beyond.GEnums.MissionState` | `6` |
| `Beyond.GEnums.MissionType` | `12` |

### Diff vs .proto

Baseline: `D:\ArknightsEndifieldCS\ef-server\proto\endfield.proto` (`strict_names=False`)

| Category | Added | Removed | Modified | Details |
| :--- | ---: | ---: | ---: | :--- |
| Proto Messages | `0` | `0` | `0` | `tag_diffs=0`, `wire_type_diffs=0`, `oneof_diffs=0`, `renamed_fields=0` |
| Proto Enums | `0` | `0` | `0` | `+0 / -0 / renumbered=0` |

> Ignored cosmetic renames (same tag & wire type): `case/underscore=60`, `obfuscated_login_fields=31` (pass `--strict-names` to inspect).

### Diff vs Snapshot

Baseline: `D:\ArknightsEndifieldCS\ef-server\.upgrade\snapshots\1.7.2\il2cpp_snapshot.json` (`strict_names=False`)

| Category | Added | Removed | Modified | Details |
| :--- | ---: | ---: | ---: | :--- |
| Proto Messages | `0` | `0` | `0` | `tag_diffs=0`, `wire_type_diffs=0`, `oneof_diffs=0`, `renamed_fields=0` |
| Proto Enums | `0` | `0` | `0` | `+0 / -0 / renumbered=0` |
| Gameplay Enums | `0` | `0` | `0` | `+0 / -0 / renumbered=0` |

## 4. Actionable Checklist

- [x] All 5 LR/C & VFS compatibility checks passed and no breaking Protobuf or gameplay enum changes were detected.

## 5. Build & Gatekeeper Test Verification

| Step | Status |
| :--- | :--- |
| `dotnet build ef-server\ArknightsEndfield.sln -c Release` | SKIPPED (-SkipTests) |
| `dotnet test ef-server\ArknightsEndfield.sln -c Release --no-build` | SKIPPED (-SkipTests) |
