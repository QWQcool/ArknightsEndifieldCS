#!/usr/bin/env python3
"""Official Arknights: Endfield 1.7.2 Launcher Media Extractor.

Reads strictly read-only from an isolated Endfield 1.7.2 client directory
(default: D:\\ArknightsEndifieldClient_1.7.2) and extracts genuine official
assets into ef-server/src/Endfield.Launcher/Ui/assets/media/:

  1. Official Looping Dynamic Videos (`videos/*.webm` + `scenes/*.webp` posters)
     - Pure-Python CRID / @SFV USM demuxer from VFS block 55FC21C6 (Video)
     - Remuxes / encodes clean muted looping VP9 .webm via ffmpeg
     - Curated mode bundles 6 flagship 16:9 dynamic scenes + 8 operator showcase
       videos (~17 MB); `--mode all` extracts all 29 UI videos locally!
  2. Official High-Res Transparent 2D Character Portraits (`characters/*.webp`)
     & Close-Up Avatar Thumbnails (`characters/*_thumb.webp`)
     - Parses VFS block 1CDDBF1F (`manifest.hgmmap`) + 7064D8E2 (`Bundle`) /
       0CE8FA57 (`InitBundle`)
     - Clean-room Endfield 1.7.2 UnityFS bundle deobfuscator (VFSAES, 0x80 block
       XOR schedules, LZ4 / LZ4Inv) -> UnityPy Texture2D RGBA decode
     - Smart alpha-bbox trim + Lanczos resize (max height 1100px, RGBA WebP q=88)
     - Curated mode bundles 12 flagship operators; `--mode all` extracts all 37!
  3. Official High-Res 16:9 Scenic Wallpapers (`scenes/*.webp`)
     - Extracts official loading/orbital artwork (`bg_loading_dijiang_1`, etc.),
       strips loading-screen feathered side borders cleanly to exact 16:9 1080p.
  4. Official Operator Voice Clips (`voices/<charId>/<slot>_<lang>.mp3`)
     - Decrypts Endfield 1.7.2 Wwise `:)xD` PCK containers (`AudioJapanese` /
       `AudioChinese` / `AudioEnglish` / `AudioKorean`) via clean-room AKPK
       XOR stream cipher + FNV-1 64-bit external-source lookup
     - Joins `CharacterTable.bytes` (`profileVoice`), `AudioDialog.bytes`
       (`path`), and `I18nTextTable_{CN,EN}.bytes` for authentic CN/EN subtitles
     - Decodes Wwise Vorbis/Opus `.wem` via `vgmstream-cli` + `ffmpeg` into
       compact 64 kbps web-ready `.mp3` clips (~2–3 MB total for 12 operators)
  5. Writes `catalog.json` conforming to the Endfield Launcher V2.1 schema.

Dependencies:
  - Video extraction: Python 3.10+ stdlib + `ffmpeg` (zero extra pip packages)
  - Voice extraction: Python 3.10+ stdlib + `ffmpeg` + `vgmstream-cli` (optional;
    pre-bundled `voices/` are preserved cleanly if `vgmstream-cli` or local
    audio VFS chunks are absent)
  - Texture2D portrait/scene extraction: `brotli`, `UnityPy`, `Pillow`
    (optional `cryptography` speeds up VFS ChaCha20 decryption).
    When invoked without Texture2D packages, video extraction still runs cleanly
    and pre-bundled portraits/scenes in `catalog.json` are preserved.
"""
from __future__ import annotations

import argparse
import hashlib
import json
import os
import re
import shutil
import struct
import subprocess
import sys
import tempfile
import zlib
from collections.abc import Iterable, Sequence
from dataclasses import dataclass
from pathlib import Path
from typing import Any

# ---------------------------------------------------------------------------
# Public Endfield VFS & Bundle Constants
# ---------------------------------------------------------------------------

VFS_CHACHA_KEY = bytes.fromhex(
    "E95B317AC4F828569D23A86BF271DCB53E846FA75C924D671DBA8E38F4CA52E1"
)
VFS_PROTO_VERSION = 3
BLOCK_HEAD_LEN = 12

VFS_BLOCK_INIT_BUNDLE = "0CE8FA57"
VFS_BLOCK_MANIFEST = "1CDDBF1F"
VFS_BLOCK_TABLE = "42A8FCA6"
VFS_BLOCK_VIDEO = "55FC21C6"
VFS_BLOCK_BUNDLE = "7064D8E2"
VFS_BLOCK_AUDIO_LANGS: tuple[tuple[str, str, str], ...] = (
    # (short_code, vfs_block_id, wwise_external_folder) — canonical catalog order (CN first, JP second)
    ("cn", "E1E7D7CE", "chinese"),
    ("jp", "F668D4EE", "japanese"),
    ("en", "A31457D0", "english"),
    ("kr", "E9D31017", "korean"),
)
DEFAULT_CURATED_VOICE_LANGS: tuple[str, ...] = ("cn", "jp")
VOICE_LANG_ORDER: tuple[str, ...] = tuple(code for code, _, _ in VFS_BLOCK_AUDIO_LANGS)

# Curated 4-line operator voice slots (id, tagZh, tagEn, preferred voId suffixes)
VOICE_SLOT_META: dict[str, tuple[str, str]] = {
    "greet": ("招呼", "GREET"),
    "poke": ("戳一下", "POKE"),
    "talk": ("交谈", "TALK"),
    "trust": ("信赖", "TRUST"),
}

CURATED_VOICE_SLOTS: dict[str, list[tuple[str, str]]] = {
    "pelica": [
        ("greet", "sim_hello_lower_01"),
        ("poke", "chrbark_join_01"),
        ("talk", "sim_talk_lv02_01"),
        ("trust", "chrup_promt01_01"),
    ],
    "laevat": [
        ("greet", "sim_hello_max_01"),
        ("poke", "mono_switch_02"),
        ("talk", "sim_talk_lv01_01"),
        ("trust", "chrup_promt02_01"),
    ],
    "lizhiyan": [
        ("greet", "sim_hello_lower_01"),
        ("poke", "sim_hello_max_01"),
        ("talk", "mono_switch_02"),
        ("trust", "chrup_promt01_01"),
    ],
    "chen": [
        ("greet", "sim_hello_lower_01"),
        ("poke", "mono_switch_02"),
        ("talk", "sim_talk_lv01_01"),
        ("trust", "chrup_promt01_01"),
    ],
    "aglina": [
        ("greet", "sim_hello_lower_01"),
        ("poke", "mono_switch_01"),
        ("talk", "sim_talk_lv01_01"),
        ("trust", "chrup_promt01_01"),
    ],
    "zhuangfy": [
        ("greet", "sim_hello_max_01"),
        ("poke", "mono_switch_01"),
        ("talk", "sim_talk_lv01_01"),
        ("trust", "chrup_promt02_01"),
    ],
    "sweetpie": [
        ("greet", "sim_hello_lower_01"),
        ("poke", "chrbark_join_01"),
        ("talk", "mono_switch_02"),
        ("trust", "chrup_promt01_01"),
    ],
    "yvonne": [
        ("greet", "sim_hello_max_01"),
        ("poke", "chrbark_join_01"),
        ("talk", "sim_talk_lv02_02"),
        ("trust", "chrup_promt01_01"),
    ],
    "ardelia": [
        ("greet", "sim_hello_lower_01"),
        ("poke", "mono_switch_02"),
        ("talk", "chrbark_join_02"),
        ("trust", "chrup_promt02_01"),
    ],
    "lastrite": [
        ("greet", "sim_hello_lower_01"),
        ("poke", "chrbark_join_02"),
        ("talk", "sim_talk_lv02_02"),
        ("trust", "chrup_promt01_01"),
    ],
    "typhoea": [
        ("greet", "sim_hello_lower_01"),
        ("poke", "chrbark_join_01"),
        ("talk", "sim_talk_lv02_01"),
        ("trust", "chrup_promt01_01"),
    ],
    "endminf": [
        ("greet", "chrbark_join_01"),
        ("poke", "mono_switch_01"),
        ("talk", "chrup_promt03_01"),
        ("trust", "chrup_promt02_01"),
    ],
}

VFSAES_SBOX = bytes([
    0xE4, 0xB9, 0x45, 0x07, 0x92, 0x82, 0x2F, 0x43, 0xF5, 0xC9, 0x22, 0x25, 0xA9, 0x4F, 0x46, 0x6D,
    0x4A, 0x71, 0x8B, 0x6C, 0x8C, 0xEB, 0xB2, 0xAC, 0xCF, 0x0C, 0x9E, 0x01, 0x38, 0x32, 0xD3, 0x93,
    0x98, 0x63, 0xDA, 0x96, 0xE5, 0xC4, 0xC3, 0x6B, 0x7F, 0x26, 0x72, 0xD7, 0x97, 0xD5, 0x80, 0xBC,
    0x5D, 0xBB, 0x55, 0x67, 0x10, 0x73, 0xB3, 0x8D, 0xE2, 0x35, 0x29, 0x47, 0xA8, 0x60, 0x3F, 0xC5,
    0xEF, 0x68, 0xEC, 0xBE, 0xAB, 0xC6, 0xB8, 0x5C, 0xD8, 0x15, 0x09, 0x54, 0xF3, 0x7A, 0x40, 0xA2,
    0x30, 0x0A, 0xDC, 0x53, 0xFA, 0xDB, 0xF1, 0x78, 0xDE, 0xAD, 0xF0, 0xB5, 0xC1, 0x81, 0x9F, 0x3E,
    0x83, 0x90, 0x31, 0xF2, 0xFB, 0x21, 0x28, 0x85, 0x06, 0xCA, 0xCD, 0x1E, 0xD4, 0x3C, 0xA0, 0xC8,
    0x23, 0x16, 0x6E, 0x89, 0x1D, 0xE7, 0xEE, 0x5E, 0x42, 0xBD, 0xCB, 0x13, 0x50, 0xA6, 0x4E, 0x49,
    0x58, 0xDF, 0x2C, 0x84, 0x87, 0xB6, 0x91, 0x52, 0xDD, 0x19, 0xF9, 0x2B, 0x4D, 0x77, 0xBA, 0x04,
    0xA5, 0x41, 0xCE, 0x94, 0x3D, 0x5F, 0xFC, 0x9B, 0x79, 0x9A, 0x7E, 0x65, 0x5A, 0xB1, 0x66, 0x34,
    0x56, 0xA7, 0x1A, 0xBF, 0xEA, 0x7D, 0x27, 0x0B, 0x59, 0x2E, 0xAE, 0x14, 0x33, 0xC0, 0x51, 0x39,
    0xC7, 0x3A, 0x2A, 0x9D, 0xF4, 0x7C, 0xCC, 0xD1, 0xD6, 0x70, 0x37, 0x0E, 0x75, 0x02, 0x1B, 0xE3,
    0xE9, 0x48, 0x0D, 0x24, 0x2D, 0xF7, 0xD2, 0xB7, 0xAF, 0xA3, 0xA1, 0x64, 0x7B, 0xED, 0xF8, 0x05,
    0x95, 0x3B, 0x74, 0xFD, 0x62, 0xD0, 0x0F, 0xFF, 0x4B, 0xAA, 0x88, 0x5B, 0x03, 0xB4, 0xE8, 0x9C,
    0xB0, 0x17, 0x1C, 0x76, 0x57, 0xE0, 0xA4, 0x44, 0x20, 0xD9, 0x8E, 0x11, 0x86, 0x69, 0x36, 0xFE,
    0x4C, 0x6F, 0x61, 0x6A, 0x8F, 0xE1, 0x18, 0x8A, 0x12, 0x99, 0xE6, 0x1F, 0x00, 0x08, 0xF6, 0xC2,
])
VFSAES_KEY = bytes([
    0x3A, 0xF1, 0x8C, 0x47, 0xB2, 0x09, 0x6D, 0xEE, 0x51, 0x24, 0x90, 0x7C, 0x18, 0xD3, 0xA4, 0x62,
])
VFSAES_IV = bytes([
    0xC7, 0x12, 0x5E, 0xA9, 0x04, 0xDB, 0x33, 0x88, 0xF2, 0x0E, 0x77, 0x49, 0x65, 0xBA, 0x1C, 0x93,
])
VFSAES_XOR = 0xF19AB7752CDD0196

# ---------------------------------------------------------------------------
# Curated Official Endfield 1.7.2 Media Definitions
# ---------------------------------------------------------------------------

CURATED_CHARACTERS: list[dict[str, Any]] = [
    {
        "id": "pelica",
        "chrId": "chr_0004_pelica",
        "name": "佩丽卡",
        "enName": "PERLICA",
        "title": "终末地工业 · 监督官",
        "enTitle": "ENDFIELD INDUSTRIES · SUPERVISOR",
        "rarity": 5,
        "accent": "#FFE600",
        "snapshotUsm": "Data/Video/PC/UI/Snapshot/ui_snapshot_anim_pelica_s_1.usm",
        "anchor": {"x": 0, "y": 0, "scale": 100},
        "quotesZh": [
            "指挥权限暂时交给你了，管理员。",
            "带领我们更进一步吧，管理员。",
            "感谢你的认可，管理员。我会继续努力的。",
        ],
        "quotesEn": [
            "Transferring command authority now, Endministrator.",
            "Lead us in our next step forward, Endministrator.",
            "Your approval is much appreciated, Endministrator. I shall carry on with greater effort.",
        ],
    },
    {
        "id": "laevat",
        "chrId": "chr_0016_laevat",
        "name": "莱万汀",
        "enName": "LAEVATAIN",
        "title": "终末地工业 · 炽焰突击",
        "enTitle": "ENDFIELD INDUSTRIES · STRIKER",
        "rarity": 6,
        "accent": "#FF5733",
        "snapshotUsm": "Data/Video/PC/UI/Snapshot/ui_snapshot_anim_laevat_s_1.usm",
        "anchor": {"x": 0, "y": 0, "scale": 100},
        "quotesZh": [
            "按我晋升后的权限，可以要求马上举行一对一谈话了对吧？走，现在陪我去吹吹风。",
            "只不过是碰见了一些碍眼的家伙，顺便把它们都烧成了灰而已。",
            "如果是代表了共同的记忆，那我可以留下它，作为一种证明。",
        ],
        "quotesEn": [
            "Now that I've been promoted, I can call a one-on-one meeting, right? Let's take a walk.",
            "All I did was run into a bunch of troublesome things and turn them all to ash.",
            "If it represents the memories we made together, I'll keep it as proof.",
        ],
    },
    {
        "id": "lizhiyan",
        "chrId": "chr_0032_lizhiyan",
        "name": "诀",
        "enName": "ARCANE",
        "title": "宏山应龙特勤队 · 队长",
        "enTitle": "HONGSHAN YINGLUNG · TASK LEADER",
        "rarity": 6,
        "accent": "#38BDF8",
        "snapshotUsm": "Data/Video/PC/UI/Snapshot/ui_snapshot_anim_lizhiyan_m_1.usm",
        "anchor": {"x": 0, "y": 0, "scale": 100},
        "quotesZh": [
            "比起褒奖，我想得到更多的任务。我不想习惯清闲的生活……我想帮上你的忙。",
            "感谢任命……成为队长后，我很少经历这样的场合，还有些新奇。",
            "也许下次，我可以邀请你去宏山的应龙特勤队总部参观。",
        ],
        "quotesEn": [
            "I'd rather keep busy with more missions. Idleness doesn't suit me... I want to help you.",
            "Thank you for the honor... I don't often get to be in situations like this as Task Leader.",
            "Maybe next time, I could give you a tour of Yinglung HQ in Hongshan.",
        ],
    },
    {
        "id": "chen",
        "chrId": "chr_0005_chen",
        "name": "陈千语",
        "enName": "CHEN QIANYU",
        "title": "终末地工业 · 危机处理小组",
        "enTitle": "ENDFIELD INDUSTRIES · CRISIS TEAM",
        "rarity": 5,
        "accent": "#38BDF8",
        "snapshotUsm": "Data/Video/PC/UI/Snapshot/ui_snapshot_anim_chen_s_1.usm",
        "anchor": {"x": 0, "y": 0, "scale": 100},
        "quotesZh": [
            "轮到我们了？该出手时就出手嘛。",
            "来自终末地的认可，当然得是你这个核心人物亲口告诉我我才能放心啦。",
            "我在谈剑堂可是提前毕业的——嘿嘿，在那边我一直是第一哦！",
        ],
        "quotesEn": [
            "Our turn already? Nice. One should strike when the timing is right.",
            "I'll only rest easy when my approval from Endfield is personally delivered by you, Endmin!",
            "I actually skipped a few years in Tanjian Hall. Heheh, I was always top of my class!",
        ],
    },
    {
        "id": "aglina",
        "chrId": "chr_0013_aglina",
        "name": "洁尔佩塔",
        "enName": "GILBERTA",
        "title": "终末地工业 · 重力术师",
        "enTitle": "ENDFIELD INDUSTRIES · SUPPORTER",
        "rarity": 6,
        "accent": "#F472B6",
        "snapshotUsm": "Data/Video/PC/UI/Snapshot/ui_snapshot_anim_aglina_s_1.usm",
        "anchor": {"x": 0, "y": 0, "scale": 100},
        "quotesZh": [
            "今天的塔罗斯，会闪烁着什么样的光彩呢？",
            "要前往下一个目的地了吗？",
            "嘿嘿，我已经打包好行李了，什么时候出发？",
        ],
        "quotesEn": [
            "Hmm. What colors will Talos be sparkling in today?",
            "Heading towards our next destination?",
            "Heheh. I've got everything packed and ready. When are we setting off?",
        ],
    },
    {
        "id": "zhuangfy",
        "chrId": "chr_0030_zhuangfy",
        "name": "庄方宜",
        "enName": "ZHUANG FANGYI",
        "title": "终末地工业 · 首席术师",
        "enTitle": "ENDFIELD INDUSTRIES · CASTER",
        "rarity": 6,
        "accent": "#34D399",
        "snapshotUsm": "Data/Video/PC/UI/Snapshot/ui_snapshot_anim_zhuangfy_m_1.usm",
        "anchor": {"x": 0, "y": 0, "scale": 100},
        "quotesZh": [
            "你找我帮忙，想必是遇上棘手的问题了，直说就好。",
            "上次外出执行任务……都是好几年前了，但愿别生疏。",
            "都是分内事……不用客气。",
        ],
        "quotesEn": [
            "Since you've sought my aid, I assume it's a tricky matter. How may I help?",
            "It's been years since I last embarked on a mission... Hopefully I haven't lost my touch.",
            "I only did what I should — such courtesy is unnecessary.",
        ],
    },
    {
        "id": "sweetpie",
        "chrId": "chr_0040_sweetpie",
        "name": "小刻",
        "enName": "KAY",
        "title": "罗德岛 · 荒野游侠",
        "enTitle": "RHODES ISLAND · WANDERER",
        "rarity": 6,
        "accent": "#FB923C",
        "snapshotUsm": "Data/Video/PC/UI/Snapshot/ui_snapshot_anim_sweetpie_m_1.usm",
        "anchor": {"x": 0, "y": 0, "scale": 100},
        "quotesZh": [
            "小刻来啦！有什么好吃的？",
            "准备出发啦，干粮不够的话，小刻可以分点蜜饼给你！",
            "晋升？那就给小刻挑一把武器当作奖励怎么样？",
        ],
        "quotesEn": [
            "Ta-da, here I am! Got anything yummy?",
            "Let's roll! If you're short on nibbles, I'll sneak you some of my honey biscuits!",
            "A promotion? Then how about a new weapon for me as a little reward?",
        ],
    },
    {
        "id": "yvonne",
        "chrId": "chr_0017_yvonne",
        "name": "伊冯",
        "enName": "YVONNE",
        "title": "终末地工业 · 工程研发",
        "enTitle": "ENDFIELD INDUSTRIES · R&D DIVISION",
        "rarity": 6,
        "accent": "#EC4899",
        "snapshotUsm": "Data/Video/PC/UI/Snapshot/ui_snapshot_anim_yvonne_m_1.usm",
        "anchor": {"x": 0, "y": 0, "scale": 100},
        "quotesZh": [
            "终于想起来叫我了？嗯哼，一定发生了什么大事吧。",
            "来了来了，设备上的问题就全都交给我吧。",
            "给我升职？眼光不错嘛，管理员！",
        ],
        "quotesEn": [
            "Finally decided to call me up? Hehe, I bet you got a sticky situation on your hands.",
            "I'm here. If you got equipment issues, leave them to me.",
            "I'm getting promoted? Wooo, you've got an eye for talent, Endmin!",
        ],
    },
    {
        "id": "ardelia",
        "chrId": "chr_0025_ardelia",
        "name": "艾尔黛拉",
        "enName": "ARDELIA",
        "title": "终末地工业 · 地质勘探",
        "enTitle": "ENDFIELD INDUSTRIES · GEOLOGY",
        "rarity": 6,
        "accent": "#FDA4AF",
        "snapshotUsm": "",
        "anchor": {"x": 0, "y": 0, "scale": 100},
        "quotesZh": [
            "前辈，我准备好需要的勘探工具了，我们随时可以出发。",
            "如果前辈陪着我的话……就让人放心多了。",
            "嗯！要朝着一个方向努力，不断探索，不断进步！",
        ],
        "quotesEn": [
            "I've readied the prospecting tools, Professor. We can set off anytime.",
            "I feel much safer when Professor's here with me.",
            "Okay, Ardelia! Focus on that one path! Keep exploring, and keep improving!",
        ],
    },
    {
        "id": "lastrite",
        "chrId": "chr_0026_lastrite",
        "name": "别礼",
        "enName": "LAST RITE",
        "title": "终末地工业 · 凛霜剑士",
        "enTitle": "ENDFIELD INDUSTRIES · CRYO GUARD",
        "rarity": 6,
        "accent": "#60A5FA",
        "snapshotUsm": "",
        "anchor": {"x": 0, "y": 0, "scale": 100},
        "quotesZh": [
            "别礼，准备出击！……是要出击了对吧？",
            "晋升？！真、真的可以吗？！",
            "只要有大家在身边，我就不会再退缩了。",
        ],
        "quotesEn": [
            "Last Rite, prepare to strike...! Um... We're attacking, right?",
            "Pro... motion? Really?! F-for me?",
            "With everyone beside me, I won't ever back down again.",
        ],
    },
    {
        "id": "typhoea",
        "chrId": "chr_0034_typhoea",
        "name": "提弗洛斯",
        "enName": "TYPHOEUS",
        "title": "终末地工业 · 极地猎手",
        "enTitle": "ENDFIELD INDUSTRIES · MARKSMAN",
        "rarity": 6,
        "accent": "#A78BFA",
        "snapshotUsm": "",
        "anchor": {"x": 0, "y": 0, "scale": 100},
        "quotesZh": [
            "说吧，你要委托我做什么？",
            "突击测试，野外哪些食物可以生吃？最好别生吃。很好，你过关了。",
            "好吧，很高兴你能把我当作合格的伙伴。",
        ],
        "quotesEn": [
            "Got a mission for me? Go on, say it.",
            "Pop quiz: What wild forage can you eat raw? Ideally none. Correct, you passed.",
            "Alright then. I'm glad you're treating me as a good companion.",
        ],
    },
    {
        "id": "endminf",
        "chrId": "chr_0003_endminf",
        "name": "管理员",
        "enName": "ENDMINISTRATOR",
        "title": "终末地工业 · 协议核心",
        "enTitle": "ENDFIELD INDUSTRIES · ENDMINISTRATOR",
        "rarity": 6,
        "accent": "#FFE600",
        "snapshotUsm": "",
        "anchor": {"x": 0, "y": 0, "scale": 100},
        "quotesZh": [
            "过去和现在……必须合二为一。",
            "我常在梦中遇见一片无垠的海，令人怀念……也让我再一次下定决心。",
            "帝江号已抵达塔卫二同步轨道，全员准备就绪。",
        ],
        "quotesEn": [
            "The past and the present must become one.",
            "Time and again I've dreamed of a boundless sea — one that strengthens my resolve.",
            "OMV Dijiang has reached Talos-II synchronous orbit. All personnel standing by.",
        ],
    },
]

CURATED_VIDEO_SCENES: list[dict[str, Any]] = [
    {
        "id": "dijiang_orbit",
        "name": "帝江号 · 轨道星环",
        "enName": "OMV DIJIANG · ORBITAL RADAR",
        "usm": "Data/Video/PC/Narrative/Cutscene/cs_video_e0m2_6.usm",
        "outVideo": "videos/dijiang_orbit.webm",
        "outPoster": "scenes/dijiang_orbit.webp",
        "glassTone": "dark",
        "taglineZh": "深空轨道 · 帝江号暗色毛玻璃",
        "taglineEn": "Deep Space · Dijiang Smoked Glass",
        "ss": "00:00:07.40",
        "duration": "3.10",
        "crop": "crop=1920:1080:210:0",
        "pingpong": True,
        "crf": 36,
        "posterTime": "00:00:01.8",
    },
    {
        "id": "arcane_cyber",
        "name": "宏山秘阵 · 青冥流光",
        "enName": "HONGSHAN · ARCANE MATRIX",
        "usm": "Data/Video/PC/UI/Activity/ui_activity_important_popup_loop.usm",
        "outVideo": "videos/arcane_loop.webm",
        "outPoster": "scenes/arcane_cyber.webp",
        "glassTone": "dark",
        "taglineZh": "暗夜矩阵 · 霓虹青蓝动态循环",
        "taglineEn": "Midnight Matrix · Neon Cyan Loop",
        "ss": None,
        "duration": None,
        "crop": "crop=3840:2160:720:0",
        "pingpong": False,
        "crf": 37,
        "posterTime": "00:00:03.0",
    },
    {
        "id": "bp_arsenal",
        "name": "协议军械 · 战术检视",
        "enName": "PROTOCOL ARSENAL · INTRO",
        "usm": "Data/Video/PC/UI/BattlePass/ui_bp_intro.usm",
        "outVideo": "videos/bp_intro.webm",
        "outPoster": "scenes/bp_arsenal.webp",
        "glassTone": "light",
        "taglineZh": "终末地工业 · 浅霜军械动态检视",
        "taglineEn": "Endfield Armory · Kinetic Intro",
        "ss": None,
        "duration": None,
        "crop": "crop=2560:1440:1280:0",
        "pingpong": False,
        "crf": 32,
        "posterTime": "00:00:02.2",
    },
    {
        "id": "talos_frost",
        "name": "塔卫二 · 极地星环",
        "enName": "TALOS-II · POLAR RING",
        "usm": "Data/Video/PC/Narrative/Cutscene/f_cs_video_e0m0_3.usm",
        "outVideo": "videos/talos_frost.webm",
        "outPoster": "scenes/talos_frost.webp",
        "glassTone": "light",
        "taglineZh": "浅霜明昼 · 冰原与天穹星环",
        "taglineEn": "Talos-II Frost · Glacial Ring Sky",
        "ss": "00:00:17.80",
        "duration": "3.40",
        "crop": None,
        "pingpong": True,
        "crf": 33,
        "posterTime": "00:00:02.0",
    },
    {
        "id": "wuling_spire",
        "name": "武陵新城 · 翠晶花树",
        "enName": "WULING · EMERALD SPIRE",
        "usm": "Data/Video/PC/UI/SkipChapter/ui_activity_skipchapter_1.usm",
        "outVideo": "videos/wuling_spire.webm",
        "outPoster": "scenes/wuling_spire.webp",
        "glassTone": "light",
        "taglineZh": "明昼微风 · 武陵樱花与源石树",
        "taglineEn": "Daylight Breeze · Wuling Blossoms",
        "ss": "00:00:03.05",
        "duration": "1.35",
        "crop": "crop=2560:1440:1280:0",
        "pingpong": True,
        "crf": 32,
        "posterTime": "00:00:00.8",
    },
    {
        "id": "sweetpie_meadow",
        "name": "塔卫二 · 蜜饼林地",
        "enName": "TALOS-II · SUNLIT MEADOW",
        "usm": "Data/Video/PC/UI/Gacha/ui_gacha_char_preview_1.usm",
        "outVideo": "videos/gacha_sweetpie.webm",
        "outPoster": "scenes/sweetpie_meadow.webp",
        "glassTone": "light",
        "taglineZh": "明昼光影 · 奇幻林地实机预览",
        "taglineEn": "Sunlit Woods · Official Preview",
        "ss": "00:00:06.00",
        "duration": "3.80",
        "crop": None,
        "pingpong": True,
        "crf": 37,
        "posterTime": "00:00:02.2",
    },
]

CURATED_STATIC_SCENES: list[dict[str, Any]] = [
    {
        "id": "dijiang_station",
        "name": "帝江号 · 轨道全景",
        "enName": "OMV DIJIANG · ORBITAL SHIP",
        "assetPath": "assets/beyond/dynamicassets/gameplay/ui/sprites/loading/bg_loading_dijiang_1.png",
        "outImage": "scenes/dijiang_station.webp",
        "glassTone": "dark",
        "taglineZh": "静谧深空 · 帝江号星环舰影",
        "taglineEn": "Deep Space · OMV Dijiang Silhouette",
    },
    {
        "id": "azure_sanctum",
        "name": "武陵秘境 · 青澜花海",
        "enName": "WULING · AZURE SANCTUM",
        "assetPath": "assets/beyond/dynamicassets/gameplay/ui/sprites/loading/bg_loading_dung_lzy_01.png",
        "outImage": "scenes/azure_sanctum.webp",
        "glassTone": "dark",
        "taglineZh": "幽蓝秘境 · 暗色毛玻璃绝配",
        "taglineEn": "Azure Ruins · Smoked Glass Backdrop",
    },
    {
        "id": "talos_valley",
        "name": "塔卫二 · 四号谷地",
        "enName": "TALOS-II · VALLEY IV",
        "assetPath": "assets/beyond/dynamicassets/gameplay/ui/sprites/loading/bg_loading_map01_lv001_1.png",
        "outImage": "scenes/talos_valley.webp",
        "glassTone": "light",
        "taglineZh": "澄空浅霜 · 终末地前哨站全景",
        "taglineEn": "Clear Sky · Valley IV Outpost",
    },
    {
        "id": "frost_ruins",
        "name": "凛霜遗迹 · 极地断剑",
        "enName": "TALOS-II · FROST RUINS",
        "assetPath": "assets/beyond/dynamicassets/gameplay/ui/sprites/loading/bg_loading_dung_laevat_01.png",
        "outImage": "scenes/frost_ruins.webp",
        "glassTone": "light",
        "taglineZh": "极地冰霜 · 浅霜玻璃静景",
        "taglineEn": "Glacial Ruins · Frost Glass Still",
    },
]

# ---------------------------------------------------------------------------
# ChaCha20 (cryptography fast path + pure-Python RFC 8439 fallback)
# ---------------------------------------------------------------------------

try:
    from cryptography.hazmat.primitives.ciphers import Cipher as _Cipher
    from cryptography.hazmat.primitives.ciphers import algorithms as _algorithms

    def chacha20_xor(data: bytes, key: bytes, nonce12: bytes, counter: int = 1) -> bytes:
        nonce16 = struct.pack("<I", counter) + nonce12
        return _Cipher(_algorithms.ChaCha20(key, nonce16), mode=None).decryptor().update(data)

except ImportError:

    def _rotl32(v: int, c: int) -> int:
        return ((v << c) & 0xFFFFFFFF) | (v >> (32 - c))

    def _qr(x: list[int], a: int, b: int, c: int, d: int) -> None:
        x[a] = (x[a] + x[b]) & 0xFFFFFFFF; x[d] = _rotl32(x[d] ^ x[a], 16)
        x[c] = (x[c] + x[d]) & 0xFFFFFFFF; x[b] = _rotl32(x[b] ^ x[c], 12)
        x[a] = (x[a] + x[b]) & 0xFFFFFFFF; x[d] = _rotl32(x[d] ^ x[a], 8)
        x[c] = (x[c] + x[d]) & 0xFFFFFFFF; x[b] = _rotl32(x[b] ^ x[c], 7)

    def _chacha_blk(key: bytes, counter: int, nonce12: bytes) -> bytes:
        st = list(struct.unpack("<4I8II3I", b"expand 32-byte k" + key + struct.pack("<I", counter) + nonce12))
        w = st.copy()
        for _ in range(10):
            _qr(w, 0, 4, 8, 12); _qr(w, 1, 5, 9, 13); _qr(w, 2, 6, 10, 14); _qr(w, 3, 7, 11, 15)
            _qr(w, 0, 5, 10, 15); _qr(w, 1, 6, 11, 12); _qr(w, 2, 7, 8, 13); _qr(w, 3, 4, 9, 14)
        return struct.pack("<16I", *((w[i] + st[i]) & 0xFFFFFFFF for i in range(16)))

    def chacha20_xor(data: bytes, key: bytes, nonce12: bytes, counter: int = 1) -> bytes:
        out = bytearray(len(data))
        c = counter
        for off in range(0, len(data), 64):
            ks = _chacha_blk(key, c, nonce12)
            c = (c + 1) & 0xFFFFFFFF
            chunk = data[off : off + 64]
            for i, b in enumerate(chunk):
                out[off + i] = b ^ ks[i]
        return bytes(out)


# ---------------------------------------------------------------------------
# Beyond VFS Reader (Persistent overlay over StreamingAssets)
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
        self.block_name = ""
        self.entries: dict[str, VfsFileEntry] = {}
        self._load_catalog()

    def _load_catalog(self) -> None:
        p_blc = self.persistent_dir / f"{self.block_id}.blc"
        s_blc = self.streaming_dir / f"{self.block_id}.blc"
        blc_path = p_blc if p_blc.is_file() else s_blc
        if not blc_path.is_file():
            raise FileNotFoundError(f"VFS catalog {self.block_id}.blc not found under {self.data_root}")

        raw = blc_path.read_bytes()
        dec = chacha20_xor(raw[BLOCK_HEAD_LEN:], VFS_CHACHA_KEY, raw[:BLOCK_HEAD_LEN], counter=1)
        expected_crc = struct.unpack_from("<I", dec, len(dec) - 4)[0]
        plain = dec[:-4]
        actual_crc = zlib.crc32(plain) & 0xFFFFFFFF
        if actual_crc != expected_crc:
            raise ValueError(f"BLC CRC32 mismatch for {blc_path}")

        off = 0
        raw_ver = struct.unpack_from("<i", plain, off)[0]
        off += 4
        if raw_ver < 11:
            code_ver = raw_ver
            off += 4
        else:
            code_ver = 3

        name_len = struct.unpack_from("<H", plain, off)[0]
        off += 2
        self.block_name = plain[off : off + name_len].decode("utf-8")
        off += name_len

        _dir_hash, _file_cnt, _chunks_len, _bt, chunk_cnt = struct.unpack_from("<qiqBi", plain, off)
        off += 25
        tag_size = 8 if code_ver >= 5 else (4 if code_ver == 4 else 0)

        for _ in range(chunk_cnt):
            chunk_md5 = plain[off : off + 16].hex().upper()
            off += 16 + 16 + 9 + tag_size
            fc = struct.unpack_from("<i", plain, off)[0]
            off += 4
            for _ in range(fc):
                fn_len = struct.unpack_from("<H", plain, off)[0]
                off += 2
                fn = plain[off : off + fn_len].decode("utf-8")
                off += fn_len + 8 + 16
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

    def _resolve_chunk(self, chunk_md5: str) -> Path:
        p_chk = self.persistent_dir / f"{chunk_md5}.chk"
        if p_chk.is_file():
            return p_chk
        s_chk = self.streaming_dir / f"{chunk_md5}.chk"
        if s_chk.is_file():
            return s_chk
        raise FileNotFoundError(f"Missing chunk {chunk_md5}.chk in VFS block {self.block_id}")

    def read_file(self, vfs_path: str, verify_md5: bool = False) -> bytes:
        entry = self.entries[vfs_path]
        chk_path = self._resolve_chunk(entry.chunk_md5)
        with chk_path.open("rb") as f:
            f.seek(entry.offset)
            buf = f.read(entry.length)
        if len(buf) != entry.length:
            raise IOError(f"Short read on {vfs_path}: {len(buf)}/{entry.length}")
        if entry.encrypted:
            nonce = struct.pack("<iq", VFS_PROTO_VERSION, entry.iv_seed)
            buf = chacha20_xor(buf, VFS_CHACHA_KEY, nonce, counter=1)
        if verify_md5:
            actual = hashlib.md5(buf).hexdigest().upper()
            if actual != entry.data_md5:
                raise ValueError(f"MD5 mismatch on {vfs_path}")
        return buf


# ---------------------------------------------------------------------------
# Pure-Python CRID / USM @SFV Video Demuxer
# ---------------------------------------------------------------------------

def demux_usm_video_stream(usm_bytes: bytes) -> bytes:
    """Extract the elementary video stream (@SFV, data_type == 0) from a CRID USM container."""
    off = 0
    size = len(usm_bytes)
    out = bytearray()
    while off + 32 <= size:
        magic = usm_bytes[off : off + 4]
        chunk_size = struct.unpack_from(">I", usm_bytes, off + 4)[0]
        data_off = struct.unpack_from(">H", usm_bytes, off + 8)[0]
        pad_size = struct.unpack_from(">H", usm_bytes, off + 10)[0]
        data_type = usm_bytes[off + 15]
        if magic == b"@SFV" and data_type == 0:
            start = off + 8 + data_off
            end = off + 8 + chunk_size - pad_size
            if start < end <= size:
                out.extend(usm_bytes[start:end])
        step = 8 + chunk_size
        if step <= 0:
            break
        off += step
    if not out:
        raise ValueError("No @SFV video stream found inside USM container")
    return bytes(out)


# ---------------------------------------------------------------------------
# Endfield 1.7.2 UnityFS (.ab) Deobfuscator & Manifest Parser
# ---------------------------------------------------------------------------

def _xtime(a: int) -> int:
    return (((a << 1) ^ 0x1B) & 0xFF) if (a & 0x80) else ((a << 1) & 0xFF)


def _expand_vfsaes_key() -> list[list[list[int]]]:
    rcon = [0x00, 0x01, 0x02, 0x04, 0x08, 0x10, 0x20, 0x40, 0x80, 0x1B, 0x36]
    cols = [list(VFSAES_KEY[i : i + 4]) for i in range(0, 16, 4)]
    rc = 1
    while len(cols) < 44:
        w = cols[-1].copy()
        if len(cols) % 4 == 0:
            w = [VFSAES_SBOX[b] for b in (w[1:] + w[:1])]
            w[0] ^= rcon[rc]
            rc += 1
        prev = cols[-4]
        cols.append([w[k] ^ prev[k] for k in range(4)])
    return [cols[x * 4 : (x + 1) * 4] for x in range(11)]


_VFSAES_ROUND_KEYS = _expand_vfsaes_key()


def _vfsaes_encrypt_block(pt: bytes) -> bytes:
    s = [list(pt[i : i + 4]) for i in range(0, 16, 4)]
    k0 = _VFSAES_ROUND_KEYS[0]
    for i in range(4):
        for j in range(4):
            s[i][j] ^= k0[i][j]
    for r in range(1, 11):
        for i in range(4):
            for j in range(4):
                s[i][j] = VFSAES_SBOX[s[i][j]]
        s[0][1], s[1][1], s[2][1], s[3][1] = s[1][1], s[2][1], s[3][1], s[0][1]
        s[0][2], s[1][2], s[2][2], s[3][2] = s[2][2], s[3][2], s[0][2], s[1][2]
        s[0][3], s[1][3], s[2][3], s[3][3] = s[3][3], s[0][3], s[1][3], s[2][3]
        if r < 10:
            for i in range(4):
                a = s[i]
                t = a[0] ^ a[1] ^ a[2] ^ a[3]
                u = a[0]
                a[0] ^= t ^ _xtime(a[0] ^ a[1])
                a[1] ^= t ^ _xtime(a[1] ^ a[2])
                a[2] ^= t ^ _xtime(a[2] ^ a[3])
                a[3] ^= t ^ _xtime(a[3] ^ u)
        kr = _VFSAES_ROUND_KEYS[r]
        for i in range(4):
            for j in range(4):
                s[i][j] ^= kr[i][j]
    return bytes(s[i][j] for i in range(4) for j in range(4))


def _vfsaes_decrypt(ct: bytes) -> bytes:
    prev = VFSAES_IV
    out = bytearray()
    for off in range(0, len(ct), 16):
        chunk = ct[off : off + 16]
        blk = _vfsaes_encrypt_block(prev)
        out.extend(c ^ b for c, b in zip(chunk, blk))
        nxt = bytearray(16)
        cnt = 0
        for i in range(16):
            tmp = (blk[i] ^ ((31 * i) & 0xFF) ^ ((VFSAES_XOR >> (cnt & 0x38)) & 0xFF)) & 0xFF
            cnt += 8
            tmp = ((tmp >> 5) | ((tmp << 3) & 0xFF)) & 0xFF
            nxt[i] = VFSAES_SBOX[tmp]
        prev = bytes(nxt)
    return bytes(out)


def _decrypt_vfs_block(buf: bytearray) -> None:
    n = len(buf)
    if n <= 256:
        buf[:] = _vfsaes_decrypt(bytes(buf))
    else:
        num_blk = n // 16
        step = 1 if num_blk > 256 else (256 // num_blk)
        m = min(num_blk, 256)
        dec_in = bytearray(256)
        for i in range(m):
            dec_in[i * step : (i + 1) * step] = buf[i * 16 : i * 16 + step]
        dec_out = _vfsaes_decrypt(bytes(dec_in))
        for i in range(m):
            buf[i * 16 : i * 16 + step] = dec_out[i * step : (i + 1) * step]


def _build_0x80_schedule(
    fixed_hex: str, rules: list[tuple[int, int, int, int, int]]
) -> tuple[bytes, list[tuple[int, bool, bytes]]]:
    fixed = bytes.fromhex(fixed_hex)

    def gfmul(a: int, m: int) -> int:
        x2 = ((a << 1) ^ (0x1B if (a & 0x80) else 0)) & 0xFF
        return a if m == 1 else (x2 if m == 2 else (x2 ^ a))

    lanes = []
    for lane, m, ik, ix, ox in rules:
        lut = bytes(VFSAES_SBOX[gfmul(VFSAES_SBOX[b ^ ik], m) ^ ix] ^ ox for b in range(256))
        lanes.append((lane, lane in (2, 5, 8, 15), lut))
    return fixed, lanes


_SCHED_0X80: dict[int, tuple[bytes, list[tuple[int, bool, bytes]]]] = {
    0x0BDDC1B0: _build_0x80_schedule("D19A7B0B83A02494BFC86B7C3649EEA6", [
        (3, 3, 246, 249, 130), (6, 1, 246, 91, 70), (9, 1, 246, 46, 111), (12, 2, 246, 94, 131),
        (2, 1, 247, 205, 39), (5, 2, 247, 75, 11), (8, 3, 247, 219, 32), (15, 1, 247, 248, 200),
    ]),
    0x0BDDC9B0: _build_0x80_schedule("E84FC80004FB00DE530003AF0040E586", [
        (3, 3, 3, 4, 113), (6, 1, 3, 83, 116), (9, 1, 3, 239, 160), (12, 2, 3, 90, 2),
        (2, 1, 57, 162, 83), (5, 2, 57, 49, 78), (8, 3, 57, 133, 219), (15, 1, 57, 108, 43),
    ]),
}


def _decrypt_0x80_block(buf: bytearray, seed: int) -> None:
    if seed not in _SCHED_0X80:
        raise ValueError(f"Unsupported 0x80 block seed 0x{seed:08X}")
    fixed, lanes = _SCHED_0X80[seed]
    for n, off in enumerate(range(0, len(buf), 16)):
        row = bytearray(fixed)
        lo, hi = n & 0xFF, (n >> 8) & 0xFF
        for lane, is_hi, lut in lanes:
            row[lane] = lut[hi if is_hi else lo]
        cnt = min(16, len(buf) - off)
        for j in range(cnt):
            buf[off + j] ^= row[j]


def _lz4_decompress(cmp_data: bytes, uncomp_size: int, inv: bool = False) -> bytes:
    dec = bytearray(uncomp_size)
    cpos = 0
    dpos = 0
    clen = len(cmp_data)
    while cpos < clen and dpos < uncomp_size:
        val = cmp_data[cpos]
        cpos += 1
        if inv:
            lit = val & 0x33
            enc = (val & 0xCC) >> 2
            enc_cnt = (enc & 3) | (enc >> 2)
            lit_cnt = (lit & 3) | (lit >> 2)
        else:
            lit_cnt = val >> 4
            enc_cnt = val & 0xF
        if lit_cnt == 0xF:
            while True:
                s = cmp_data[cpos]
                cpos += 1
                lit_cnt += s
                if s != 0xFF:
                    break
        dec[dpos : dpos + lit_cnt] = cmp_data[cpos : cpos + lit_cnt]
        cpos += lit_cnt
        dpos += lit_cnt
        if cpos >= clen:
            break
        if inv:
            back = (cmp_data[cpos] << 8) | cmp_data[cpos + 1]
        else:
            back = cmp_data[cpos] | (cmp_data[cpos + 1] << 8)
        cpos += 2
        if enc_cnt == 0xF:
            while True:
                s = cmp_data[cpos]
                cpos += 1
                enc_cnt += s
                if s != 0xFF:
                    break
        enc_cnt += 4
        epos = dpos - back
        if enc_cnt <= back:
            dec[dpos : dpos + enc_cnt] = dec[epos : epos + enc_cnt]
            dpos += enc_cnt
        else:
            for _ in range(enc_cnt):
                dec[dpos] = dec[epos]
                dpos += 1
                epos += 1
    if dpos != uncomp_size:
        raise ValueError(f"LZ4 decompressed size mismatch: {dpos} != {uncomp_size}")
    return bytes(dec)


def _ror32(v: int, n: int) -> int:
    return ((v >> n) | ((v << (32 - n)) & 0xFFFFFFFF)) & 0xFFFFFFFF


def _ror64(v: int, n: int) -> int:
    return ((v >> n) | ((v << (64 - n)) & 0xFFFFFFFFFFFFFFFF)) & 0xFFFFFFFFFFFFFFFF


def _rol64(v: int, n: int) -> int:
    return (((v << n) & 0xFFFFFFFFFFFFFFFF) | (v >> (64 - n))) & 0xFFFFFFFFFFFFFFFF


def _rol16(v: int, n: int) -> int:
    return (((v << n) & 0xFFFF) | (v >> (16 - n))) & 0xFFFF


def unpack_endfield_ab_to_unityfs(raw: bytes) -> bytes:
    """Deobfuscate an Endfield 1.7.2 .ab bundle into a standard uncompressed UnityFS v6 blob."""
    a, b = struct.unpack_from(">II", raw, 0)
    c1 = (4 * (a ^ 0x4A92F0CD)) & 0xFFFF0000
    c2 = _ror32(a ^ 0x4A92F0CD, 14)
    if b != (c1 ^ c2 ^ 0xD8B1E637):
        raise ValueError("Invalid Endfield VFS bundle header signature")

    cb2, fl2, enc_fl, sz2, fl1, ub1, _u1, ub2, sz1, cb1, _u2 = struct.unpack_from(">HIIIIHIHIHB", raw, 8)
    cb = _ror32((((cb1 ^ cb2 ^ 0xA121) & 0xFFFF) << 16) | cb2, 18) ^ 0xF74324EE
    ub = _ror32((((ub1 ^ ub2 ^ 0xA121) & 0xFFFF) << 16) | ub2, 18) ^ 0xF74324EE
    sz = _ror64((((sz1 ^ sz2 ^ 0xDAD76848) & 0xFFFFFFFF) << 32) | sz2, 18) ^ 0xA4F1A11747816520
    enc_fl ^= fl2
    flags = fl1 ^ fl2 ^ 0xA7F49310

    base_off = 48 if enc_fl >= 7 else 40
    bi_off = (sz - cb) if (flags & 0x80) else base_off
    bi_bytes = bytearray(raw[bi_off : bi_off + cb])
    if (flags & 0x3F) != 0:
        _decrypt_vfs_block(bi_bytes)
        bi_plain = _lz4_decompress(bytes(bi_bytes), ub, inv=False)
    else:
        bi_plain = bytes(bi_bytes)

    p = 0
    ec = struct.unpack_from("<I", bi_plain, p)[0]
    p += 4
    ec = struct.unpack(">I", struct.pack("<I", ec ^ 0x8A7BF723))[0]
    lo, hi = ec & 0xFFFF, (ec >> 16) & 0xFFFF
    bcnt = _ror32(((lo ^ hi) << 16) | lo, 18) ^ 0x91CE0A4F
    blocks: list[tuple[int, int, int, int]] = []
    for _ in range(bcnt):
        a0, b0, c0, ef, d0 = struct.unpack_from(">HHHHH", bi_plain, p)
        p += 10
        ef ^= 0x9CD6
        x0, x1 = ef & 0xFF, (ef >> 8) & 0xFF
        bfl = (c0 ^ _rol16(((x0 ^ x1) << 8) | x0, 14) ^ 0x523F) & 0xFFFF
        usz = _ror32((((a0 ^ c0 ^ 0xA121) & 0xFFFF) << 16) | c0, 18) ^ 0xF74324EE
        csz = _ror32((((b0 ^ d0 ^ 0xA121) & 0xFFFF) << 16) | d0, 18) ^ 0xF74324EE
        extra = 0
        if bfl & 0x80:
            extra = struct.unpack_from("<I", bi_plain, p)[0]
            p += 4
        blocks.append((usz, csz, bfl, extra))

    ec2 = struct.unpack_from("<I", bi_plain, p)[0]
    p += 4
    ec2 = struct.unpack(">I", struct.pack("<I", ec2 ^ 0x5DE50A6B))[0]
    lo, hi = ec2 & 0xFFFF, (ec2 >> 16) & 0xFFFF
    ncnt = _ror32(((lo ^ hi) << 16) | lo, 18) ^ 0xE4C1D9F2
    nodes: list[tuple[int, int, int, str]] = []
    for _ in range(ncnt):
        na, nb, nc, nd = struct.unpack_from(">IIII", bi_plain, p)
        p += 16
        na ^= 0x8E06A9F8
        end = bi_plain.index(0, p)
        name = bytes(bi_plain[p + j] ^ ((j ^ 0x97) & 0xFF) for j in range(end - p)).decode("ascii")
        p = end + 1
        ne = struct.unpack_from(">I", bi_plain, p)[0]
        p += 4
        a0, a1 = na & 0xFFFF, (na >> 16) & 0xFFFF
        nfl = (_ror32(((a1 ^ a0) << 16) | a0, 18) ^ 0xF13927C4 ^ nb) & 0xFFFFFFFF
        noff = _rol64((((nd ^ nc ^ 0xDAD76848) & 0xFFFFFFFF) << 32) | nc, 14) ^ 0xA4F1A11747816520
        nsz = _rol64((((nb ^ ne ^ 0xDAD76848) & 0xFFFFFFFF) << 32) | ne, 14) ^ 0xA4F1A11747816520
        nodes.append((noff, nsz, nfl, name))

    doff = base_off
    if (flags & 0x80) == 0:
        tmp = cb
        if flags & 0x200:
            tmp = (tmp + 15) & ~15
        doff += tmp

    out_data = bytearray()
    cur = doff
    for usz, csz, bfl, extra in blocks:
        blk = bytearray(raw[cur : cur + csz])
        cur += csz
        if bfl == 0:
            out_data.extend(blk)
        elif bfl == 5:
            _decrypt_vfs_block(blk)
            out_data.extend(_lz4_decompress(bytes(blk), usz, inv=True))
        elif bfl == 0x85:
            _decrypt_0x80_block(blk, extra)
            out_data.extend(_lz4_decompress(bytes(blk), usz, inv=True))
        else:
            raise ValueError(f"Unsupported VFS block flags 0x{bfl:X}")

    bi_std = bytearray(16)
    bi_std += struct.pack(">I", 1)
    bi_std += struct.pack(">IIH", len(out_data), len(out_data), 0)
    bi_std += struct.pack(">I", len(nodes))
    for noff, nsz, nfl, name in nodes:
        bi_std += struct.pack(">QQI", noff, nsz, nfl) + name.encode("utf-8") + b"\x00"

    hdr = bytearray(b"UnityFS\x00")
    hdr += struct.pack(">I", 6)
    hdr += b"5.x.x\x00" + b"2021.3.34f5\x00"
    total_sz = len(hdr) + 8 + 4 + 4 + 4 + len(bi_std) + len(out_data)
    hdr += struct.pack(">QIII", total_sz, len(bi_std), len(bi_std), 0x40)
    return bytes(hdr) + bytes(bi_std) + bytes(out_data)


def parse_bundle_manifest(data_root: Path, wanted_prefixes: tuple[str, ...]) -> dict[str, str]:
    """Parse manifest.hgmmap and return asset_path -> bundle_relpath for matching assets."""
    import brotli  # type: ignore

    vb_man = EndfieldVfsBlock(data_root, VFS_BLOCK_MANIFEST)
    data = brotli.decompress(vb_man.read_file("Data/Bundles/Windows/manifest.hgmmap"))

    off = 0
    if struct.unpack_from("<I", data, off)[0] != 0xFF11FF11:
        raise ValueError("Invalid manifest.hgmmap HEAD1")
    off += 4

    def skip_u16_str(pos: int) -> int:
        n = struct.unpack_from("<i", data, pos)[0]
        return pos + 4 + n * 2

    off = skip_u16_str(off)
    if struct.unpack_from("<I", data, off)[0] != 0xF1F2F3F4:
        raise ValueError("Invalid manifest.hgmmap HEAD2")
    off += 4
    off = skip_u16_str(off)
    off = skip_u16_str(off)

    ai_sz = struct.unpack_from("<i", data, off)[0]
    ai_pos = off + 4
    off = ai_pos + ai_sz
    bd_sz = struct.unpack_from("<i", data, off)[0]
    off += 4 + bd_sz
    ba_sz = struct.unpack_from("<i", data, off)[0]
    ba_pos = off + 4
    off = ba_pos + ba_sz
    d_pos = off + 4

    bpos = ba_pos
    bcnt = struct.unpack_from("<i", data, bpos)[0]
    bpos += 4
    bundle_names: dict[int, str] = {}
    for _ in range(bcnt):
        bi, no = struct.unpack_from("<ii", data, bpos)
        bpos += 48
        nl = struct.unpack_from("<i", data, d_pos + no)[0]
        bundle_names[bi] = data[d_pos + no + 4 : d_pos + no + 4 + nl].decode("utf-16le")

    apos = ai_pos
    cap = struct.unpack_from("<i", data, apos)[0]
    apos += 4 + cap * 8
    acnt = (ai_pos + ai_sz - apos) // 24

    result: dict[str, str] = {}
    for i in range(acnt):
        _ph, po, bi, _sz = struct.unpack_from("<qiii", data, apos + i * 24)
        cl = struct.unpack_from("<i", data, d_pos + po)[0]
        p = brotli.decompress(data[d_pos + po + 4 : d_pos + po + 4 + cl]).decode("utf-16le")
        pl = p.lower()
        if any(pl.startswith(pref) for pref in wanted_prefixes):
            bname = bundle_names.get(bi, "")
            if bname:
                result[pl] = bname
    return result


# ---------------------------------------------------------------------------
# FFmpeg Resolution & Video Export Helpers
# ---------------------------------------------------------------------------

def resolve_ffmpeg(explicit: str | None) -> str:
    if explicit and Path(explicit).is_file():
        return explicit
    found = shutil.which("ffmpeg")
    if found:
        return found
    local_app = os.environ.get("LOCALAPPDATA", "")
    candidates = [
        Path(local_app) / "Programs" / "ffmpeg" / "bin" / "ffmpeg.exe" if local_app else None,
        Path(r"C:\Users\v_chchsli\AppData\Local\Programs\ffmpeg\bin\ffmpeg.exe"),
        Path(r"C:\ffmpeg\bin\ffmpeg.exe"),
    ]
    for c in candidates:
        if c and c.is_file():
            return str(c)
    raise FileNotFoundError("ffmpeg not found on PATH or standard install directories.")


def encode_scene_webm(
    ffmpeg: str,
    usm_bytes: bytes,
    out_webm: Path,
    out_poster: Path,
    ss: str | None = None,
    duration: str | None = None,
    crop: str | None = None,
    pingpong: bool = False,
    crf: int = 32,
    poster_time: str = "00:00:01.5",
) -> None:
    sfv = demux_usm_video_stream(usm_bytes)
    out_webm.parent.mkdir(parents=True, exist_ok=True)
    out_poster.parent.mkdir(parents=True, exist_ok=True)

    with tempfile.TemporaryDirectory(prefix="ef_usm_") as td:
        ivf = Path(td) / "stream.ivf"
        ivf.write_bytes(sfv)

        cmd = [ffmpeg, "-y", "-loglevel", "error"]
        if ss:
            cmd += ["-ss", ss]
        if duration:
            cmd += ["-t", duration]
        cmd += ["-i", str(ivf)]

        base_filters: list[str] = []
        if crop:
            base_filters.append(crop)
        base_filters.append("fps=30")
        base_filters.append("scale=1280:720:force_original_aspect_ratio=increase,crop=1280:720")
        base_chain = ",".join(base_filters)

        if pingpong:
            fc = (
                f"[0:v]{base_chain},setpts=PTS-STARTPTS,split[fwd][revsrc];"
                f"[revsrc]reverse,trim=start_frame=1,setpts=PTS-STARTPTS[rev];"
                f"[fwd][rev]concat=n=2:v=1:a=0,format=yuv420p[v]"
            )
            cmd += ["-filter_complex", fc, "-map", "[v]"]
        else:
            cmd += ["-vf", f"{base_chain},format=yuv420p"]

        cmd += [
            "-an",
            "-c:v", "libvpx-vp9",
            "-crf", str(crf),
            "-b:v", "0",
            "-deadline", "good",
            "-cpu-used", "2",
            "-row-mt", "1",
            "-g", "60",
            str(out_webm),
        ]
        res = subprocess.run(cmd, capture_output=True, text=True)
        if res.returncode != 0:
            raise RuntimeError(f"ffmpeg scene encode failed for {out_webm.name}: {res.stderr.strip()}")

        # Extract crisp 1280x720 poster frame from the encoded WebM so poster matches video 1:1
        poster_cmd = [
            ffmpeg, "-y", "-loglevel", "error",
            "-ss", poster_time,
            "-i", str(out_webm),
            "-frames:v", "1",
            "-c:v", "libwebp",
            "-quality", "86",
            str(out_poster),
        ]
        pres = subprocess.run(poster_cmd, capture_output=True, text=True)
        if pres.returncode != 0:
            # Fallback to frame 0 if poster_time exceeds video duration
            subprocess.run(
                [
                    ffmpeg, "-y", "-loglevel", "error",
                    "-i", str(out_webm),
                    "-frames:v", "1",
                    "-c:v", "libwebp",
                    "-quality", "86",
                    str(out_poster),
                ],
                check=True,
                capture_output=True,
                text=True,
            )


def remux_snapshot_webm(ffmpeg: str, usm_bytes: bytes, out_webm: Path) -> None:
    """Losslessly remux an already-VP9 operator snapshot USM into a clean muted .webm."""
    sfv = demux_usm_video_stream(usm_bytes)
    out_webm.parent.mkdir(parents=True, exist_ok=True)
    with tempfile.TemporaryDirectory(prefix="ef_snap_") as td:
        ivf = Path(td) / "snap.ivf"
        ivf.write_bytes(sfv)
        res = subprocess.run(
            [ffmpeg, "-y", "-loglevel", "error", "-i", str(ivf), "-c:v", "copy", "-an", str(out_webm)],
            capture_output=True,
            text=True,
        )
        if res.returncode != 0:
            raise RuntimeError(f"ffmpeg remux failed for {out_webm.name}: {res.stderr.strip()}")


# ---------------------------------------------------------------------------
# Image Processing Helpers (Transparent Portraits, Thumbs, 16:9 Scenes)
# ---------------------------------------------------------------------------

def _decode_texture2d(vb_main: EndfieldVfsBlock, vb_init: EndfieldVfsBlock, bname: str):
    import UnityPy  # type: ignore

    vfs_path = "Data/Bundles/Windows/" + bname
    vb = vb_init if bname.startswith("initial/") else vb_main
    raw = vb.read_file(vfs_path, verify_md5=False)
    ufs = unpack_endfield_ab_to_unityfs(raw)
    env = UnityPy.load(ufs)
    for obj in env.objects:
        if obj.type.name == "Texture2D":
            return obj.read().image.convert("RGBA")
    raise ValueError(f"No Texture2D found in bundle {bname}")


def save_character_portrait_webp(img, out_path: Path, max_height: int = 1100, max_width: int = 1240) -> tuple[int, int, float]:
    """Trim transparent padding with 16px safety margin, resize cleanly, and save RGBA WebP."""
    from PIL import Image  # type: ignore

    rgba = img.convert("RGBA")
    alpha = rgba.getchannel("A")
    # Threshold alpha > 8 to avoid tiny invisible alpha noise expanding the crop box
    mask = alpha.point(lambda a: 255 if a > 8 else 0)
    bbox = mask.getbbox()
    if bbox:
        pad = 16
        x0 = max(0, bbox[0] - pad)
        y0 = max(0, bbox[1] - pad)
        x1 = min(rgba.width, bbox[2] + pad)
        y1 = min(rgba.height, bbox[3] + pad)
        rgba = rgba.crop((x0, y0, x1, y1))

    w, h = rgba.size
    scale = min(1.0, max_height / float(h), max_width / float(w))
    if scale < 1.0:
        nw = max(1, int(round(w * scale)))
        nh = max(1, int(round(h * scale)))
        rgba = rgba.resize((nw, nh), Image.Resampling.LANCZOS)

    # Measure transparent pixel ratio to verify genuine alpha cutout
    a_bytes = rgba.getchannel("A").tobytes()
    transparent_ratio = sum(1 for v in a_bytes if v < 16) / max(1, len(a_bytes))

    out_path.parent.mkdir(parents=True, exist_ok=True)
    rgba.save(out_path, format="WEBP", quality=88, method=6)
    return rgba.width, rgba.height, transparent_ratio


def save_character_thumb_webp(img, out_path: Path, size: int = 240) -> tuple[int, int]:
    """Create a crisp square close-up avatar thumbnail from charremoteicon700."""
    from PIL import Image  # type: ignore

    rgba = img.convert("RGBA")
    w, h = rgba.size
    side = min(w, h)
    # Bias slightly upward so the character's eyes & head stay centered
    left = (w - side) // 2
    top = max(0, (h - side) // 3)
    sq = rgba.crop((left, top, left + side, top + side))
    sq = sq.resize((size, size), Image.Resampling.LANCZOS)
    out_path.parent.mkdir(parents=True, exist_ok=True)
    sq.save(out_path, format="WEBP", quality=86, method=6)
    return sq.width, sq.height


def save_scenic_wallpaper_webp(img, out_path: Path, target_w: int = 1920, target_h: int = 1080) -> tuple[int, int]:
    """Crop out Unity loading-screen feathered side edges (~6%) and export clean 16:9 WebP."""
    from PIL import Image  # type: ignore

    rgb = img.convert("RGB")
    w, h = rgb.size
    # Trim 6.5% left & right to cleanly remove white-feathered loading vignette borders
    margin_x = int(round(w * 0.065))
    inner_w = w - 2 * margin_x
    # Center-crop vertically to exact 16:9
    desired_h = int(round(inner_w * 9.0 / 16.0))
    if desired_h <= h:
        y0 = (h - desired_h) // 2
        cropped = rgb.crop((margin_x, y0, w - margin_x, y0 + desired_h))
    else:
        desired_w = int(round(h * 16.0 / 9.0))
        x0 = (w - desired_w) // 2
        cropped = rgb.crop((x0, 0, x0 + desired_w, h))

    out = cropped.resize((target_w, target_h), Image.Resampling.LANCZOS)
    out_path.parent.mkdir(parents=True, exist_ok=True)
    out.save(out_path, format="WEBP", quality=88, method=6)
    return out.width, out.height


# ---------------------------------------------------------------------------
# Wwise :)xD PCK Decryptor, AKPK External-Source Index & SparkBuffer Reader
# ---------------------------------------------------------------------------

def wwise_fnv1_32(name: str) -> int:
    """Standard Wwise lowercase 32-bit FNV-1 hash."""
    h = 2166136261
    for b in name.lower().encode("utf-8"):
        h = ((h * 16777619) ^ b) & 0xFFFFFFFF
    return h


def wwise_fnv1_64(name: str) -> int:
    """Standard Wwise lowercase 64-bit FNV-1 hash used by AKPK External Sources."""
    h = 14695981039346656037
    for b in name.lower().encode("utf-8"):
        h = ((h * 1099511628211) ^ b) & 0xFFFFFFFFFFFFFFFF
    return h


def _akpk_keystream_word(idx: int) -> int:
    """Endfield 1.7.2 AkSoundEngine 32-bit XOR stream word for :)xD Wwise PCKs."""
    x = ((idx & 0xFF) ^ 0x9C5A0B29) * 0x04E11C23 & 0xFFFFFFFF
    x = (x ^ ((idx >> 8) & 0xFF)) * 0x04E11C23 & 0xFFFFFFFF
    x = (x ^ ((idx >> 16) & 0xFF)) * 0x04E11C23 & 0xFFFFFFFF
    x = (x ^ ((idx >> 24) & 0xFF)) * 0x04E11C23 & 0xFFFFFFFF
    return x


def decrypt_akpk_buffer(buf: bytes, seed: int, offset: int = 0) -> bytes:
    """Decrypt a :)xD AKPK header or embedded BNK/WEM payload in-place."""
    out = bytearray(buf)
    pos = 0
    n = len(out)
    cur_off = offset
    while pos < n:
        wb = struct.pack("<I", _akpk_keystream_word(((cur_off >> 2) + seed) & 0xFFFFFFFF))
        rem = cur_off & 3
        take = min(4 - rem, n - pos)
        for j in range(take):
            out[pos + j] ^= wb[rem + j]
        pos += take
        cur_off += take
    return bytes(out)


class AkpkExternalIndex:
    """Lazy reader for encrypted :)xD (or plain AKPK) Wwise external-source WEMs."""

    def __init__(self, vfs_block: EndfieldVfsBlock) -> None:
        self.vfs_block = vfs_block
        self.externals: dict[int, tuple[Path, int, int, bool]] = {}
        self.available_pcks = 0
        self._load()

    def _load(self) -> None:
        for fn, entry in sorted(self.vfs_block.entries.items()):
            if not fn.lower().endswith(".pck"):
                continue
            try:
                chk_path = self.vfs_block._resolve_chunk(entry.chunk_md5)
            except FileNotFoundError:
                continue
            self.available_pcks += 1
            with chk_path.open("rb") as f:
                f.seek(entry.offset)
                head = f.read(12)
                if len(head) < 12:
                    continue
                magic, hdr_sz, _ver = struct.unpack("<4sII", head)
                if magic not in (b":)xD", b"AKPK") or hdr_sz < 20:
                    continue
                is_enc = magic == b":)xD"
                body = f.read(hdr_sz - 4)
                if is_enc:
                    body = decrypt_akpk_buffer(body, hdr_sz, 0)
                lang_sz, bnk_sz, stm_sz, ext_sz = struct.unpack_from("<4I", body, 0)
                pos = 16 + lang_sz + bnk_sz + stm_sz
                if ext_sz >= 4 and pos + 4 <= len(body):
                    ecnt = struct.unpack_from("<I", body, pos)[0]
                    for i in range(ecnt):
                        rec_off = pos + 4 + i * 24
                        if rec_off + 24 > len(body):
                            break
                        eid, blk_sz, flen, start_blk, _lid = struct.unpack_from("<Q4I", body, rec_off)
                        abs_off = entry.offset + start_blk * blk_sz
                        self.externals[eid] = (chk_path, abs_off, flen, is_enc)

    def read_wem(self, eid: int) -> bytes | None:
        rec = self.externals.get(eid)
        if rec is None:
            return None
        chk_path, abs_off, flen, is_enc = rec
        with chk_path.open("rb") as f:
            f.seek(abs_off)
            raw = f.read(flen)
        if len(raw) != flen:
            raise IOError(f"Short read on WEM external 0x{eid:016x}: {len(raw)}/{flen}")
        if is_enc:
            raw = decrypt_akpk_buffer(raw, eid & 0xFFFFFFFF, 0)
        return raw


_SPARK_ALIGN = {0: 1, 1: 1, 2: 4, 3: 8, 4: 4, 5: 8, 6: 4, 7: 4, 8: 4, 9: 4, 10: 4}


def _spark_align(pos: int, alignment: int) -> int:
    return (pos + alignment - 1) & ~(alignment - 1) if alignment > 1 else pos


def _spark_cstr(data: bytes, pos: int) -> tuple[str, int]:
    end = data.index(0, pos)
    return data[pos:end].decode("utf-8"), end + 1


def _parse_sparkbuffer(data: bytes) -> Any:
    """Minimal self-contained SparkBuffer decoder for TableCfg/*.bytes."""
    type_defs_ptr, root_def_ptr, data_ptr = struct.unpack_from("<iii", data, 0)
    pos = _spark_align(type_defs_ptr, 4)
    type_cnt = struct.unpack_from("<i", data, pos)[0]
    pos += 4

    beans: dict[int, list[tuple[str, int, int, int | None, int | None, int | None, int | None]]] = {}
    for _ in range(type_cnt):
        tag = data[pos]
        pos = _spark_align(pos + 1, 4)
        if tag == 8:  # BEAN
            th = struct.unpack_from("<i", data, pos)[0]
            pos += 4
            _, pos = _spark_cstr(data, pos)
            pos = _spark_align(pos, 4)
            fcnt = struct.unpack_from("<i", data, pos)[0]
            pos += 4
            fields = []
            coff = 0
            for _ in range(fcnt):
                fname, pos = _spark_cstr(data, pos)
                ftype = data[pos]
                pos += 1
                s1 = s2 = t1 = t2 = None
                if ftype in (6, 8):
                    pos = _spark_align(pos, 4)
                    t1 = struct.unpack_from("<i", data, pos)[0]
                    pos += 4
                elif ftype == 9:
                    s1 = data[pos]
                    pos += 1
                    if s1 in (6, 8):
                        pos = _spark_align(pos, 4)
                        t1 = struct.unpack_from("<i", data, pos)[0]
                        pos += 4
                elif ftype == 10:
                    s1 = data[pos]
                    pos += 1
                    if s1 in (6, 8):
                        pos = _spark_align(pos, 4)
                        t1 = struct.unpack_from("<i", data, pos)[0]
                        pos += 4
                    s2 = data[pos]
                    pos += 1
                    if s2 in (6, 8):
                        pos = _spark_align(pos, 4)
                        t2 = struct.unpack_from("<i", data, pos)[0]
                        pos += 4
                coff = _spark_align(coff, _SPARK_ALIGN[ftype])
                fields.append((fname, ftype, coff, s1, t1, s2, t2))
                coff += _SPARK_ALIGN[ftype]
            beans[th] = fields
        elif tag == 6:  # ENUM
            pos += 4
            _, pos = _spark_cstr(data, pos)
            pos = _spark_align(pos, 4)
            icnt = struct.unpack_from("<i", data, pos)[0]
            pos += 4
            for _ in range(icnt):
                _, pos = _spark_cstr(data, pos)
                pos = _spark_align(pos, 4) + 4
        else:
            raise ValueError(f"Unknown SparkBuffer typedef tag: {tag}")

    pos = root_def_ptr
    rtype = data[pos]
    pos += 1
    _, pos = _spark_cstr(data, pos)
    rs1 = rs2 = rt1 = rt2 = None
    if rtype in (6, 8):
        pos = _spark_align(pos, 4)
        rt1 = struct.unpack_from("<i", data, pos)[0]
    elif rtype == 9:
        rs1 = data[pos]
        pos += 1
        if rs1 in (6, 8):
            pos = _spark_align(pos, 4)
            rt1 = struct.unpack_from("<i", data, pos)[0]
    elif rtype == 10:
        rs1 = data[pos]
        pos += 1
        if rs1 in (6, 8):
            pos = _spark_align(pos, 4)
            rt1 = struct.unpack_from("<i", data, pos)[0]
            pos += 4
        rs2 = data[pos]
        pos += 1
        if rs2 in (6, 8):
            pos = _spark_align(pos, 4)
            rt2 = struct.unpack_from("<i", data, pos)[0]

    def read_elem(ft: int, p: int, s1: int | None = None, t1: int | None = None,
                  s2: int | None = None, t2: int | None = None) -> tuple[Any, int]:
        p = _spark_align(p, _SPARK_ALIGN[ft])
        if ft == 0:
            return (data[p] != 0), p + 1
        if ft == 1:
            return data[p], p + 1
        if ft in (2, 6):
            return struct.unpack_from("<i", data, p)[0], p + 4
        if ft == 3:
            return struct.unpack_from("<q", data, p)[0], p + 8
        if ft == 4:
            return struct.unpack_from("<f", data, p)[0], p + 4
        if ft == 5:
            return struct.unpack_from("<d", data, p)[0], p + 8
        if ft == 7:
            off = struct.unpack_from("<i", data, p)[0]
            return ("", p + 4) if off < 0 else (_spark_cstr(data, off)[0], p + 4)
        if ft == 8:
            off = struct.unpack_from("<i", data, p)[0]
            return (None, p + 4) if off < 0 else (read_bean(off, t1), p + 4)  # type: ignore[arg-type]
        if ft == 9:
            off = struct.unpack_from("<i", data, p)[0]
            return ([], p + 4) if off < 0 else (read_arr(off, s1, t1), p + 4)  # type: ignore[arg-type]
        if ft == 10:
            off = struct.unpack_from("<i", data, p)[0]
            return ({}, p + 4) if off < 0 else (read_map(off, s1, t1, s2, t2), p + 4)  # type: ignore[arg-type]
        raise ValueError(f"Unsupported SparkBuffer type: {ft}")

    def read_bean(addr: int, th: int) -> dict[str, Any]:
        out: dict[str, Any] = {}
        for fname, ftype, foff, s1, t1, s2, t2 in beans[th]:
            out[fname], _ = read_elem(ftype, addr + foff, s1, t1, s2, t2)
        return out

    def read_arr(addr: int, et: int, eh: int | None) -> list[Any]:
        cnt = struct.unpack_from("<i", data, addr)[0]
        p = addr + 4
        res = []
        for _ in range(cnt):
            v, p = read_elem(et, p, t1=eh)
            res.append(v)
        return res

    def read_map(addr: int, kt: int, kh: int | None, vt: int, vh: int | None) -> dict[str, Any]:
        slots = struct.unpack_from("<i", data, addr)[0]
        p = addr + 4
        res: dict[str, Any] = {}
        for _ in range(slots):
            soff, bsz = struct.unpack_from("<ii", data, p)
            p += 8
            if bsz <= 0:
                continue
            ep = soff
            for _ in range(bsz):
                k, ep = read_elem(kt, ep, t1=kh)
                v, ep = read_elem(vt, ep, t1=vh)
                res[str(k)] = v
        return res

    if rtype == 8:
        return read_bean(data_ptr, rt1)  # type: ignore[arg-type]
    if rtype == 9:
        return read_arr(data_ptr, rs1, rt1)  # type: ignore[arg-type]
    return read_map(data_ptr, rs1, rt1, rs2, rt2)  # type: ignore[arg-type]


def _load_i18n_map(table_vfs: EndfieldVfsBlock, lang: str) -> dict[int, str]:
    vfs_path = f"Data/TableCfg/I18nTextTable_{lang}.bytes"
    if vfs_path not in table_vfs.entries:
        return {}
    data = table_vfs.read_file(vfs_path, verify_md5=False)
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


def _clean_voice_subtitle(text: str) -> str:
    """Strip Unity rich-text markup & collapse whitespace while keeping official phrasing."""
    cleaned = re.sub(r"<[^>]+>", "", text or "")
    cleaned = re.sub(r"\s+", " ", cleaned).strip()
    return cleaned


def _voice_lang_rank(lang: str) -> tuple[int, str]:
    low = (lang or "").strip().lower()
    try:
        return (VOICE_LANG_ORDER.index(low), low)
    except ValueError:
        return (len(VOICE_LANG_ORDER), low)


def _sort_voice_langs(langs: Iterable[str]) -> list[str]:
    unique = {
        str(lang or "").strip().lower()
        for lang in langs
        if str(lang or "").strip()
    }
    return sorted(unique, key=_voice_lang_rank)


def parse_voice_langs(raw: str | None) -> list[str]:
    """Parse --voice-langs (e.g. 'cn,jp', 'cn', or 'all') in canonical order."""
    if raw is None or not raw.strip():
        return list(DEFAULT_CURATED_VOICE_LANGS)
    tokens = [tok.strip().lower() for tok in re.split(r"[\s,;]+", raw.strip()) if tok.strip()]
    if not tokens:
        return list(DEFAULT_CURATED_VOICE_LANGS)
    if "all" in tokens:
        return list(VOICE_LANG_ORDER)
    valid = set(VOICE_LANG_ORDER)
    unknown = [tok for tok in tokens if tok not in valid]
    if unknown:
        raise ValueError(
            f"Unsupported voice language code(s): {', '.join(unknown)}. "
            f"Supported: {', '.join(VOICE_LANG_ORDER)}, all."
        )
    return _sort_voice_langs(tokens)


def _merge_character_voices(
    cid: str,
    existing_voices: Sequence[dict[str, Any]] | None,
    extracted_voices: Sequence[dict[str, Any]] | None,
    out_dir: Path,
) -> list[dict[str, str]]:
    """Merge extracted voices with valid on-disk voices from existing catalog.json.

    Preserves existing language clips (e.g. pre-bundled *_jp.mp3) when extracting
    a subset of languages (e.g. *_cn.mp3 from a CN-only client), and produces a
    deterministic slot-major + canonical-language-order list.
    """
    merged: dict[tuple[str, str], dict[str, str]] = {}
    existing_text_by_slot: dict[str, tuple[str, str]] = {}

    for raw in existing_voices or []:
        if not isinstance(raw, dict):
            continue
        slot_id = str(raw.get("id") or "").strip()
        lang = str(raw.get("lang") or "").strip().lower()
        src = str(raw.get("src") or "").strip()
        if not slot_id or not lang or not src:
            continue
        mp3_path = out_dir / src.removeprefix("assets/media/")
        if not mp3_path.is_file() or mp3_path.stat().st_size <= 0:
            continue
        entry = {
            "id": slot_id,
            "tagZh": str(raw.get("tagZh") or ""),
            "tagEn": str(raw.get("tagEn") or ""),
            "textZh": str(raw.get("textZh") or ""),
            "textEn": str(raw.get("textEn") or ""),
            "lang": lang,
            "src": src,
        }
        merged[(slot_id, lang)] = entry
        if entry["textZh"] or entry["textEn"]:
            prev_zh, prev_en = existing_text_by_slot.get(slot_id, ("", ""))
            existing_text_by_slot[slot_id] = (
                prev_zh or entry["textZh"],
                prev_en or entry["textEn"],
            )

    for raw in extracted_voices or []:
        if not isinstance(raw, dict):
            continue
        slot_id = str(raw.get("id") or "").strip()
        lang = str(raw.get("lang") or "").strip().lower()
        src = str(raw.get("src") or "").strip()
        if not slot_id or not lang or not src:
            continue
        fallback_zh, fallback_en = existing_text_by_slot.get(slot_id, ("", ""))
        merged[(slot_id, lang)] = {
            "id": slot_id,
            "tagZh": str(raw.get("tagZh") or ""),
            "tagEn": str(raw.get("tagEn") or ""),
            "textZh": str(raw.get("textZh") or "") or fallback_zh,
            "textEn": str(raw.get("textEn") or "") or fallback_en,
            "lang": lang,
            "src": src,
        }

    slot_order = [sid for sid, _ in CURATED_VOICE_SLOTS.get(cid, [])]
    slot_rank_map = {sid: idx for idx, sid in enumerate(slot_order)}

    def _entry_sort_key(item: tuple[tuple[str, str], dict[str, str]]) -> tuple[int, str, int, str]:
        (slot_id, lang), _ = item
        s_rank = slot_rank_map.get(slot_id, len(slot_rank_map))
        l_rank, l_code = _voice_lang_rank(lang)
        return (s_rank, slot_id, l_rank, l_code)

    return [entry for _, entry in sorted(merged.items(), key=_entry_sort_key)]


def resolve_vgmstream(explicit: str | None) -> str | None:
    if explicit and Path(explicit).is_file():
        return explicit
    found = shutil.which("vgmstream-cli")
    if found:
        return found
    repo_root = _resolve_repo_root()
    tmp = os.environ.get("TEMP") or os.environ.get("TMP") or ""
    candidates = [
        repo_root / ".local" / "tools" / "vgmstream" / "vgmstream-cli.exe",
        repo_root / ".local" / "tools" / "vgmstream" / "vgmstream-cli",
        Path.cwd() / ".local" / "tools" / "vgmstream" / "vgmstream-cli.exe",
        Path.cwd() / ".local" / "tools" / "vgmstream" / "vgmstream-cli",
        Path(tmp) / "ef_vgmstream" / "vgmstream-cli.exe" if tmp else None,
        Path(tmp) / "vgmstream" / "vgmstream-cli.exe" if tmp else None,
    ]
    for c in candidates:
        if c and c.is_file():
            return str(c)
    return None


def transcode_wem_to_mp3(
    ffmpeg: str,
    vgmstream: str | None,
    wem_bytes: bytes,
    out_mp3: Path,
    bitrate: str = "64k",
) -> None:
    """Decode a Wwise .wem (Vorbis/Opus/PCM) and encode a clean mono 48kHz .mp3."""
    if len(wem_bytes) < 44 or wem_bytes[:4] != b"RIFF":
        raise ValueError("Invalid decrypted WEM payload (missing RIFF header)")
    fmt_tag = struct.unpack_from("<H", wem_bytes, 20)[0]
    out_mp3.parent.mkdir(parents=True, exist_ok=True)

    with tempfile.TemporaryDirectory(prefix="ef_wem_") as td:
        wem_path = Path(td) / "clip.wem"
        wav_path = Path(td) / "clip.wav"
        wem_path.write_bytes(wem_bytes)

        src_audio: Path
        if fmt_tag == 0x0001:  # Plain PCM
            src_audio = wem_path
        else:
            if not vgmstream:
                raise FileNotFoundError(
                    f"WEM codec 0x{fmt_tag:04X} requires vgmstream-cli (not found on PATH or --vgmstream)."
                )
            vres = subprocess.run(
                [vgmstream, "-i", "-o", str(wav_path), str(wem_path)],
                capture_output=True,
                text=True,
            )
            if vres.returncode != 0 or not wav_path.is_file():
                raise RuntimeError(
                    f"vgmstream-cli failed for {out_mp3.name}: {(vres.stderr or vres.stdout).strip()}"
                )
            src_audio = wav_path

        fres = subprocess.run(
            [
                ffmpeg, "-y", "-loglevel", "error",
                "-i", str(src_audio),
                "-vn",
                "-ac", "1",
                "-ar", "48000",
                "-c:a", "libmp3lame",
                "-b:a", bitrate,
                "-map_metadata", "-1",
                str(out_mp3),
            ],
            capture_output=True,
            text=True,
        )
        if fres.returncode != 0 or not out_mp3.is_file():
            raise RuntimeError(f"ffmpeg MP3 encode failed for {out_mp3.name}: {fres.stderr.strip()}")


def extract_curated_voices(
    data_root: Path,
    out_dir: Path,
    ffmpeg: str,
    vgmstream: str | None,
    target_langs: Sequence[str] | None = None,
) -> tuple[list[str], dict[str, list[dict[str, str]]]]:
    """Extract curated official operator voice clips for requested locally installed audio packs."""
    requested = _sort_voice_langs(target_langs) if target_langs else list(DEFAULT_CURATED_VOICE_LANGS)
    requested_set = set(requested)

    lang_indices: list[tuple[str, str, AkpkExternalIndex]] = []
    for lang_code, block_id, wwise_folder in VFS_BLOCK_AUDIO_LANGS:
        if lang_code not in requested_set:
            continue
        try:
            vb = EndfieldVfsBlock(data_root, block_id)
        except FileNotFoundError:
            print(f"[voice] VFS catalog {block_id}.blc ({lang_code}) not found; skipping '{lang_code}'.")
            continue
        idx = AkpkExternalIndex(vb)
        if idx.externals:
            lang_indices.append((lang_code, wwise_folder, idx))
            print(
                f"[voice] Loaded VFS block {block_id} ({vb.block_name}, lang={lang_code}): "
                f"{idx.available_pcks} PCKs, {len(idx.externals)} external WEMs"
            )
        else:
            print(
                f"[voice] VFS block {block_id} ({vb.block_name}, lang={lang_code}) has no local PCK chunks; "
                f"preserving any existing '{lang_code}' clips on disk."
            )

    if not lang_indices:
        print(f"[warn] No local Endfield audio PCK chunks found for langs={requested}; skipping voice extraction.")
        return [], {}

    if not vgmstream:
        print(
            "[warn] vgmstream-cli not found (pass --vgmstream or add to PATH); "
            "skipping WEM transcoding and preserving any pre-bundled voices."
        )
        return [], {}

    vb_tbl = EndfieldVfsBlock(data_root, VFS_BLOCK_TABLE)
    i18n_cn = _load_i18n_map(vb_tbl, "CN")
    i18n_en = _load_i18n_map(vb_tbl, "EN")
    char_table: dict[str, Any] = _parse_sparkbuffer(vb_tbl.read_file("Data/TableCfg/CharacterTable.bytes"))
    audio_dialog: dict[str, Any] = _parse_sparkbuffer(vb_tbl.read_file("Data/TableCfg/AudioDialog.bytes"))

    voices_by_char: dict[str, list[dict[str, str]]] = {}
    used_langs: list[str] = []

    for ch in CURATED_CHARACTERS:
        cid = ch["id"]
        chr_id = ch["chrId"]
        char_rec = char_table.get(chr_id)
        if not isinstance(char_rec, dict):
            continue
        pv_by_suffix: dict[str, dict[str, Any]] = {}
        for pv in char_rec.get("profileVoice") or []:
            vid = pv.get("voId") or ""
            suf = vid[len(chr_id) + 1 :] if vid.startswith(chr_id + "_") else vid
            pv_by_suffix[suf] = pv

        char_voices: list[dict[str, str]] = []
        slots = CURATED_VOICE_SLOTS.get(cid, [])
        for slot_id, suffix in slots:
            pv = pv_by_suffix.get(suffix)
            if not pv:
                print(f"[warn] Missing profileVoice suffix '{suffix}' for {chr_id}")
                continue
            vo_id = pv["voId"]
            h32 = wwise_fnv1_32(vo_id)
            h32s = h32 - 0x100000000 if h32 >= 0x80000000 else h32
            dlg = audio_dialog.get(str(h32s)) or audio_dialog.get(str(h32))
            if not dlg or not dlg.get("path"):
                print(f"[warn] Missing AudioDialog path for {vo_id}")
                continue

            desc_id = (pv.get("voiceDesc") or {}).get("id", 0)
            text_zh = _clean_voice_subtitle(i18n_cn.get(desc_id, ""))
            text_en = _clean_voice_subtitle(i18n_en.get(desc_id, ""))
            tag_zh, tag_en = VOICE_SLOT_META[slot_id]

            for lang_code, wwise_folder, idx in lang_indices:
                ext_path = f"voice/{wwise_folder}/{dlg['path']}"
                eid = wwise_fnv1_64(ext_path)
                wem_bytes = idx.read_wem(eid)
                if not wem_bytes:
                    continue
                rel_mp3 = f"voices/{cid}/{slot_id}_{lang_code}.mp3"
                out_mp3 = out_dir / rel_mp3
                transcode_wem_to_mp3(ffmpeg, vgmstream, wem_bytes, out_mp3)
                if lang_code not in used_langs:
                    used_langs.append(lang_code)
                char_voices.append({
                    "id": slot_id,
                    "tagZh": tag_zh,
                    "tagEn": tag_en,
                    "textZh": text_zh,
                    "textEn": text_en,
                    "lang": lang_code,
                    "src": f"assets/media/{rel_mp3}",
                })
        voices_by_char[cid] = char_voices
        if char_voices:
            kb = sum((out_dir / v["src"].removeprefix("assets/media/")).stat().st_size for v in char_voices) / 1024.0
            print(f"[voice] Extracted {len(char_voices)} clips for '{cid}' ({kb:.0f} KB)")

    return _sort_voice_langs(used_langs), voices_by_char


# ---------------------------------------------------------------------------
# Main Extraction Pipeline
# ---------------------------------------------------------------------------

def _resolve_repo_root() -> Path:
    return Path(__file__).resolve().parents[2]


def _has_texture_deps() -> bool:
    try:
        import brotli  # noqa: F401
        import PIL  # noqa: F401
        import UnityPy  # noqa: F401
        return True
    except ImportError:
        return False


def main(argv: list[str] | None = None) -> int:
    parser = argparse.ArgumentParser(
        description="Extract official Arknights: Endfield 1.7.2 character art and looping videos."
    )
    parser.add_argument(
        "--client-dir",
        type=Path,
        default=Path(r"D:\ArknightsEndifieldClient_1.7.2"),
        help="Path to isolated Endfield 1.7.2 client root (must contain Endfield_Data).",
    )
    parser.add_argument(
        "--out-dir",
        type=Path,
        default=_resolve_repo_root() / "ef-server" / "src" / "Endfield.Launcher" / "Ui" / "assets" / "media",
        help="Destination media directory (default: Ui/assets/media).",
    )
    parser.add_argument(
        "--mode",
        choices=("curated", "all"),
        default="curated",
        help="curated = flagship Git LFS bundle (<25 MB); all = extract all 29 UI videos & 37 portraits.",
    )
    parser.add_argument(
        "--ffmpeg",
        type=str,
        default=None,
        help="Optional explicit path to ffmpeg executable.",
    )
    parser.add_argument(
        "--vgmstream",
        type=str,
        default=None,
        help="Optional explicit path to vgmstream-cli executable for Wwise Vorbis/Opus WEM decoding.",
    )
    parser.add_argument(
        "--include-voices",
        dest="include_voices",
        action="store_true",
        default=True,
        help="Extract official operator voice clips from Wwise :)xD PCKs (default: enabled).",
    )
    parser.add_argument(
        "--no-voices",
        dest="include_voices",
        action="store_false",
        help="Skip operator voice extraction and preserve any pre-bundled voice entries.",
    )
    parser.add_argument(
        "--voices-only",
        action="store_true",
        default=False,
        help="Extract official operator voices only and merge them into existing catalog.json.",
    )
    parser.add_argument(
        "--voice-langs",
        type=str,
        default=None,
        help="Comma-separated voice language codes to extract (e.g. cn,jp or all; default: cn,jp).",
    )
    args = parser.parse_args(argv)

    try:
        requested_voice_langs = parse_voice_langs(args.voice_langs)
    except ValueError as exc:
        parser.error(str(exc))

    data_root = args.client_dir.resolve() / "Endfield_Data"
    if not data_root.is_dir():
        print(f"[error] Endfield_Data not found under {args.client_dir}", file=sys.stderr)
        return 1

    ffmpeg = resolve_ffmpeg(args.ffmpeg)
    vgmstream = resolve_vgmstream(args.vgmstream)
    out_dir: Path = args.out_dir.resolve()
    out_dir.mkdir(parents=True, exist_ok=True)
    (out_dir / "characters").mkdir(exist_ok=True)
    (out_dir / "videos").mkdir(exist_ok=True)
    (out_dir / "scenes").mkdir(exist_ok=True)
    (out_dir / "voices").mkdir(exist_ok=True)

    print(f"[media] Client:    {args.client_dir.resolve()}")
    print(f"[media] Output:    {out_dir}")
    print(f"[media] Mode:      {'voices-only' if args.voices_only else args.mode}")
    print(f"[media] VoiceLang: {','.join(requested_voice_langs)}")
    print(f"[media] FFmpeg:    {ffmpeg}")
    print(f"[media] vgmstream: {vgmstream or '(not found)'}")

    catalog_path = out_dir / "catalog.json"
    existing_catalog: dict[str, Any] = {}
    if catalog_path.is_file():
        try:
            existing_catalog = json.loads(catalog_path.read_text(encoding="utf-8"))
        except Exception:
            existing_catalog = {}

    existing_voices_by_char: dict[str, list[dict[str, Any]]] = {
        str(old_ch.get("id") or ""): list(old_ch.get("voices") or [])
        for old_ch in (existing_catalog.get("characters") or [])
        if isinstance(old_ch, dict) and old_ch.get("id")
    }

    if args.voices_only:
        if not existing_catalog.get("characters"):
            print(f"[error] --voices-only requires an existing {catalog_path}", file=sys.stderr)
            return 1
        extracted_langs, voices_by_char = extract_curated_voices(
            data_root,
            out_dir,
            ffmpeg,
            vgmstream,
            target_langs=requested_voice_langs,
        )
        if not extracted_langs:
            print("[error] No voices extracted (check audio VFS packs and vgmstream-cli).", file=sys.stderr)
            return 1
        updated_chars: list[dict[str, Any]] = []
        merged_lang_set: set[str] = set()
        for ch_entry in existing_catalog["characters"]:
            cid = ch_entry.get("id", "")
            merged = dict(ch_entry)
            merged_voices = _merge_character_voices(
                cid=cid,
                existing_voices=existing_voices_by_char.get(cid),
                extracted_voices=voices_by_char.get(cid),
                out_dir=out_dir,
            )
            if merged_voices:
                merged["voices"] = merged_voices
                merged_lang_set.update(v["lang"] for v in merged_voices if v.get("lang"))
            updated_chars.append(merged)
        final_voice_langs = _sort_voice_langs(merged_lang_set)
        out_catalog: dict[str, Any] = {
            "version": existing_catalog.get("version", 1),
            "defaultCharacterId": existing_catalog.get("defaultCharacterId", "pelica"),
            "defaultSceneId": existing_catalog.get("defaultSceneId", "dijiang_orbit"),
            "voiceLangs": final_voice_langs,
            "characters": updated_chars,
            "scenes": existing_catalog.get("scenes", []),
        }
        catalog_path.write_text(json.dumps(out_catalog, ensure_ascii=False, indent=2) + "\n", encoding="utf-8")
        voice_files = list((out_dir / "voices").rglob("*.mp3"))
        voice_bytes = sum(p.stat().st_size for p in voice_files)
        total_catalog_voices = sum(len(c.get("voices") or []) for c in updated_chars)
        print(
            f"[done] Updated {catalog_path.name} with {total_catalog_voices} catalog voice entries "
            f"({len(voice_files)} mp3 files on disk, extracted={extracted_langs}, "
            f"langs={final_voice_langs}, {voice_bytes / 1024 / 1024:.2f} MB)."
        )
        return 0

    # ------------------------------------------------------------------
    # Step 1: Extract Official Looping Videos from VFS 55FC21C6
    # ------------------------------------------------------------------
    vb_vid = EndfieldVfsBlock(data_root, VFS_BLOCK_VIDEO)
    print(f"[video] Loaded VFS block {VFS_BLOCK_VIDEO} ({vb_vid.block_name}, {len(vb_vid.entries)} videos)")

    scenes_catalog: list[dict[str, Any]] = []

    for sc in CURATED_VIDEO_SCENES:
        usm_path = sc["usm"]
        if usm_path not in vb_vid.entries:
            print(f"[warn] Missing USM {usm_path}, skipping scene {sc['id']}")
            continue
        out_webm = out_dir / sc["outVideo"]
        out_poster = out_dir / sc["outPoster"]
        print(f"[video] Encoding scene '{sc['id']}' from {Path(usm_path).name} ...")
        encode_scene_webm(
            ffmpeg=ffmpeg,
            usm_bytes=vb_vid.read_file(usm_path),
            out_webm=out_webm,
            out_poster=out_poster,
            ss=sc["ss"],
            duration=sc["duration"],
            crop=sc["crop"],
            pingpong=sc["pingpong"],
            crf=sc["crf"],
            poster_time=sc["posterTime"],
        )
        print(
            f"        -> {sc['outVideo']} ({out_webm.stat().st_size / 1024 / 1024:.2f} MB), "
            f"{sc['outPoster']} ({out_poster.stat().st_size / 1024:.0f} KB)"
        )
        scenes_catalog.append({
            "id": sc["id"],
            "name": sc["name"],
            "enName": sc["enName"],
            "type": "video",
            "src": f"assets/media/{sc['outVideo']}",
            "poster": f"assets/media/{sc['outPoster']}",
            "glassTone": sc["glassTone"],
            "taglineZh": sc["taglineZh"],
            "taglineEn": sc["taglineEn"],
        })

    # Extract flagship operator showcase videos (or all 29 UI videos in --mode all)
    extracted_char_videos: dict[str, str] = {}
    for ch in CURATED_CHARACTERS:
        usm_path = ch.get("snapshotUsm") or ""
        if usm_path and usm_path in vb_vid.entries:
            rel_vid = f"videos/{ch['id']}.webm"
            out_webm = out_dir / rel_vid
            remux_snapshot_webm(ffmpeg, vb_vid.read_file(usm_path), out_webm)
            extracted_char_videos[ch["id"]] = f"assets/media/{rel_vid}"
            print(f"[video] Remuxed operator '{ch['id']}' -> {rel_vid} ({out_webm.stat().st_size / 1024:.0f} KB)")

    if args.mode == "all":
        extra_ui_dir = out_dir / "videos" / "ui_all"
        extra_ui_dir.mkdir(parents=True, exist_ok=True)
        ui_usms = sorted(fn for fn in vb_vid.entries if fn.startswith("Data/Video/PC/UI/"))
        print(f"[video] --mode all: remuxing all {len(ui_usms)} UI videos into videos/ui_all/ ...")
        for fn in ui_usms:
            stem = Path(fn).stem
            target = extra_ui_dir / f"{stem}.webm"
            remux_snapshot_webm(ffmpeg, vb_vid.read_file(fn), target)
        print(f"[video] Extracted all {len(ui_usms)} UI videos.")

    # ------------------------------------------------------------------
    # Step 2: Extract Official Transparent 2D Character Art & Static Scenes
    # ------------------------------------------------------------------
    tex_ready = _has_texture_deps()
    assets_map: dict[str, str] = {}
    vb_main: EndfieldVfsBlock | None = None
    vb_init: EndfieldVfsBlock | None = None

    if tex_ready:
        print("[art] Parsing manifest.hgmmap for Texture2D bundles...")
        assets_map = parse_bundle_manifest(
            data_root,
            wanted_prefixes=(
                "assets/beyond/dynamicassets/gameplay/ui/sprites/characterportrait/",
                "assets/beyond/dynamicassets/gameplay/ui/sprites/charremoteicon700/",
                "assets/beyond/dynamicassets/gameplay/ui/sprites/loading/",
            ),
        )
        vb_main = EndfieldVfsBlock(data_root, VFS_BLOCK_BUNDLE)
        vb_init = EndfieldVfsBlock(data_root, VFS_BLOCK_INIT_BUNDLE)
        print(f"[art] Indexed {len(assets_map)} UI portrait/backdrop assets.")
    else:
        print(
            "[warn] Optional packages (brotli, UnityPy, Pillow) not installed in this Python environment.\n"
            "       Videos were extracted cleanly; pre-bundled portraits/scenes will be preserved.\n"
            "       Install with: pip install brotli UnityPy Pillow"
        )

    # Static 16:9 scenic wallpapers
    for st in CURATED_STATIC_SCENES:
        out_img = out_dir / st["outImage"]
        if tex_ready and vb_main and vb_init:
            bname = assets_map.get(st["assetPath"].lower())
            if bname:
                img = _decode_texture2d(vb_main, vb_init, bname)
                w, h = save_scenic_wallpaper_webp(img, out_img)
                print(
                    f"[art] Saved static scene '{st['id']}' -> {st['outImage']} "
                    f"({w}x{h}, {out_img.stat().st_size / 1024:.0f} KB)"
                )
        if out_img.is_file():
            scenes_catalog.append({
                "id": st["id"],
                "name": st["name"],
                "enName": st["enName"],
                "type": "image",
                "src": f"assets/media/{st['outImage']}",
                "poster": f"assets/media/{st['outImage']}",
                "glassTone": st["glassTone"],
                "taglineZh": st["taglineZh"],
                "taglineEn": st["taglineEn"],
            })

    # Official transparent character portraits + close-up thumbnails
    characters_catalog: list[dict[str, Any]] = []
    for ch in CURATED_CHARACTERS:
        cid = ch["id"]
        chr_id = ch["chrId"]
        rel_portrait = f"characters/{cid}.webp"
        rel_thumb = f"characters/{cid}_thumb.webp"
        out_portrait = out_dir / rel_portrait
        out_thumb = out_dir / rel_thumb

        if tex_ready and vb_main and vb_init:
            p_asset = f"assets/beyond/dynamicassets/gameplay/ui/sprites/characterportrait/{chr_id}.png"
            t_asset = f"assets/beyond/dynamicassets/gameplay/ui/sprites/charremoteicon700/icon_{chr_id}.png"
            b_port = assets_map.get(p_asset)
            b_thumb = assets_map.get(t_asset)
            if b_port:
                img = _decode_texture2d(vb_main, vb_init, b_port)
                w, h, alpha_ratio = save_character_portrait_webp(img, out_portrait)
                print(
                    f"[art] Saved portrait '{cid}' -> {rel_portrait} "
                    f"({w}x{h}, alpha={alpha_ratio:.0%}, {out_portrait.stat().st_size / 1024:.0f} KB)"
                )
            if b_thumb:
                t_img = _decode_texture2d(vb_main, vb_init, b_thumb)
                tw, th = save_character_thumb_webp(t_img, out_thumb)
                print(
                    f"[art] Saved thumb    '{cid}' -> {rel_thumb} "
                    f"({tw}x{th}, {out_thumb.stat().st_size / 1024:.0f} KB)"
                )

        if out_portrait.is_file():
            entry: dict[str, Any] = {
                "id": cid,
                "name": ch["name"],
                "enName": ch["enName"],
                "title": ch["title"],
                "enTitle": ch["enTitle"],
                "rarity": ch["rarity"],
                "accent": ch["accent"],
                "portrait": f"assets/media/{rel_portrait}",
                "thumb": f"assets/media/{rel_thumb}" if out_thumb.is_file() else f"assets/media/{rel_portrait}",
                "video": extracted_char_videos.get(cid, ""),
                "anchor": ch["anchor"],
                "quotesZh": ch["quotesZh"],
                "quotesEn": ch["quotesEn"],
            }
            characters_catalog.append(entry)

    # In --mode all, also extract remaining non-curated character portraits locally
    if args.mode == "all" and tex_ready and vb_main and vb_init:
        known_chr_ids = {c["chrId"] for c in CURATED_CHARACTERS}
        extra_dir = out_dir / "characters" / "all"
        extra_dir.mkdir(parents=True, exist_ok=True)
        extra_portraits = sorted(
            (ap, bn)
            for ap, bn in assets_map.items()
            if "/sprites/characterportrait/" in ap and ap.endswith(".png")
        )
        count = 0
        for ap, bn in extra_portraits:
            chr_id = Path(ap).stem
            if chr_id in known_chr_ids:
                continue
            img = _decode_texture2d(vb_main, vb_init, bn)
            save_character_portrait_webp(img, extra_dir / f"{chr_id}.webp")
            count += 1
        print(f"[art] --mode all: extracted {count} additional portraits into characters/all/.")

    # ------------------------------------------------------------------
    # Step 3: Extract Curated Official Operator Voices (Optional)
    # ------------------------------------------------------------------
    voices_by_char: dict[str, list[dict[str, str]]] = {}
    if args.include_voices:
        _, voices_by_char = extract_curated_voices(
            data_root,
            out_dir,
            ffmpeg,
            vgmstream,
            target_langs=requested_voice_langs,
        )

    merged_lang_set: set[str] = set()
    for entry in characters_catalog:
        cid = entry["id"]
        merged_voices = _merge_character_voices(
            cid=cid,
            existing_voices=existing_voices_by_char.get(cid),
            extracted_voices=voices_by_char.get(cid),
            out_dir=out_dir,
        )
        if merged_voices:
            entry["voices"] = merged_voices
            merged_lang_set.update(v["lang"] for v in merged_voices if v.get("lang"))
    voice_langs = _sort_voice_langs(merged_lang_set)

    # ------------------------------------------------------------------
    # Step 4: Write catalog.json
    # ------------------------------------------------------------------
    catalog: dict[str, Any] = {
        "version": 1,
        "defaultCharacterId": "pelica" if any(c["id"] == "pelica" for c in characters_catalog) else (
            characters_catalog[0]["id"] if characters_catalog else ""
        ),
        "defaultSceneId": "dijiang_orbit" if any(s["id"] == "dijiang_orbit" for s in scenes_catalog) else (
            scenes_catalog[0]["id"] if scenes_catalog else ""
        ),
    }
    if voice_langs:
        catalog["voiceLangs"] = voice_langs
    catalog["characters"] = characters_catalog
    catalog["scenes"] = scenes_catalog
    catalog_path.write_text(json.dumps(catalog, ensure_ascii=False, indent=2) + "\n", encoding="utf-8")

    total_bytes = sum(p.stat().st_size for p in out_dir.rglob("*") if p.is_file())
    total_voices = sum(len(c.get("voices") or []) for c in characters_catalog)
    print(
        f"[done] Wrote {catalog_path.name}: {len(characters_catalog)} characters, "
        f"{len(scenes_catalog)} scenes, {len(extracted_char_videos)} operator videos, "
        f"{total_voices} voices ({voice_langs}) | "
        f"Total footprint: {total_bytes / 1024 / 1024:.2f} MB"
    )
    return 0


if __name__ == "__main__":
    raise SystemExit(main())
