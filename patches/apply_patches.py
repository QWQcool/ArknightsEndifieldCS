# -*- coding: utf-8 -*-
"""Idempotently apply, check, or reset local compatibility and feature patches.

This mirrors the patch workflow in ArknightsCS while keeping the LR/S (server/)
and LR/C (client/) submodules clean for upstream PR contributions.

Usage:
    python patches/apply_patches.py          # apply all registered patches
    python patches/apply_patches.py --check  # verify patch state (exit 0/1)
    python patches/apply_patches.py --reset  # revert submodule edits & patch files
"""
from __future__ import annotations

import argparse
import subprocess
import sys
from dataclasses import dataclass, field
from pathlib import Path
from typing import Callable

ROOT = Path(__file__).resolve().parent.parent
SERVER = ROOT / "server"
CLIENT = ROOT / "client"

CLIENT_EXPORTS_FILE = CLIENT / "src" / "proxy_exports.zig"
CLIENT_ROOT_FILE = CLIENT / "src" / "root.zig"

LOGOUT_AND_REMOVE_MARKER = b"pub export fn HgSdkLogOutAndRemove("
CN_CDN_MARKER = b"beyond.hycdn.cn"
FILE_LOG_SAFE_INIT_MARKER = b"lrc.log"


@dataclass(frozen=True)
class PatchSpec:
    name: str
    target: str  # "server" or "client"
    check: Callable[[], bool]
    apply: Callable[[], str]
    created_files: list[Path] = field(default_factory=list)


def _detect_nl(raw: bytes) -> bytes:
    return b"\r\n" if b"\r\n" in raw else b"\n"


def _replace_once(raw: bytes, old: bytes, new: bytes, label: str) -> bytes:
    if old not in raw:
        raise SystemExit(
            f"Could not match expected block ({label}) in {CLIENT_ROOT_FILE}. "
            "Upstream LR/C may have changed; please inspect manually."
        )
    return raw.replace(old, new, 1)


def _check_cn_hgsdk_logout_and_remove() -> bool:
    raw = CLIENT_EXPORTS_FILE.read_bytes()
    return LOGOUT_AND_REMOVE_MARKER in raw


def _apply_cn_hgsdk_logout_and_remove() -> str:
    raw = CLIENT_EXPORTS_FILE.read_bytes()
    if LOGOUT_AND_REMOVE_MARKER in raw:
        return "already applied"

    nl = _detect_nl(raw)
    addition = nl.join(
        [
            b"",
            b"pub export fn HgSdkLogOutAndRemove() callconv(.c) u32 {",
            b"    return 0;",
            b"}",
            b"",
        ]
    )
    prefix = raw if raw.endswith(nl) else raw + nl
    CLIENT_EXPORTS_FILE.write_bytes(prefix + addition)
    return "appended HgSdkLogOutAndRemove export"


def _check_cn_cdn_passthrough() -> bool:
    raw = CLIENT_ROOT_FILE.read_bytes()
    return CN_CDN_MARKER in raw


def _apply_cn_cdn_passthrough() -> str:
    raw = CLIENT_ROOT_FILE.read_bytes()
    if CN_CDN_MARKER in raw:
        return "already applied"

    nl = _detect_nl(raw)
    old_line = b'if (std.mem.containsAtLeast(u8, url, 1, "beyond.hg-cdn.com")) {'
    new_block = nl.join(
        [
            b'if (std.mem.containsAtLeast(u8, url, 1, "beyond.hg-cdn.com") or',
            b'            std.mem.containsAtLeast(u8, url, 1, "beyond.hycdn.cn"))',
            b"        {",
        ]
    )
    raw = _replace_once(raw, old_line, new_block, "WebRequestPatch CDN check")
    CLIENT_ROOT_FILE.write_bytes(raw)
    return "added beyond.hycdn.cn CDN passthrough"


def _check_lrc_file_log_and_safe_init() -> bool:
    raw = CLIENT_ROOT_FILE.read_bytes()
    return FILE_LOG_SAFE_INIT_MARKER in raw


def _apply_lrc_file_log_and_safe_init() -> str:
    raw = CLIENT_ROOT_FILE.read_bytes()
    if FILE_LOG_SAFE_INIT_MARKER in raw:
        return "already applied"

    nl = _detect_nl(raw)

    def j(lines: list[bytes]) -> bytes:
        return nl.join(lines)

    # 1. Step markers and non-panicking error handling in onAttach()
    old_attach_tail = j(
        [
            b"    WebRequestPatch.init();",
            b"    LoginEncryptPatch.init();",
            b"    SloppyRSAPatch.init() catch |err| {",
            b'        die("RSA patch failed: {t}", .{err});',
            b"    };",
            b"    DitherPatch.init();",
            b"    GoonCameraPatch.init() catch |err| {",
            b'        log.err("Goon Camera patch failed: {t}", .{err});',
            b"    };",
        ]
    )
    new_attach_tail = j(
        [
            b'    log.info("step: WebRequestPatch", .{});',
            b"    WebRequestPatch.init() catch |err| {",
            b'        log.err("WebRequestPatch failed: {t}", .{err});',
            b"        return;",
            b"    };",
            b'    log.info("step: LoginEncryptPatch", .{});',
            b"    LoginEncryptPatch.init() catch |err| {",
            b'        log.err("LoginEncryptPatch failed: {t}", .{err});',
            b"        return;",
            b"    };",
            b'    log.info("step: SloppyRSAPatch", .{});',
            b"    SloppyRSAPatch.init() catch |err| {",
            b'        log.err("SloppyRSAPatch failed: {t}", .{err});',
            b"        return;",
            b"    };",
            b'    log.info("step: DitherPatch", .{});',
            b"    DitherPatch.init() catch |err| {",
            b'        log.warn("DitherPatch skipped: {t}", .{err});',
            b"    };",
            b'    log.info("step: GoonCameraPatch", .{});',
            b"    GoonCameraPatch.init() catch |err| {",
            b'        log.warn("GoonCameraPatch skipped: {t}", .{err});',
            b"    };",
        ]
    )
    raw = _replace_once(raw, old_attach_tail, new_attach_tail, "onAttach patch calls")

    old_bypass_call = j(
        [
            b"    LauncherCheckBypassPatch.install() catch |err| {",
            b'        die("error loading launcher check bypass: {t}", .{err});',
            b"    };",
        ]
    )
    new_bypass_call = j(
        [
            b'    log.info("step: LauncherCheckBypass", .{});',
            b"    LauncherCheckBypassPatch.install() catch |err| {",
            b'        log.warn("LauncherCheckBypass skipped: {t}", .{err});',
            b"    };",
        ]
    )
    raw = _replace_once(raw, old_bypass_call, new_bypass_call, "LauncherCheckBypass call")

    old_il2cpp_link = b"    il2cpp = Il2cpp.link(@ptrFromInt(base)) catch |err| {"
    new_il2cpp_link = j(
        [
            b'    log.info("step: Il2cpp.link", .{});',
            b"    il2cpp = Il2cpp.link(@ptrFromInt(base)) catch |err| {",
        ]
    )
    raw = _replace_once(raw, old_il2cpp_link, new_il2cpp_link, "Il2cpp.link step marker")

    # 2. Safe IL2CPP lookups in SloppyRSAPatch
    old_srsa = j(
        [
            b'        const network_image = il2cpp.assembly_get_image(il2cpp.domain_assembly_open(domain, "Network.Beyond.dll").?);',
            b'        const hgnetsession = il2cpp.class_from_name(network_image, "Beyond.Network", "HGNetSession").?;',
            b"",
            b'        const internalReadMessageInSessionThread = il2cpp.class_get_method_from_name(hgnetsession, "_ReadMessageInSessionThread", 3).?;',
            b'        const internalWriteMessageInSessionThread = il2cpp.class_get_method_from_name(hgnetsession, "_WriteMessageInSessionThread", 3).?;',
        ]
    )
    new_srsa = j(
        [
            b'        const network_asm = il2cpp.domain_assembly_open(domain, "Network.Beyond.dll") orelse return error.SymbolNotFound;',
            b"        const network_image = il2cpp.assembly_get_image(network_asm);",
            b'        const hgnetsession = il2cpp.class_from_name(network_image, "Beyond.Network", "HGNetSession") orelse return error.SymbolNotFound;',
            b"",
            b'        const internalReadMessageInSessionThread = il2cpp.class_get_method_from_name(hgnetsession, "_ReadMessageInSessionThread", 3) orelse return error.SymbolNotFound;',
            b'        const internalWriteMessageInSessionThread = il2cpp.class_get_method_from_name(hgnetsession, "_WriteMessageInSessionThread", 3) orelse return error.SymbolNotFound;',
        ]
    )
    raw = _replace_once(raw, old_srsa, new_srsa, "SloppyRSAPatch.init")

    # 3. Safe IL2CPP lookups in WebRequestPatch
    old_uwr = j(
        [
            b"    pub fn init() void {",
            b'        const uwr_module = il2cpp.assembly_get_image(il2cpp.domain_assembly_open(domain, "UnityEngine.UnityWebRequestModule.dll").?);',
            b'        const web_request_utils = il2cpp.class_from_name(uwr_module, "UnityEngineInternal", "WebRequestUtils").?;',
            b'        const unity_web_request = il2cpp.class_from_name(uwr_module, "UnityEngine.Networking", "UnityWebRequest").?;',
            b"",
            b'        const make_initial_url = il2cpp.class_get_method_from_name(web_request_utils, "MakeInitialUrl", 2).?;',
            b'        const internal_set_url = il2cpp.class_get_method_from_name(unity_web_request, "InternalSetUrl", 1).?;',
            b'        const set_url = il2cpp.class_get_method_from_name(unity_web_request, "set_url", 1).?;',
        ]
    )
    new_uwr = j(
        [
            b"    pub fn init() !void {",
            b'        const uwr_asm = il2cpp.domain_assembly_open(domain, "UnityEngine.UnityWebRequestModule.dll") orelse return error.SymbolNotFound;',
            b"        const uwr_module = il2cpp.assembly_get_image(uwr_asm);",
            b'        const web_request_utils = il2cpp.class_from_name(uwr_module, "UnityEngineInternal", "WebRequestUtils") orelse return error.SymbolNotFound;',
            b'        const unity_web_request = il2cpp.class_from_name(uwr_module, "UnityEngine.Networking", "UnityWebRequest") orelse return error.SymbolNotFound;',
            b"",
            b'        const make_initial_url = il2cpp.class_get_method_from_name(web_request_utils, "MakeInitialUrl", 2) orelse return error.SymbolNotFound;',
            b'        const internal_set_url = il2cpp.class_get_method_from_name(unity_web_request, "InternalSetUrl", 1) orelse return error.SymbolNotFound;',
            b'        const set_url = il2cpp.class_get_method_from_name(unity_web_request, "set_url", 1) orelse return error.SymbolNotFound;',
        ]
    )
    raw = _replace_once(raw, old_uwr, new_uwr, "WebRequestPatch.init")

    # 4. Safe IL2CPP lookups in LoginEncryptPatch
    old_login = j(
        [
            b"    pub fn init() void {",
            b'        const network_image = il2cpp.assembly_get_image(il2cpp.domain_assembly_open(domain, "Network.Beyond.dll").?);',
            b'        const hgnetsession = il2cpp.class_from_name(network_image, "Beyond.Network", "HGNetSession").?;',
            b"",
            b'        const handleLoginEncryp = il2cpp.class_get_method_from_name(hgnetsession, "_HandleLoginEncryp", 2).?;',
        ]
    )
    new_login = j(
        [
            b"    pub fn init() !void {",
            b'        const network_asm = il2cpp.domain_assembly_open(domain, "Network.Beyond.dll") orelse return error.SymbolNotFound;',
            b"        const network_image = il2cpp.assembly_get_image(network_asm);",
            b'        const hgnetsession = il2cpp.class_from_name(network_image, "Beyond.Network", "HGNetSession") orelse return error.SymbolNotFound;',
            b"",
            b'        const handleLoginEncryp = il2cpp.class_get_method_from_name(hgnetsession, "_HandleLoginEncryp", 2) orelse return error.SymbolNotFound;',
        ]
    )
    raw = _replace_once(raw, old_login, new_login, "LoginEncryptPatch.init")

    # 5. Safe IL2CPP lookups in DitherPatch
    old_dither = j(
        [
            b"    pub fn init() void {",
            b'        const gameplay_module = il2cpp.assembly_get_image(il2cpp.domain_assembly_open(domain, "Gameplay.Beyond.dll").?);',
            b'        const camera_mono = il2cpp.class_from_name(gameplay_module, "Beyond.Gameplay.View", "CameraMono").?;',
            b'        const process_pitch = il2cpp.class_get_method_from_name(camera_mono, "_ProcessDitherByPitch", 0).?;',
            b'        force_clear = @ptrFromInt(il2cpp.class_get_method_from_name(camera_mono, "ForceClearDither", 0).?.address);',
        ]
    )
    new_dither = j(
        [
            b"    pub fn init() !void {",
            b'        const gameplay_asm = il2cpp.domain_assembly_open(domain, "Gameplay.Beyond.dll") orelse return error.SymbolNotFound;',
            b"        const gameplay_module = il2cpp.assembly_get_image(gameplay_asm);",
            b'        const camera_mono = il2cpp.class_from_name(gameplay_module, "Beyond.Gameplay.View", "CameraMono") orelse return error.SymbolNotFound;',
            b'        const process_pitch = il2cpp.class_get_method_from_name(camera_mono, "_ProcessDitherByPitch", 0) orelse return error.SymbolNotFound;',
            b'        const force_clear_method = il2cpp.class_get_method_from_name(camera_mono, "ForceClearDither", 0) orelse return error.SymbolNotFound;',
            b"        force_clear = @ptrFromInt(force_clear_method.address);",
        ]
    )
    raw = _replace_once(raw, old_dither, new_dither, "DitherPatch.init")

    # 6. Safe IL2CPP lookups in GoonCameraPatch
    old_goon = j(
        [
            b'        const common_beyond = il2cpp.assembly_get_image(il2cpp.domain_assembly_open(domain, "Common.Beyond.dll").?);',
            b"",
            b'        const tm_class = il2cpp.class_from_name(common_beyond, "Beyond", "TimeManager").?;',
            b"        time_manager_instance = getTimeManagerInstance(tm_class).?;",
            b"",
            b'        const start_method = il2cpp.class_get_method_from_name(tm_class, "StartChangeTimeScale", 3).?;',
            b'        const stop_method = il2cpp.class_get_method_from_name(tm_class, "StopChangeTimeScale", 1).?;',
            b"",
            b"        StartChangeTimeScale = @ptrFromInt(start_method.address);",
            b"        StopChangeTimeScale = @ptrFromInt(stop_method.address);",
            b"",
            b'        const gameplay_beyond = il2cpp.assembly_get_image(il2cpp.domain_assembly_open(domain, "Gameplay.Beyond.dll").?);',
            b"",
            b'        const snapshot_class = il2cpp.class_from_name(gameplay_beyond, "Beyond.Gameplay", "SnapshotSystem").?;',
            b'        const open_method = il2cpp.class_get_method_from_name(snapshot_class, "OpenSnapshotMode", 2).?;',
            b'        const close_method = il2cpp.class_get_method_from_name(snapshot_class, "CloseSnapshotMode", 1).?;',
        ]
    )
    new_goon = j(
        [
            b'        const common_asm = il2cpp.domain_assembly_open(domain, "Common.Beyond.dll") orelse return error.SymbolNotFound;',
            b"        const common_beyond = il2cpp.assembly_get_image(common_asm);",
            b"",
            b'        const tm_class = il2cpp.class_from_name(common_beyond, "Beyond", "TimeManager") orelse return error.SymbolNotFound;',
            b"        time_manager_instance = getTimeManagerInstance(tm_class) orelse return error.TimeManagerNotReady;",
            b"",
            b'        const start_method = il2cpp.class_get_method_from_name(tm_class, "StartChangeTimeScale", 3) orelse return error.SymbolNotFound;',
            b'        const stop_method = il2cpp.class_get_method_from_name(tm_class, "StopChangeTimeScale", 1) orelse return error.SymbolNotFound;',
            b"",
            b"        StartChangeTimeScale = @ptrFromInt(start_method.address);",
            b"        StopChangeTimeScale = @ptrFromInt(stop_method.address);",
            b"",
            b'        const gameplay_asm = il2cpp.domain_assembly_open(domain, "Gameplay.Beyond.dll") orelse return error.SymbolNotFound;',
            b"        const gameplay_beyond = il2cpp.assembly_get_image(gameplay_asm);",
            b"",
            b'        const snapshot_class = il2cpp.class_from_name(gameplay_beyond, "Beyond.Gameplay", "SnapshotSystem") orelse return error.SymbolNotFound;',
            b'        const open_method = il2cpp.class_get_method_from_name(snapshot_class, "OpenSnapshotMode", 2) orelse return error.SymbolNotFound;',
            b'        const close_method = il2cpp.class_get_method_from_name(snapshot_class, "CloseSnapshotMode", 1) orelse return error.SymbolNotFound;',
        ]
    )
    raw = _replace_once(raw, old_goon, new_goon, "GoonCameraPatch.init")

    old_tm_parent = b"        const parent: Il2cpp.Class = il2cpp.class_get_parent(tm_class).?;"
    new_tm_parent = b"        const parent: Il2cpp.Class = il2cpp.class_get_parent(tm_class) orelse return null;"
    raw = _replace_once(raw, old_tm_parent, new_tm_parent, "GoonCameraPatch.getTimeManagerInstance")

    # 7. Win32 file-append helpers + mirror colorlessLog() and die() to lrc.log
    old_close_handle = b"extern \"kernel32\" fn CloseHandle(h: windows.HANDLE) callconv(.winapi) windows.BOOL;"
    new_file_helpers = j(
        [
            b'extern "kernel32" fn CloseHandle(h: windows.HANDLE) callconv(.winapi) windows.BOOL;',
            b'extern "kernel32" fn CreateFileA(',
            b"    lpFileName: [*:0]const u8,",
            b"    dwDesiredAccess: windows.DWORD,",
            b"    dwShareMode: windows.DWORD,",
            b"    lpSecurityAttributes: ?*anyopaque,",
            b"    dwCreationDisposition: windows.DWORD,",
            b"    dwFlagsAndAttributes: windows.DWORD,",
            b"    hTemplateFile: ?windows.HANDLE,",
            b") callconv(.winapi) windows.HANDLE;",
            b'extern "kernel32" fn WriteFile(',
            b"    hFile: windows.HANDLE,",
            b"    lpBuffer: [*]const u8,",
            b"    nNumberOfBytesToWrite: windows.DWORD,",
            b"    lpNumberOfBytesWritten: ?*windows.DWORD,",
            b"    lpOverlapped: ?*anyopaque,",
            b") callconv(.winapi) windows.BOOL;",
            b"",
            b"const FILE_APPEND_DATA: windows.DWORD = 0x00000004;",
            b"const FILE_SHARE_RW: windows.DWORD = 0x00000003;",
            b"const OPEN_ALWAYS: windows.DWORD = 4;",
            b"const FILE_ATTRIBUTE_NORMAL: windows.DWORD = 0x00000080;",
            b"",
            b"fn appendLogFile(bytes: []const u8) void {",
            b'    const h = CreateFileA("lrc.log", FILE_APPEND_DATA, FILE_SHARE_RW, null, OPEN_ALWAYS, FILE_ATTRIBUTE_NORMAL, null);',
            b"    if (h == windows.INVALID_HANDLE_VALUE) return;",
            b"    defer _ = CloseHandle(h);",
            b"    var written: windows.DWORD = 0;",
            b"    _ = WriteFile(h, bytes.ptr, @intCast(bytes.len), &written, null);",
            b"}",
            b"",
            b"fn logFileFmt(comptime fmt: []const u8, args: anytype) void {",
            b"    var buf: [1024]u8 = undefined;",
            b"    const msg = std.fmt.bufPrint(&buf, fmt, args) catch return;",
            b"    appendLogFile(msg);",
            b"}",
        ]
    )
    raw = _replace_once(raw, old_close_handle, new_file_helpers, "CloseHandle extern")

    old_log_fn = j(
        [
            b"    stderr.mode = .no_color;",
            b"    return std.log.defaultLogFileTerminal(level, scope, format, args, stderr) catch {};",
            b"}",
        ]
    )
    new_log_fn = j(
        [
            b'    const prefix = "[" ++ @tagName(level) ++ "](" ++ @tagName(scope) ++ "): ";',
            b'    logFileFmt(prefix ++ format ++ "\\r\\n", args);',
            b"    stderr.mode = .no_color;",
            b"    return std.log.defaultLogFileTerminal(level, scope, format, args, stderr) catch {};",
            b"}",
        ]
    )
    raw = _replace_once(raw, old_log_fn, new_log_fn, "colorlessLog")

    old_die_msg = b'        _ = MessageBoxA('
    new_die_msg = j(
        [
            b'        logFileFmt("[FATAL]: {s}\\r\\n", .{message});',
            b"        _ = MessageBoxA(",
        ]
    )
    raw = _replace_once(raw, old_die_msg, new_die_msg, "die log mirror")

    CLIENT_ROOT_FILE.write_bytes(raw)
    return "added lrc.log mirror and safe non-panicking IL2CPP init"


PATCHES: list[PatchSpec] = [
    PatchSpec(
        name="cn_hgsdk_logout_and_remove",
        target="client",
        check=_check_cn_hgsdk_logout_and_remove,
        apply=_apply_cn_hgsdk_logout_and_remove,
    ),
    PatchSpec(
        name="cn_cdn_passthrough",
        target="client",
        check=_check_cn_cdn_passthrough,
        apply=_apply_cn_cdn_passthrough,
    ),
    PatchSpec(
        name="lrc_file_log_and_safe_init",
        target="client",
        check=_check_lrc_file_log_and_safe_init,
        apply=_apply_lrc_file_log_and_safe_init,
    ),
]


def ensure_submodules() -> None:
    missing = [
        name
        for name, marker in [
            ("server", SERVER / "build.zig"),
            ("client", CLIENT / "build.zig"),
        ]
        if not marker.is_file()
    ]
    if missing:
        raise SystemExit(
            f"Missing submodule files ({', '.join(missing)}). "
            "Run: git submodule update --init --recursive"
        )


def run_git_checkout(repo_dir: Path) -> None:
    result = subprocess.run(
        ["git", "-C", str(repo_dir), "checkout", "--", "."],
        capture_output=True,
        text=True,
        check=False,
    )
    if result.returncode != 0:
        detail = result.stderr.strip() or result.stdout.strip() or "unknown error"
        raise SystemExit(f"git checkout -- . failed in {repo_dir}: {detail}")


def cmd_apply() -> int:
    ensure_submodules()
    if not PATCHES:
        print("[apply_patches] No local patches registered (using clean upstream LR/S & LR/C).")
        return 0

    for patch in PATCHES:
        if patch.check():
            print(f"[skip] {patch.name}: already applied")
            continue
        status = patch.apply()
        print(f"[ok]   {patch.name}: {status}")
    return 0


def cmd_check() -> int:
    ensure_submodules()
    if not PATCHES:
        print("[apply_patches] OK: 0 local patches registered (clean upstream LR/S & LR/C).")
        return 0

    all_ok = True
    for patch in PATCHES:
        ok = patch.check()
        print(f"[{'ok' if ok else 'missing'}] {patch.name}")
        if not ok:
            all_ok = False
    return 0 if all_ok else 1


def cmd_reset() -> int:
    ensure_submodules()
    for patch in PATCHES:
        for file_path in patch.created_files:
            if file_path.is_file():
                file_path.unlink()
                print(f"[removed] {file_path}")

    run_git_checkout(SERVER)
    run_git_checkout(CLIENT)
    print("[apply_patches] Reset server/ and client/ working trees.")
    return 0


def main() -> int:
    parser = argparse.ArgumentParser(description="Manage local patches for ArknightsEndfieldCS.")
    mode = parser.add_mutually_exclusive_group()
    mode.add_argument("--check", action="store_true", help="Check whether all patches are applied.")
    mode.add_argument("--reset", action="store_true", help="Revert submodule edits and remove patch-created files.")
    args = parser.parse_args()

    if args.check:
        return cmd_check()
    if args.reset:
        return cmd_reset()
    return cmd_apply()


if __name__ == "__main__":
    sys.exit(main())
