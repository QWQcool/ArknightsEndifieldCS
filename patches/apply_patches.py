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
OPTIONAL_OVERLAY_MARKER = b"tryLoadOptionalOverlay"
OPTIONAL_OVERLAY_D3D11_GUARD_MARKER = b"d3d11.dll (3DMigoto/EFMI) detected"
TRAINER_BRIDGE_MARKER = b"TrainerBridge.init("
DITHER_DELEGATE_MARKER = b"DitherPatch delegated to TrainerBridge"
CLIENT_TRAINER_BRIDGE_FILE = CLIENT / "src" / "trainer_bridge.zig"
CLIENT_INTERCEPTOR_FILE = CLIENT / "src" / "interceptor.zig"
CUSTOM_SERVER_URL_MARKER = b"lrc_server.txt"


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


def _check_optional_local_overlay_loader() -> bool:
    raw = CLIENT_ROOT_FILE.read_bytes()
    return OPTIONAL_OVERLAY_MARKER in raw and OPTIONAL_OVERLAY_D3D11_GUARD_MARKER in raw


def _apply_optional_local_overlay_loader() -> str:
    raw = CLIENT_ROOT_FILE.read_bytes()
    has_loader = OPTIONAL_OVERLAY_MARKER in raw
    has_d3d11_guard = OPTIONAL_OVERLAY_D3D11_GUARD_MARKER in raw
    if has_loader and has_d3d11_guard:
        return "already applied"

    nl = _detect_nl(raw)

    def j(lines: list[bytes]) -> bytes:
        return nl.join(lines)

    if has_loader and not has_d3d11_guard:
        old_load_lib = rb'extern "kernel32" fn LoadLibraryW(lpLibFileName: [*:0]const u16) callconv(.winapi) ?windows.HMODULE;'
        new_load_lib = j(
            [
                rb'extern "kernel32" fn LoadLibraryW(lpLibFileName: [*:0]const u16) callconv(.winapi) ?windows.HMODULE;',
                rb'extern "kernel32" fn GetFileAttributesW(lpFileName: [*:0]const u16) callconv(.winapi) windows.DWORD;',
            ]
        )
        raw = _replace_once(raw, old_load_lib, new_load_lib, "GetFileAttributesW extern")

        old_attr_const = rb"const OVERLAY_FILE_ATTRIBUTE_NORMAL: windows.DWORD = 0x00000080;"
        new_attr_const = j(
            [
                rb"const OVERLAY_FILE_ATTRIBUTE_NORMAL: windows.DWORD = 0x00000080;",
                rb"const OVERLAY_INVALID_FILE_ATTRIBUTES: windows.DWORD = 0xFFFFFFFF;",
                rb"const OVERLAY_FILE_ATTRIBUTE_DIRECTORY: windows.DWORD = 0x00000010;",
            ]
        )
        raw = _replace_once(raw, old_attr_const, new_attr_const, "overlay file attribute constants")

        old_exe_dir = j(
            [
                rb"    const exe_dir_w = exe_path_slice_w[0..last_sep];",
                rb"",
                rb"    var cfg_path_w_buf: [1024]u16 = undefined;",
            ]
        )
        new_exe_dir = j(
            [
                rb"    const exe_dir_w = exe_path_slice_w[0..last_sep];",
                rb"",
                rb"    var d3d11_path_w_buf: [1024]u16 = undefined;",
                rb'    if (buildChildPathW(&d3d11_path_w_buf, exe_dir_w, "d3d11.dll")) |d3d11_path_w| {',
                rb"        const attrs = GetFileAttributesW(d3d11_path_w);",
                rb"        if (attrs != OVERLAY_INVALID_FILE_ATTRIBUTES and (attrs & OVERLAY_FILE_ATTRIBUTE_DIRECTORY) == 0) {",
                rb'            log.info("d3d11.dll (3DMigoto/EFMI) detected; skipping in-process ef-overlay.dll to prevent DX11 Present conflict (use out-of-process Endfield.Overlay.exe).", .{});',
                rb"            return;",
                rb"        }",
                rb"    }",
                rb"",
                rb"    var cfg_path_w_buf: [1024]u16 = undefined;",
            ]
        )
        raw = _replace_once(raw, old_exe_dir, new_exe_dir, "tryLoadOptionalOverlay d3d11.dll coexistence guard")
        CLIENT_ROOT_FILE.write_bytes(raw)
        return "added EFMI/3DMigoto d3d11.dll coexistence guard to optional overlay loader"

    old_attach_end = j(
        [
            b'    log.info("Successfully initialized! Time to play Endfield!", .{});',
            b"}",
        ]
    )
    new_attach_end = j(
        [
            b'    log.info("Successfully initialized! Time to play Endfield!", .{});',
            b"    tryLoadOptionalOverlay();",
            b"}",
        ]
    )
    raw = _replace_once(raw, old_attach_end, new_attach_end, "onAttach end overlay call")

    old_thread_entry = b"fn threadEntry(_: ?*anyopaque) callconv(.winapi) windows.DWORD {"
    new_overlay_block = j(
        [
            rb'extern "kernel32" fn GetModuleFileNameW(',
            rb"    hModule: ?windows.HMODULE,",
            rb"    lpFilename: [*]u16,",
            rb"    nSize: windows.DWORD,",
            rb") callconv(.winapi) windows.DWORD;",
            rb'extern "kernel32" fn CreateFileW(',
            rb"    lpFileName: [*:0]const u16,",
            rb"    dwDesiredAccess: windows.DWORD,",
            rb"    dwShareMode: windows.DWORD,",
            rb"    lpSecurityAttributes: ?*anyopaque,",
            rb"    dwCreationDisposition: windows.DWORD,",
            rb"    dwFlagsAndAttributes: windows.DWORD,",
            rb"    hTemplateFile: ?windows.HANDLE,",
            rb") callconv(.winapi) windows.HANDLE;",
            rb'extern "kernel32" fn ReadFile(',
            rb"    hFile: windows.HANDLE,",
            rb"    lpBuffer: [*]u8,",
            rb"    nNumberOfBytesToRead: windows.DWORD,",
            rb"    lpNumberOfBytesRead: ?*windows.DWORD,",
            rb"    lpOverlapped: ?*anyopaque,",
            rb") callconv(.winapi) windows.BOOL;",
            rb'extern "kernel32" fn LoadLibraryW(lpLibFileName: [*:0]const u16) callconv(.winapi) ?windows.HMODULE;',
            rb'extern "kernel32" fn GetFileAttributesW(lpFileName: [*:0]const u16) callconv(.winapi) windows.DWORD;',
            rb"",
            rb"const OVERLAY_GENERIC_READ: windows.DWORD = 0x80000000;",
            rb"const OVERLAY_FILE_SHARE_ALL: windows.DWORD = 0x00000007;",
            rb"const OVERLAY_OPEN_EXISTING: windows.DWORD = 3;",
            rb"const OVERLAY_FILE_ATTRIBUTE_NORMAL: windows.DWORD = 0x00000080;",
            rb"const OVERLAY_INVALID_FILE_ATTRIBUTES: windows.DWORD = 0xFFFFFFFF;",
            rb"const OVERLAY_FILE_ATTRIBUTE_DIRECTORY: windows.DWORD = 0x00000010;",
            rb"",
            rb"fn stripMatchingQuotes(s: []const u8) []const u8 {",
            b'''    if (s.len >= 2 and s[0] == '"' and s[s.len - 1] == '"') {''',
            rb"        return s[1 .. s.len - 1];",
            rb"    }",
            rb"    return s;",
            rb"}",
            rb"",
            rb"fn normalizeOverlayPathInPlace(buf: []u8) []const u8 {",
            rb"    for (buf) |*c| {",
            rb"        if (c.* == '/') c.* = '\\';",
            rb"    }",
            rb"    var end = buf.len;",
            rb"    while (end > 0 and buf[end - 1] == '\\') {",
            rb"        end -= 1;",
            rb"    }",
            rb"    return buf[0..end];",
            rb"}",
            rb"",
            rb"fn buildChildPathW(dst: []u16, dir_w: []const u16, leaf_utf8: []const u8) ?[*:0]const u16 {",
            rb"    const leaf_len = unicode.calcUtf16LeLen(leaf_utf8) catch return null;",
            rb"    if (dir_w.len + 1 + leaf_len + 1 > dst.len) return null;",
            rb"    @memcpy(dst[0..dir_w.len], dir_w);",
            rb"    dst[dir_w.len] = '\\';",
            rb"    const written = unicode.utf8ToUtf16Le(dst[dir_w.len + 1 ..][0..leaf_len], leaf_utf8) catch return null;",
            rb"    const total = dir_w.len + 1 + written;",
            rb"    dst[total] = 0;",
            rb"    return dst[0..total :0].ptr;",
            rb"}",
            rb"",
            rb"fn tryLoadOptionalOverlay() void {",
            rb"    const log = std.log.scoped(.lr);",
            rb"",
            rb"    var exe_path_w: [1024]u16 = undefined;",
            rb"    const exe_len_u32 = GetModuleFileNameW(null, &exe_path_w, @intCast(exe_path_w.len));",
            rb"    if (exe_len_u32 == 0 or exe_len_u32 >= exe_path_w.len) return;",
            rb"",
            rb"    const exe_path_slice_w = exe_path_w[0..exe_len_u32];",
            rb"    const last_sep = std.mem.findScalarLast(u16, exe_path_slice_w, '\\') orelse",
            rb"        std.mem.findScalarLast(u16, exe_path_slice_w, '/') orelse",
            rb"        return;",
            rb"    const exe_dir_w = exe_path_slice_w[0..last_sep];",
            rb"",
            rb"    var d3d11_path_w_buf: [1024]u16 = undefined;",
            rb'    if (buildChildPathW(&d3d11_path_w_buf, exe_dir_w, "d3d11.dll")) |d3d11_path_w| {',
            rb"        const attrs = GetFileAttributesW(d3d11_path_w);",
            rb"        if (attrs != OVERLAY_INVALID_FILE_ATTRIBUTES and (attrs & OVERLAY_FILE_ATTRIBUTE_DIRECTORY) == 0) {",
            rb'            log.info("d3d11.dll (3DMigoto/EFMI) detected; skipping in-process ef-overlay.dll to prevent DX11 Present conflict (use out-of-process Endfield.Overlay.exe).", .{});',
            rb"            return;",
            rb"        }",
            rb"    }",
            rb"",
            rb"    var cfg_path_w_buf: [1024]u16 = undefined;",
            rb'    const cfg_path_w = buildChildPathW(&cfg_path_w_buf, exe_dir_w, "ef-overlay.txt") orelse return;',
            rb"",
            rb"    const h = CreateFileW(",
            rb"        cfg_path_w,",
            rb"        OVERLAY_GENERIC_READ,",
            rb"        OVERLAY_FILE_SHARE_ALL,",
            rb"        null,",
            rb"        OVERLAY_OPEN_EXISTING,",
            rb"        OVERLAY_FILE_ATTRIBUTE_NORMAL,",
            rb"        null,",
            rb"    );",
            rb"    if (h == windows.INVALID_HANDLE_VALUE) {",
            rb'        log.info("ef-overlay.txt not found; optional overlay disabled.", .{});',
            rb"        return;",
            rb"    }",
            rb"    defer _ = CloseHandle(h);",
            rb"",
            rb"    var raw_buf: [16 * 1024]u8 = undefined;",
            rb"    var total_read: usize = 0;",
            rb"    while (total_read < raw_buf.len) {",
            rb"        var chunk_read: windows.DWORD = 0;",
            rb"        const ok = ReadFile(",
            rb"            h,",
            rb"            raw_buf[total_read..].ptr,",
            rb"            @intCast(raw_buf.len - total_read),",
            rb"            &chunk_read,",
            rb"            null,",
            rb"        );",
            rb"        if (ok == .FALSE or chunk_read == 0) break;",
            rb"        total_read += chunk_read;",
            rb"    }",
            rb"",
            rb"    var content: []const u8 = raw_buf[0..total_read];",
            rb"    if (content.len >= 3 and content[0] == 0xEF and content[1] == 0xBB and content[2] == 0xBF) {",
            rb"        content = content[3..];",
            rb"    }",
            rb"",
            rb"    var exe_dir_utf8_buf: [3072]u8 = undefined;",
            rb"    const exe_dir_utf8_len = unicode.utf16LeToUtf8(&exe_dir_utf8_buf, exe_dir_w) catch return;",
            rb"    const norm_exe_dir = normalizeOverlayPathInPlace(exe_dir_utf8_buf[0..exe_dir_utf8_len]);",
            rb"",
            rb"    var exe_path_utf8_buf: [3072]u8 = undefined;",
            rb"    const exe_path_utf8_len = unicode.utf16LeToUtf8(&exe_path_utf8_buf, exe_path_slice_w) catch return;",
            rb"    const norm_exe_path = normalizeOverlayPathInPlace(exe_path_utf8_buf[0..exe_path_utf8_len]);",
            rb"",
            rb"    var norm_exe_endfield_buf: [3088]u8 = undefined;",
            rb'    const norm_exe_endfield = std.fmt.bufPrint(&norm_exe_endfield_buf, "{s}\\Endfield.exe", .{norm_exe_dir}) catch "";',
            rb"",
            rb"    var allowed = false;",
            rb"    var custom_dll_w: [1024]u16 = undefined;",
            rb"    var custom_dll_len: usize = 0;",
            rb"",
            rb"    var lines = std.mem.splitScalar(u8, content, '\n');",
            rb"    while (lines.next()) |raw_line| {",
            rb'        const line = std.mem.trim(u8, raw_line, " \t\r");',
            rb"        if (line.len == 0 or line[0] == '#' or line[0] == ';') continue;",
            rb"",
            rb'        if (std.ascii.startsWithIgnoreCase(line, "dll=")) {',
            rb'            const val = stripMatchingQuotes(std.mem.trim(u8, line[4..], " \t\r"));',
            rb"            if (val.len > 0) {",
            rb"                const need = unicode.calcUtf16LeLen(val) catch continue;",
            rb"                if (need + 1 <= custom_dll_w.len) {",
            rb"                    const n = unicode.utf8ToUtf16Le(custom_dll_w[0..need], val) catch continue;",
            rb"                    for (custom_dll_w[0..n]) |*ch| {",
            rb"                        if (ch.* == '/') ch.* = '\\';",
            rb"                    }",
            rb"                    custom_dll_w[n] = 0;",
            rb"                    custom_dll_len = n;",
            rb"                }",
            rb"            }",
            rb"            continue;",
            rb"        }",
            rb"",
            rb"        const entry = stripMatchingQuotes(line);",
            rb"        var norm_entry_buf: [3072]u8 = undefined;",
            rb"        if (entry.len > norm_entry_buf.len) continue;",
            rb"        @memcpy(norm_entry_buf[0..entry.len], entry);",
            rb"        const norm_entry = normalizeOverlayPathInPlace(norm_entry_buf[0..entry.len]);",
            rb"        if (norm_entry.len == 0) continue;",
            rb"",
            rb"        if (std.ascii.eqlIgnoreCase(norm_entry, norm_exe_dir) or",
            rb"            std.ascii.eqlIgnoreCase(norm_entry, norm_exe_path) or",
            rb"            std.ascii.eqlIgnoreCase(norm_entry, norm_exe_endfield))",
            rb"        {",
            rb"            allowed = true;",
            rb"        }",
            rb"    }",
            rb"",
            rb"    if (!allowed) {",
            rb'        log.warn("Current directory not listed in ef-overlay.txt; skipping optional overlay.", .{});',
            rb"        return;",
            rb"    }",
            rb"",
            rb"    var default_dll_w: [1024]u16 = undefined;",
            rb"    const target_dll_w: [*:0]const u16 = if (custom_dll_len > 0)",
            rb"        custom_dll_w[0..custom_dll_len :0].ptr",
            rb"    else",
            rb'        buildChildPathW(&default_dll_w, exe_dir_w, "ef-overlay.dll") orelse return;',
            rb"",
            rb"    if (LoadLibraryW(target_dll_w) != null) {",
            rb'        log.info("Loaded optional overlay DLL successfully.", .{});',
            rb"    } else {",
            rb'        log.warn("Optional overlay DLL not loaded (file missing or LoadLibraryW returned null).", .{});',
            rb"    }",
            rb"}",
            rb"",
            old_thread_entry,
        ]
    )
    raw = _replace_once(raw, old_thread_entry, new_overlay_block, "threadEntry overlay helpers")

    CLIENT_ROOT_FILE.write_bytes(raw)
    return "added optional local ef-overlay.dll loader gated by ef-overlay.txt"


TRAINER_BRIDGE_ZIG = r'''const std = @import("std");
const interceptor = @import("interceptor.zig");
const Il2cpp = @import("Il2cpp.zig");

const windows = std.os.windows;
const log = std.log.scoped(.bridge);

const SNAP_NAME: [*:0]const u8 = "Local\\EndfieldBridgeSnapV1";
const SNAP_MAGIC: u32 = 0x45464253; // "EFBS"
const SNAP_VERSION: u32 = 3;
const TCP_PORT: u16 = 10081;
const EXPECTED_HOOK_MASK: u32 = 0x1FFF;

const PHASE_NONE: u32 = 0;
const PHASE_STARTING: u32 = 1;
const PHASE_SHM_MAPPED: u32 = 2;
const PHASE_TCP_LISTENING: u32 = 3;
const PHASE_HOOKS_INSTALLING: u32 = 4;
const PHASE_READY: u32 = 5;
const PHASE_DEGRADED: u32 = 6;
const PHASE_FAILED: u32 = 7;

const ERR_OK: u32 = 0;
const ERR_DUPLICATE_MUTEX: u32 = 1;
const ERR_SHM_FAIL: u32 = 2;
const ERR_TCP_THREAD_FAIL: u32 = 3;
const ERR_TCP_BIND_FAIL: u32 = 4;
const ERR_MISSING_LATE_UPDATE: u32 = 5;
const ERR_PARTIAL_HOOKS: u32 = 6;

const FLAG_IN_GAMEPLAY: u32 = 1 << 0;
const FLAG_CAMERA_VALID: u32 = 1 << 1;
const FLAG_PLAYER_VALID: u32 = 1 << 2;
const FLAG_FLY_ENABLED: u32 = 1 << 3;
const FLAG_INF_DASH: u32 = 1 << 4;
const FLAG_NO_CD: u32 = 1 << 5;
const FLAG_NO_COST: u32 = 1 << 6;
const FLAG_TIME_SCALE_ACTIVE: u32 = 1 << 7;
const FLAG_DAMAGE_MULT_ACTIVE: u32 = 1 << 8;
const FLAG_INF_ULT: u32 = 1 << 9;
const FLAG_INF_ATB: u32 = 1 << 10;
const FLAG_CAM_SENS_ACTIVE: u32 = 1 << 11;
const FLAG_NO_DITHER: u32 = 1 << 12;

const HOOK_LATE_UPDATE: u32 = 1 << 0;
const HOOK_DECREASE_DASH: u32 = 1 << 1;
const HOOK_ON_SPRINT: u32 = 1 << 2;
const HOOK_MOVE_SPEED: u32 = 1 << 3;
const HOOK_FIXED_TICK: u32 = 1 << 4;
const HOOK_CHECK_CD: u32 = 1 << 5;
const HOOK_SKILL_ON_TICK: u32 = 1 << 6;
const HOOK_CHECK_COST: u32 = 1 << 7;
const HOOK_APPLY_COST: u32 = 1 << 8;
const HOOK_COST_ATB: u32 = 1 << 9;
const HOOK_DAMAGE_MULT: u32 = 1 << 10;
const HOOK_UPDATE_ATB: u32 = 1 << 11;
const HOOK_CAM_ON_INPUT: u32 = 1 << 12;

// Optional anti-dither hook diagnostic bits (best-effort, never fail bridge init)
const DITHER_HOOK_PITCH: u32 = 1 << 0;
const DITHER_HOOK_ENTITY_TRACE: u32 = 1 << 1;
const DITHER_HOOK_CAPSULE_RH: u32 = 1 << 2;
const DITHER_HOOK_SQUAD: u32 = 1 << 3;
const DITHER_HOOK_MODEL_ALPHA: u32 = 1 << 4;
const DITHER_HOOK_WEAPON_ALPHA: u32 = 1 << 5;
const DITHER_HOOK_CAM_DITHER: u32 = 1 << 6;

// Verified Beyond.Gameplay.View.DitherSource (System.Int32) enum values on 1.7.2
const DITHER_SRC_CAMERA_COLLISION: i32 = 1;
const DITHER_SRC_CAMERA_PITCH: i32 = 2;
const DITHER_SRC_NEAR_MAIN_CHAR: i32 = 7;

// Verified Beyond.Rendering.RenderHelperType (System.Int32) enum value on 1.7.2
const RENDER_HELPER_TYPE_CHARACTER: i32 = 1;

const FACTION_GOOD: i32 = 2;

pub const BridgeSnapshot = extern struct {
    magic: u32 = SNAP_MAGIC,
    version: u32 = SNAP_VERSION,
    seq: u32 = 0, // seqlock: odd while writing, even when stable
    flags: u32 = 0,
    screen_width: i32 = 0,
    screen_height: i32 = 0,
    view_matrix: [16]f32 = @splat(0.0),
    proj_matrix: [16]f32 = @splat(0.0),
    cam_pos: [3]f32 = @splat(0.0),
    cam_fwd: [3]f32 = @splat(0.0),
    cam_right: [3]f32 = @splat(0.0),
    player_pos: [3]f32 = @splat(0.0),
    time_scale: f32 = 1.0,
    speed_mult: f32 = 1.0,
    fly_speed: f32 = 18.0,
    fov: f32 = 0.0,
    frame_counter: u64 = 0,
    timestamp_ms: u64 = 0,
    init_phase: u32 = PHASE_NONE, // offset 232
    hook_mask: u32 = 0, // offset 236
    expected_hook_mask: u32 = EXPECTED_HOOK_MASK, // offset 240
    last_error_code: u32 = ERR_OK, // offset 244
    host_pid: u32 = 0, // offset 248
    damage_mult: f32 = 1.0, // offset 252
};

comptime {
    if (@sizeOf(BridgeSnapshot) != 256) @compileError("BridgeSnapshot must be exactly 256 bytes!");
    if (@offsetOf(BridgeSnapshot, "init_phase") != 232) @compileError("BridgeSnapshot.init_phase must be at offset 232!");
    if (@offsetOf(BridgeSnapshot, "hook_mask") != 236) @compileError("BridgeSnapshot.hook_mask must be at offset 236!");
    if (@offsetOf(BridgeSnapshot, "expected_hook_mask") != 240) @compileError("BridgeSnapshot.expected_hook_mask must be at offset 240!");
    if (@offsetOf(BridgeSnapshot, "last_error_code") != 244) @compileError("BridgeSnapshot.last_error_code must be at offset 244!");
    if (@offsetOf(BridgeSnapshot, "host_pid") != 248) @compileError("BridgeSnapshot.host_pid must be at offset 248!");
    if (@offsetOf(BridgeSnapshot, "damage_mult") != 252) @compileError("BridgeSnapshot.damage_mult must be at offset 252!");
}

const FILETIME = extern struct {
    dwLowDateTime: u32,
    dwHighDateTime: u32,
};

const ERROR_ALREADY_EXISTS: windows.DWORD = 183;

const SRWLOCK = extern struct {
    ptr: ?*anyopaque = null,
};

const PAGE_READWRITE: windows.DWORD = 0x04;
const FILE_MAP_ALL_ACCESS: windows.DWORD = 0x000F001F;

extern "kernel32" fn CreateFileMappingA(
    hFile: windows.HANDLE,
    lpFileMappingAttributes: ?*anyopaque,
    flProtect: windows.DWORD,
    dwMaximumSizeHigh: windows.DWORD,
    dwMaximumSizeLow: windows.DWORD,
    lpName: ?[*:0]const u8,
) callconv(.winapi) ?windows.HANDLE;
extern "kernel32" fn MapViewOfFile(
    hFileMappingObject: windows.HANDLE,
    dwDesiredAccess: windows.DWORD,
    dwFileOffsetHigh: windows.DWORD,
    dwFileOffsetLow: windows.DWORD,
    dwNumberOfBytesToMap: usize,
) callconv(.winapi) ?*anyopaque;
extern "kernel32" fn UnmapViewOfFile(lpBaseAddress: *const anyopaque) callconv(.winapi) windows.BOOL;
extern "kernel32" fn CloseHandle(hObject: windows.HANDLE) callconv(.winapi) windows.BOOL;
extern "kernel32" fn CreateThread(
    lpThreadAttributes: ?*anyopaque,
    dwStackSize: usize,
    lpStartAddress: *const fn (?*anyopaque) callconv(.winapi) windows.DWORD,
    lpParameter: ?*anyopaque,
    dwCreationFlags: windows.DWORD,
    lpThreadId: ?*windows.DWORD,
) callconv(.winapi) ?windows.HANDLE;
extern "kernel32" fn GetTickCount64() callconv(.winapi) u64;
extern "kernel32" fn InitializeSRWLock(SRWLock: *SRWLOCK) callconv(.winapi) void;
extern "kernel32" fn AcquireSRWLockExclusive(SRWLock: *SRWLOCK) callconv(.winapi) void;
extern "kernel32" fn ReleaseSRWLockExclusive(SRWLock: *SRWLOCK) callconv(.winapi) void;
extern "kernel32" fn Sleep(dwMilliseconds: windows.DWORD) callconv(.winapi) void;
extern "kernel32" fn GetCurrentProcess() callconv(.winapi) windows.HANDLE;
extern "kernel32" fn GetCurrentProcessId() callconv(.winapi) windows.DWORD;
extern "kernel32" fn GetProcessTimes(
    hProcess: windows.HANDLE,
    lpCreationTime: *FILETIME,
    lpExitTime: *FILETIME,
    lpKernelTime: *FILETIME,
    lpUserTime: *FILETIME,
) callconv(.winapi) windows.BOOL;
extern "kernel32" fn CreateMutexA(
    lpMutexAttributes: ?*anyopaque,
    bInitialOwner: windows.BOOL,
    lpName: ?[*:0]const u8,
) callconv(.winapi) ?windows.HANDLE;
extern "kernel32" fn GetLastError() callconv(.winapi) windows.DWORD;

extern "user32" fn GetAsyncKeyState(vKey: i32) callconv(.winapi) i16;

const SOCKET = usize;
const INVALID_SOCKET: SOCKET = std.math.maxInt(usize);
const AF_INET: i32 = 2;
const SOCK_STREAM: i32 = 1;
const IPPROTO_TCP: i32 = 6;
const SOL_SOCKET: i32 = 0xFFFF;
const SO_REUSEADDR: i32 = 0x0004;

const SockAddrIn = extern struct {
    sin_family: u16,
    sin_port: u16,
    sin_addr: u32,
    sin_zero: [8]u8 = @splat(0),
};

extern "ws2_32" fn WSAStartup(wVersionRequested: u16, lpWSAData: *anyopaque) callconv(.winapi) i32;
extern "ws2_32" fn socket(af: i32, sock_type: i32, protocol: i32) callconv(.winapi) SOCKET;
extern "ws2_32" fn setsockopt(s: SOCKET, level: i32, optname: i32, optval: [*]const u8, optlen: i32) callconv(.winapi) i32;
extern "ws2_32" fn bind(s: SOCKET, name: *const anyopaque, namelen: i32) callconv(.winapi) i32;
extern "ws2_32" fn listen(s: SOCKET, backlog: i32) callconv(.winapi) i32;
extern "ws2_32" fn accept(s: SOCKET, addr: ?*anyopaque, addrlen: ?*i32) callconv(.winapi) SOCKET;
extern "ws2_32" fn recv(s: SOCKET, buf: [*]u8, len: i32, flags: i32) callconv(.winapi) i32;
extern "ws2_32" fn send(s: SOCKET, buf: [*]const u8, len: i32, flags: i32) callconv(.winapi) i32;
extern "ws2_32" fn closesocket(s: SOCKET) callconv(.winapi) i32;

// Runtime state
var g_initialized: std.atomic.Value(bool) = std.atomic.Value(bool).init(false);
var g_il2cpp: *const Il2cpp = undefined;
var g_domain: Il2cpp.Domain = undefined;

var g_mutex_handle: ?windows.HANDLE = null;
var g_snap_lock: SRWLOCK = .{};
var g_map_handle: ?windows.HANDLE = null;
var g_snap: ?*BridgeSnapshot = null;
var g_snap_seq: u32 = 0;
var g_frame_counter: u64 = 0;

var g_hook_mask: std.atomic.Value(u32) = std.atomic.Value(u32).init(0);
var g_dither_hook_mask: std.atomic.Value(u32) = std.atomic.Value(u32).init(0);
var g_init_phase: std.atomic.Value(u32) = std.atomic.Value(u32).init(PHASE_NONE);
var g_last_error_code: std.atomic.Value(u32) = std.atomic.Value(u32).init(ERR_OK);
var g_host_pid: u32 = 0;

// Control settings (lock-free across TCP thread and main thread)
var g_fly_enabled: std.atomic.Value(bool) = std.atomic.Value(bool).init(false);
var g_inf_dash: std.atomic.Value(bool) = std.atomic.Value(bool).init(false);
var g_no_cd: std.atomic.Value(bool) = std.atomic.Value(bool).init(false);
var g_no_cost: std.atomic.Value(bool) = std.atomic.Value(bool).init(false);
var g_fly_speed_bits: std.atomic.Value(u32) = std.atomic.Value(u32).init(@bitCast(@as(f32, 18.0)));
var g_speed_mult_bits: std.atomic.Value(u32) = std.atomic.Value(u32).init(@bitCast(@as(f32, 1.0)));
var g_time_scale_bits: std.atomic.Value(u32) = std.atomic.Value(u32).init(@bitCast(@as(f32, 1.0)));
var g_fov_bits: std.atomic.Value(u32) = std.atomic.Value(u32).init(@bitCast(@as(f32, 0.0)));
var g_damage_mult_bits: std.atomic.Value(u32) = std.atomic.Value(u32).init(@bitCast(@as(f32, 1.0)));
var g_inf_ult: std.atomic.Value(bool) = std.atomic.Value(bool).init(false);
var g_inf_atb: std.atomic.Value(bool) = std.atomic.Value(bool).init(false);
var g_fill_ult_once: std.atomic.Value(bool) = std.atomic.Value(bool).init(false);
var g_cam_sens_bits: std.atomic.Value(u32) = std.atomic.Value(u32).init(@bitCast(@as(f32, 1.0)));
var g_no_dither: std.atomic.Value(bool) = std.atomic.Value(bool).init(true);
var g_dither_clear_pending: std.atomic.Value(bool) = std.atomic.Value(bool).init(true);

// Damage, ultimate SP, and ATB telemetry & rate-limited logging
var g_dmg_hit_amplified: std.atomic.Value(u64) = std.atomic.Value(u64).init(0);
var g_dmg_hit_skipped: std.atomic.Value(u64) = std.atomic.Value(u64).init(0);
var g_dmg_log_budget_amp: std.atomic.Value(u32) = std.atomic.Value(u32).init(5);
var g_dmg_log_budget_skip: std.atomic.Value(u32) = std.atomic.Value(u32).init(3);
var g_dmg_last_log_amp_ms: std.atomic.Value(u64) = std.atomic.Value(u64).init(0);
var g_dmg_last_log_skip_ms: std.atomic.Value(u64) = std.atomic.Value(u64).init(0);
var g_ult_refill_count: std.atomic.Value(u64) = std.atomic.Value(u64).init(0);
var g_ult_log_budget: std.atomic.Value(u32) = std.atomic.Value(u32).init(5);
var g_ult_last_log_ms: std.atomic.Value(u64) = std.atomic.Value(u64).init(0);
var g_atb_refill_count: std.atomic.Value(u64) = std.atomic.Value(u64).init(0);
var g_atb_log_budget: std.atomic.Value(u32) = std.atomic.Value(u32).init(5);
var g_atb_last_log_ms: std.atomic.Value(u64) = std.atomic.Value(u64).init(0);

// Pending teleport queue (SRWLock guarded)
var g_tp_lock: SRWLOCK = .{};
var g_tp_pending: bool = false;
var g_tp_pos: [3]f32 = @splat(0.0);

// Main-thread cached player/camera state
var g_main_char_move_comp: std.atomic.Value(usize) = std.atomic.Value(usize).init(0);
var g_player_transform: std.atomic.Value(usize) = std.atomic.Value(usize).init(0);
var g_cam_valid: std.atomic.Value(bool) = std.atomic.Value(bool).init(false);
var g_cam_fwd: [3]f32 = [_]f32{ 0.0, 0.0, 1.0 };
var g_cam_right: [3]f32 = [_]f32{ 1.0, 0.0, 0.0 };
var g_player_pos: [3]f32 = @splat(0.0);
var g_ts_was_active: bool = false;

threadlocal var t_in_late_update: bool = false;
threadlocal var t_in_fly: bool = false;
threadlocal var t_in_dmg_hook: bool = false;
threadlocal var t_in_atb_hook: bool = false;
threadlocal var t_in_ult_fill: bool = false;
threadlocal var t_in_dither_hook: bool = false;

// Unhooked Unity / gameplay function pointers
var fn_cam_get_main: ?*const fn (mi: ?*anyopaque) callconv(.c) ?*anyopaque = null;
var fn_cam_get_w2c_injected: ?*const fn (cam: *anyopaque, ret: *[16]f32, mi: ?*anyopaque) callconv(.c) void = null;
var fn_cam_get_proj_injected: ?*const fn (cam: *anyopaque, ret: *[16]f32, mi: ?*anyopaque) callconv(.c) void = null;
var fn_cam_get_pixel_width: ?*const fn (cam: *anyopaque, mi: ?*anyopaque) callconv(.c) i32 = null;
var fn_cam_get_pixel_height: ?*const fn (cam: *anyopaque, mi: ?*anyopaque) callconv(.c) i32 = null;
var fn_cam_set_fov: ?*const fn (cam: *anyopaque, value: f32, mi: ?*anyopaque) callconv(.c) void = null;
var fn_comp_get_transform: ?*const fn (comp: *anyopaque, mi: ?*anyopaque) callconv(.c) ?*anyopaque = null;
var fn_transform_get_pos: ?*const fn (tr: *anyopaque, ret: *[3]f32, mi: ?*anyopaque) callconv(.c) void = null;
var fn_transform_set_pos: ?*const fn (tr: *anyopaque, val: *const [3]f32, mi: ?*anyopaque) callconv(.c) void = null;
var fn_time_set_scale: ?*const fn (value: f32, mi: ?*anyopaque) callconv(.c) void = null;

var fn_gi_is_in_gameplay: ?*const fn (mi: ?*anyopaque) callconv(.c) bool = null;
var fn_gi_get_player: ?*const fn (mi: ?*anyopaque) callconv(.c) ?*anyopaque = null;
var fn_gi_get_player_ctrl: ?*const fn (mi: ?*anyopaque) callconv(.c) ?*anyopaque = null;
var off_player_squad_mgr: ?usize = null;
var fn_squad_get_slot_count: ?*const fn (squad: *anyopaque, mi: ?*anyopaque) callconv(.c) i32 = null;
var fn_squad_get_member: ?*const fn (squad: *anyopaque, slot_idx: i32, mi: ?*anyopaque) callconv(.c) ?*anyopaque = null;
var fn_entity_get_ability: ?*const fn (ent: *anyopaque, mi: ?*anyopaque) callconv(.c) ?*anyopaque = null;
var fn_ability_get_ult_sp: ?*const fn (ab: *anyopaque, mi: ?*anyopaque) callconv(.c) f32 = null;
var fn_ability_set_ult_sp: ?*const fn (ab: *anyopaque, value: f32, mi: ?*anyopaque) callconv(.c) void = null;
var fn_ability_get_max_ult_sp: ?*const fn (ab: *anyopaque, mi: ?*anyopaque) callconv(.c) f32 = null;
var fn_bm_get_atb: ?*const fn (bm: *anyopaque, mi: ?*anyopaque) callconv(.c) f32 = null;
var fn_bm_set_atb: ?*const fn (bm: *anyopaque, value: f32, mi: ?*anyopaque) callconv(.c) void = null;
var fn_bm_get_atb_max: ?*const fn (bm: *anyopaque, mi: ?*anyopaque) callconv(.c) f32 = null;
var fn_pc_get_main_char: ?*const fn (mi: ?*anyopaque) callconv(.c) ?*anyopaque = null;
var fn_pc_get_max_dash: ?*const fn (pc: *anyopaque, mi: ?*anyopaque) callconv(.c) f32 = null;
var fn_pc_set_curr_dash: ?*const fn (pc: *anyopaque, value: f32, mi: ?*anyopaque) callconv(.c) void = null;
var fn_pc_set_dash_overdraft: ?*const fn (pc: *anyopaque, value: bool, mi: ?*anyopaque) callconv(.c) void = null;
var fn_entity_get_move_comp: ?*const fn (ent: *anyopaque, mi: ?*anyopaque) callconv(.c) ?*anyopaque = null;
var fn_entity_get_root_com: ?*const fn (ent: *anyopaque, mi: ?*anyopaque) callconv(.c) ?*anyopaque = null;
var fn_root_get_transform: ?*const fn (root: *anyopaque, mi: ?*anyopaque) callconv(.c) ?*anyopaque = null;
var fn_move_set_falling_speed: ?*const fn (mc: *anyopaque, value: f32, mi: ?*anyopaque) callconv(.c) void = null;
var m_move_teleport_to: ?Il2cpp.Method = null;
var fn_skill_get_owner: ?*const fn (skill: *anyopaque, mi: ?*anyopaque) callconv(.c) ?*anyopaque = null;
var fn_skill_set_cd_progress: ?*const fn (skill: *anyopaque, progress: f32, mi: ?*anyopaque) callconv(.c) void = null;
var fn_ability_get_char_ctrl: ?*const fn (ability: *anyopaque, mi: ?*anyopaque) callconv(.c) ?*anyopaque = null;
var fn_ability_get_faction_index: ?*const fn (ability: *anyopaque, mi: ?*anyopaque) callconv(.c) i32 = null;

// Anti-dither runtime helpers & metadata field offsets
var fn_cam_force_clear_dither: ?*const fn (cam_mono: *anyopaque, mi: ?*anyopaque) callconv(.c) void = null;
var fn_entity_get_char_ctrl: ?*const fn (ent: *anyopaque, mi: ?*anyopaque) callconv(.c) ?*anyopaque = null;
var fn_entity_get_character: ?*const fn (ent: *anyopaque, mi: ?*anyopaque) callconv(.c) ?*anyopaque = null;
var fn_model_get_render_helper: ?*const fn (model: *anyopaque, mi: ?*anyopaque) callconv(.c) ?*anyopaque = null;
var off_erh_entity: ?usize = null;
var off_erh_type: ?usize = null;

// Unboxed DamagePackData field offsets (resolved via IL2CPP metadata minus 16B object header)
var off_dmg_attacker: ?usize = null;
var off_dmg_defender: ?usize = null;
var off_dmg_transferred: ?usize = null;
var off_dmg_type: ?usize = null;

// Original trampoline pointers for hooked methods
var orig_LateUpdate: *const fn (self: *anyopaque, mi: ?*anyopaque) callconv(.c) void = undefined;
var orig_DecreaseDashCount: *const fn (self: *anyopaque, mi: ?*anyopaque) callconv(.c) void = undefined;
var orig_OnSprintPressed: *const fn (self: *anyopaque, need_cost: bool, skip_sprint_pressed: bool, mi: ?*anyopaque) callconv(.c) bool = undefined;
var orig_GetGroundMoveMaxSpeed: *const fn (self: *anyopaque, gait: i32, mi: ?*anyopaque) callconv(.c) f32 = undefined;
var orig_FixedTick: *const fn (self: *anyopaque, delta_time: f32, mi: ?*anyopaque) callconv(.c) void = undefined;
var orig_CheckCd: *const fn (self: *anyopaque, mi: ?*anyopaque) callconv(.c) bool = undefined;
var orig_SkillOnTick: *const fn (self: *anyopaque, delta_time: f32, unscaled_delta_time: f32, mi: ?*anyopaque) callconv(.c) void = undefined;
var orig_CheckCost: *const fn (self: *anyopaque, mi: ?*anyopaque) callconv(.c) bool = undefined;
var orig_ApplyCost: *const fn (self: *anyopaque, as_skill_cast: bool, mi: ?*anyopaque) callconv(.c) void = undefined;
var orig_CostAtb: *const fn (self: *anyopaque, source: ?*anyopaque, cost: f32, non_returned_atb_cost: ?*f32, pause_recover: bool, mi: ?*anyopaque) callconv(.c) bool = undefined;
var orig_GetFinalAttackValue: *const fn (self: *anyopaque, mi: ?*anyopaque) callconv(.c) f64 = undefined;
var orig_UpdateAtb: *const fn (self: *anyopaque, delta_time: f32, mi: ?*anyopaque) callconv(.c) void = undefined;
var orig_CameraOnInput: *const fn (self: *anyopaque, delta_x: f32, delta_y: f32, mi: ?*anyopaque) callconv(.c) void = undefined;

// Original trampoline pointers for optional anti-dither hooks
var orig_ProcessDitherByPitch: *const fn (self: *anyopaque, mi: ?*anyopaque) callconv(.c) void = undefined;
var orig_SetEntityDitherAndSaveEntityInfo: *const fn (self: *anyopaque, entity: ?*anyopaque, opacity: f32, mi: ?*anyopaque) callconv(.c) void = undefined;
var orig_AddNonEcsCapsuleDither: *const fn (self: *anyopaque, render_helper: ?*anyopaque, mi: ?*anyopaque) callconv(.c) void = undefined;
var orig_SquadSetDitherAlpha: *const fn (self: *anyopaque, alpha: f32, mi: ?*anyopaque) callconv(.c) void = undefined;
var orig_BaseModelSetDitherAlpha: *const fn (self: *anyopaque, value: f32, source: i32, mi: ?*anyopaque) callconv(.c) void = undefined;
var orig_WeaponSetDitherAlpha: *const fn (self: *anyopaque, value: f32, source: i32, mi: ?*anyopaque) callconv(.c) void = undefined;
var orig_EntityRenderHelperSetCameraDither: *const fn (self: *anyopaque, enable: bool, mi: ?*anyopaque) callconv(.c) void = undefined;

fn getAtomicF32(slot: *const std.atomic.Value(u32)) f32 {
    return @bitCast(slot.load(.acquire));
}

fn setAtomicF32(slot: *std.atomic.Value(u32), val: f32) void {
    slot.store(@bitCast(val), .release);
}

fn keyDown(vk: i32) bool {
    const state: u16 = @bitCast(GetAsyncKeyState(vk));
    return (state & 0x8000) != 0;
}

fn recordHookBit(bit: u32) void {
    _ = g_hook_mask.fetchOr(bit, .acq_rel);
}

fn openImage(asm_name: [*:0]const u8) ?Il2cpp.Image {
    const asm_obj = g_il2cpp.domain_assembly_open(g_domain, asm_name) orelse return null;
    return g_il2cpp.assembly_get_image(asm_obj);
}

fn findMethod(image: ?Il2cpp.Image, ns: [*:0]const u8, cls_name: [*:0]const u8, method_name: [*:0]const u8, argc: i32) ?Il2cpp.Method {
    const img = image orelse return null;
    const cls = g_il2cpp.class_from_name(img, ns, cls_name) orelse return null;
    return g_il2cpp.class_get_method_from_name(cls, method_name, argc);
}

fn methodPtr(comptime FnPtr: type, m: ?Il2cpp.Method) ?FnPtr {
    const method = m orelse return null;
    if (method.address == 0) return null;
    return @ptrFromInt(method.address);
}

fn findClassFieldOffset(image: ?Il2cpp.Image, ns: [*:0]const u8, cls_name: [*:0]const u8, field_name: []const u8) ?usize {
    const img = image orelse return null;
    const cls = g_il2cpp.class_from_name(img, ns, cls_name) orelse return null;
    var iter: ?Il2cpp.Iter = null;
    while (g_il2cpp.class_get_fields(cls, &iter)) |f| {
        const name = std.mem.span(g_il2cpp.field_get_name(f));
        if (std.mem.eql(u8, name, field_name)) {
            return g_il2cpp.field_get_offset(f);
        }
    }
    return null;
}

fn findValueTypeFieldOffset(image: ?Il2cpp.Image, ns: [*:0]const u8, cls_name: [*:0]const u8, field_name: []const u8) ?usize {
    const boxed_off = findClassFieldOffset(image, ns, cls_name, field_name) orelse return null;
    if (boxed_off >= 16) return boxed_off - 16;
    return null;
}

fn readObjectPtr(base_ptr: *anyopaque, off: usize) ?*anyopaque {
    const base: [*]const u8 = @ptrCast(base_ptr);
    const slot: *align(1) const usize = @ptrCast(base + off);
    const raw = slot.*;
    if (raw < 0x10000) return null;
    return @ptrFromInt(raw);
}

fn readI32Field(base_ptr: *anyopaque, off: usize) i32 {
    const base: [*]const u8 = @ptrCast(base_ptr);
    const slot: *align(1) const i32 = @ptrCast(base + off);
    return slot.*;
}

const AbilityClassInfo = struct {
    is_char: bool = false,
    faction: i32 = -1,
    friendly: bool = false,
};

fn classifyAbility(ability_opt: ?*anyopaque) AbilityClassInfo {
    const ability = ability_opt orelse return .{};
    var info: AbilityClassInfo = .{};
    if (fn_ability_get_char_ctrl) |get_cc| {
        info.is_char = get_cc(ability, null) != null;
    }
    if (fn_ability_get_faction_index) |get_fac| {
        info.faction = get_fac(ability, null);
    }
    info.friendly = info.is_char or info.faction == FACTION_GOOD;
    return info;
}

fn shouldLogRateLimited(budget: *std.atomic.Value(u32), last_ms: *std.atomic.Value(u64), interval_ms: u64) bool {
    var cur = budget.load(.acquire);
    while (cur > 0) {
        if (budget.cmpxchgWeak(cur, cur - 1, .acq_rel, .acquire)) |actual| {
            cur = actual;
        } else {
            last_ms.store(GetTickCount64(), .release);
            return true;
        }
    }
    const now = GetTickCount64();
    const prev = last_ms.load(.acquire);
    if (now -| prev >= interval_ms) {
        if (last_ms.cmpxchgStrong(prev, now, .acq_rel, .acquire) == null) {
            return true;
        }
    }
    return false;
}

fn resetDamageLogBudgets() void {
    g_dmg_log_budget_amp.store(5, .release);
    g_dmg_log_budget_skip.store(3, .release);
}

fn resetDefaults() void {
    g_fly_enabled.store(false, .release);
    g_inf_dash.store(false, .release);
    g_no_cd.store(false, .release);
    g_no_cost.store(false, .release);
    g_inf_ult.store(false, .release);
    g_inf_atb.store(false, .release);
    g_fill_ult_once.store(false, .release);
    g_no_dither.store(true, .release);
    g_dither_clear_pending.store(true, .release);
    setAtomicF32(&g_fly_speed_bits, 18.0);
    setAtomicF32(&g_speed_mult_bits, 1.0);
    setAtomicF32(&g_time_scale_bits, 1.0);
    setAtomicF32(&g_fov_bits, 0.0);
    setAtomicF32(&g_damage_mult_bits, 1.0);
    setAtomicF32(&g_cam_sens_bits, 1.0);
    resetDamageLogBudgets();
    g_ult_log_budget.store(5, .release);
    g_atb_log_budget.store(5, .release);
}

fn acquireProcessMutex() bool {
    const pid = GetCurrentProcessId();
    var create_time: FILETIME = .{ .dwLowDateTime = 0, .dwHighDateTime = 0 };
    var exit_time: FILETIME = .{ .dwLowDateTime = 0, .dwHighDateTime = 0 };
    var kernel_time: FILETIME = .{ .dwLowDateTime = 0, .dwHighDateTime = 0 };
    var user_time: FILETIME = .{ .dwLowDateTime = 0, .dwHighDateTime = 0 };
    const ct_low: u32 = if (GetProcessTimes(GetCurrentProcess(), &create_time, &exit_time, &kernel_time, &user_time) != .FALSE)
        create_time.dwLowDateTime
    else
        0;

    var name_buf: [96]u8 = undefined;
    const name_slice = std.fmt.bufPrint(name_buf[0 .. name_buf.len - 1], "Local\\EndfieldBridge.{d}.{x}", .{ pid, ct_low }) catch return true;
    name_buf[name_slice.len] = 0;
    const name_z: [*:0]const u8 = name_buf[0..name_slice.len :0].ptr;

    const h = CreateMutexA(null, .FALSE, name_z) orelse {
        log.warn("CreateMutexA failed (err={d}); continuing init.", .{GetLastError()});
        return true;
    };
    if (GetLastError() == ERROR_ALREADY_EXISTS) {
        _ = CloseHandle(h);
        log.warn("Duplicate TrainerBridge init detected for {s}; skipping.", .{name_slice});
        g_last_error_code.store(ERR_DUPLICATE_MUTEX, .release);
        return false;
    }
    g_mutex_handle = h;
    return true;
}

fn currentToggleFlags() u32 {
    var flags: u32 = 0;
    if (g_fly_enabled.load(.acquire)) flags |= FLAG_FLY_ENABLED;
    if (g_inf_dash.load(.acquire)) flags |= FLAG_INF_DASH;
    if (g_no_cd.load(.acquire)) flags |= FLAG_NO_CD;
    if (g_no_cost.load(.acquire)) flags |= FLAG_NO_COST;
    if (@abs(getAtomicF32(&g_time_scale_bits) - 1.0) >= 0.001) flags |= FLAG_TIME_SCALE_ACTIVE;
    if (@abs(getAtomicF32(&g_damage_mult_bits) - 1.0) >= 0.001) flags |= FLAG_DAMAGE_MULT_ACTIVE;
    if (g_inf_ult.load(.acquire)) flags |= FLAG_INF_ULT;
    if (g_inf_atb.load(.acquire)) flags |= FLAG_INF_ATB;
    if (@abs(getAtomicF32(&g_cam_sens_bits) - 1.0) >= 0.001) flags |= FLAG_CAM_SENS_ACTIVE;
    if (g_no_dither.load(.acquire)) flags |= FLAG_NO_DITHER;
    return flags;
}

fn publishDiagnosticSnapshotLocked(snap: *BridgeSnapshot) void {
    g_snap_seq +%= 1; // odd = writer active
    @atomicStore(u32, &snap.seq, g_snap_seq, .seq_cst);

    snap.magic = SNAP_MAGIC;
    snap.version = SNAP_VERSION;
    snap.flags = (snap.flags & (FLAG_IN_GAMEPLAY | FLAG_CAMERA_VALID | FLAG_PLAYER_VALID)) | currentToggleFlags();
    snap.time_scale = getAtomicF32(&g_time_scale_bits);
    snap.speed_mult = getAtomicF32(&g_speed_mult_bits);
    snap.fly_speed = getAtomicF32(&g_fly_speed_bits);
    snap.fov = getAtomicF32(&g_fov_bits);
    snap.frame_counter = g_frame_counter;
    snap.timestamp_ms = GetTickCount64();
    snap.init_phase = g_init_phase.load(.acquire);
    snap.hook_mask = g_hook_mask.load(.acquire);
    snap.expected_hook_mask = EXPECTED_HOOK_MASK;
    snap.last_error_code = g_last_error_code.load(.acquire);
    snap.host_pid = g_host_pid;
    snap.damage_mult = getAtomicF32(&g_damage_mult_bits);

    g_snap_seq +%= 1; // even = stable
    @atomicStore(u32, &snap.seq, g_snap_seq, .seq_cst);
}

fn publishDiagnosticSnapshot() void {
    const snap = g_snap orelse return;
    AcquireSRWLockExclusive(&g_snap_lock);
    defer ReleaseSRWLockExclusive(&g_snap_lock);
    publishDiagnosticSnapshotLocked(snap);
}

fn advancePhaseToTcpListening() void {
    AcquireSRWLockExclusive(&g_snap_lock);
    defer ReleaseSRWLockExclusive(&g_snap_lock);
    if (g_init_phase.load(.acquire) < PHASE_HOOKS_INSTALLING) {
        g_init_phase.store(PHASE_TCP_LISTENING, .release);
        if (g_snap) |snap| publishDiagnosticSnapshotLocked(snap);
    }
}

fn setTcpBindFailed() void {
    AcquireSRWLockExclusive(&g_snap_lock);
    defer ReleaseSRWLockExclusive(&g_snap_lock);
    _ = g_last_error_code.cmpxchgStrong(ERR_OK, ERR_TCP_BIND_FAIL, .acq_rel, .acquire);
    if (g_init_phase.load(.acquire) == PHASE_READY) {
        g_init_phase.store(PHASE_DEGRADED, .release);
    }
    if (g_snap) |snap| publishDiagnosticSnapshotLocked(snap);
}

fn initSharedMemory() bool {
    const h = CreateFileMappingA(
        windows.INVALID_HANDLE_VALUE,
        null,
        PAGE_READWRITE,
        0,
        @sizeOf(BridgeSnapshot),
        SNAP_NAME,
    ) orelse {
        log.warn("CreateFileMappingA failed for {s}", .{SNAP_NAME});
        return false;
    };
    const view = MapViewOfFile(h, FILE_MAP_ALL_ACCESS, 0, 0, @sizeOf(BridgeSnapshot)) orelse {
        _ = CloseHandle(h);
        log.warn("MapViewOfFile failed for {s}", .{SNAP_NAME});
        return false;
    };
    const snap: *BridgeSnapshot = @ptrCast(@alignCast(view));
    snap.* = .{ .host_pid = g_host_pid };
    g_map_handle = h;
    g_snap = snap;
    log.info("Shared memory mapped: {s} ({d} bytes)", .{ SNAP_NAME, @sizeOf(BridgeSnapshot) });
    return true;
}

fn sendAll(s: SOCKET, data: []const u8) bool {
    var off: usize = 0;
    while (off < data.len) {
        const sent = send(s, data[off..].ptr, @intCast(data.len - off), 0);
        if (sent <= 0) return false;
        off += @intCast(sent);
    }
    return true;
}

fn parseBool01(tok: []const u8) ?bool {
    if (std.mem.eql(u8, tok, "1") or std.ascii.eqlIgnoreCase(tok, "true")) return true;
    if (std.mem.eql(u8, tok, "0") or std.ascii.eqlIgnoreCase(tok, "false")) return false;
    return null;
}

fn parseFiniteF32(tok: []const u8) ?f32 {
    const val = std.fmt.parseFloat(f32, tok) catch return null;
    if (!std.math.isFinite(val)) return null;
    return val;
}

fn nextToken(iter: *std.mem.SplitIterator(u8, .scalar)) ?[]const u8 {
    while (iter.next()) |raw| {
        if (raw.len > 0) return raw;
    }
    return null;
}

fn processCommand(line: []const u8, resp_buf: []u8) []const u8 {
    var it = std.mem.splitScalar(u8, line, ' ');
    const cmd = nextToken(&it) orelse return "";

    if (std.ascii.eqlIgnoreCase(cmd, "PING")) {
        return "OK PONG\n";
    }

    if (std.ascii.eqlIgnoreCase(cmd, "STATUS")) {
        return std.fmt.bufPrint(
            resp_buf,
            "OK hooks={d} fly={d} fly_speed={d:.2} speed={d:.2} inf_dash={d} no_cd={d} no_cost={d} ts={d:.2} fov={d:.2} phase={d} expected_hooks={d} err={d} ver={d} pid={d} dmg_mult={d:.2} dmg_amp={d} dmg_skip={d} inf_ult={d} inf_atb={d} cam_sens={d:.2} ult_fill={d} atb_fill={d} no_dither={d} dither_hooks={d}\n",
            .{
                g_hook_mask.load(.acquire),
                @intFromBool(g_fly_enabled.load(.acquire)),
                getAtomicF32(&g_fly_speed_bits),
                getAtomicF32(&g_speed_mult_bits),
                @intFromBool(g_inf_dash.load(.acquire)),
                @intFromBool(g_no_cd.load(.acquire)),
                @intFromBool(g_no_cost.load(.acquire)),
                getAtomicF32(&g_time_scale_bits),
                getAtomicF32(&g_fov_bits),
                g_init_phase.load(.acquire),
                EXPECTED_HOOK_MASK,
                g_last_error_code.load(.acquire),
                SNAP_VERSION,
                g_host_pid,
                getAtomicF32(&g_damage_mult_bits),
                g_dmg_hit_amplified.load(.acquire),
                g_dmg_hit_skipped.load(.acquire),
                @intFromBool(g_inf_ult.load(.acquire)),
                @intFromBool(g_inf_atb.load(.acquire)),
                getAtomicF32(&g_cam_sens_bits),
                g_ult_refill_count.load(.acquire),
                g_atb_refill_count.load(.acquire),
                @intFromBool(g_no_dither.load(.acquire)),
                g_dither_hook_mask.load(.acquire),
            },
        ) catch "ERR FMT\n";
    }

    if (std.ascii.eqlIgnoreCase(cmd, "FILL_ULT")) {
        g_fill_ult_once.store(true, .release);
        return "OK FILL_ULT_QUEUED\n";
    }

    if (std.ascii.eqlIgnoreCase(cmd, "RESET")) {
        resetDefaults();
        publishDiagnosticSnapshot();
        return "OK RESET\n";
    }

    if (std.ascii.eqlIgnoreCase(cmd, "TP")) {
        const xs = nextToken(&it) orelse return "ERR TP_ARGS\n";
        const ys = nextToken(&it) orelse return "ERR TP_ARGS\n";
        const zs = nextToken(&it) orelse return "ERR TP_ARGS\n";
        const x = parseFiniteF32(xs) orelse return "ERR TP_VAL\n";
        const y = parseFiniteF32(ys) orelse return "ERR TP_VAL\n";
        const z = parseFiniteF32(zs) orelse return "ERR TP_VAL\n";
        AcquireSRWLockExclusive(&g_tp_lock);
        g_tp_pos = .{ x, y, z };
        g_tp_pending = true;
        ReleaseSRWLockExclusive(&g_tp_lock);
        return "OK TP_QUEUED\n";
    }

    if (std.ascii.eqlIgnoreCase(cmd, "SET")) {
        const key = nextToken(&it) orelse return "ERR SET_ARGS\n";
        const val_s = nextToken(&it) orelse return "ERR SET_ARGS\n";

        if (std.ascii.eqlIgnoreCase(key, "fly")) {
            const b = parseBool01(val_s) orelse return "ERR BOOL\n";
            g_fly_enabled.store(b, .release);
            return std.fmt.bufPrint(resp_buf, "OK fly={d}\n", .{@intFromBool(b)}) catch "ERR FMT\n";
        }
        if (std.ascii.eqlIgnoreCase(key, "inf_dash")) {
            const b = parseBool01(val_s) orelse return "ERR BOOL\n";
            g_inf_dash.store(b, .release);
            return std.fmt.bufPrint(resp_buf, "OK inf_dash={d}\n", .{@intFromBool(b)}) catch "ERR FMT\n";
        }
        if (std.ascii.eqlIgnoreCase(key, "no_cd")) {
            const b = parseBool01(val_s) orelse return "ERR BOOL\n";
            g_no_cd.store(b, .release);
            return std.fmt.bufPrint(resp_buf, "OK no_cd={d}\n", .{@intFromBool(b)}) catch "ERR FMT\n";
        }
        if (std.ascii.eqlIgnoreCase(key, "no_cost")) {
            const b = parseBool01(val_s) orelse return "ERR BOOL\n";
            g_no_cost.store(b, .release);
            return std.fmt.bufPrint(resp_buf, "OK no_cost={d}\n", .{@intFromBool(b)}) catch "ERR FMT\n";
        }
        if (std.ascii.eqlIgnoreCase(key, "fly_speed")) {
            var v = parseFiniteF32(val_s) orelse return "ERR FLOAT\n";
            v = std.math.clamp(v, 1.0, 200.0);
            setAtomicF32(&g_fly_speed_bits, v);
            return std.fmt.bufPrint(resp_buf, "OK fly_speed={d:.2}\n", .{v}) catch "ERR FMT\n";
        }
        if (std.ascii.eqlIgnoreCase(key, "speed")) {
            var v = parseFiniteF32(val_s) orelse return "ERR FLOAT\n";
            v = std.math.clamp(v, 0.1, 10.0);
            setAtomicF32(&g_speed_mult_bits, v);
            return std.fmt.bufPrint(resp_buf, "OK speed={d:.2}\n", .{v}) catch "ERR FMT\n";
        }
        if (std.ascii.eqlIgnoreCase(key, "timescale")) {
            var v = parseFiniteF32(val_s) orelse return "ERR FLOAT\n";
            v = std.math.clamp(v, 0.05, 10.0);
            setAtomicF32(&g_time_scale_bits, v);
            return std.fmt.bufPrint(resp_buf, "OK timescale={d:.2}\n", .{v}) catch "ERR FMT\n";
        }
        if (std.ascii.eqlIgnoreCase(key, "fov")) {
            var v = parseFiniteF32(val_s) orelse return "ERR FLOAT\n";
            if (v != 0.0) v = std.math.clamp(v, 40.0, 120.0);
            setAtomicF32(&g_fov_bits, v);
            return std.fmt.bufPrint(resp_buf, "OK fov={d:.2}\n", .{v}) catch "ERR FMT\n";
        }
        if (std.ascii.eqlIgnoreCase(key, "damage_mult") or std.ascii.eqlIgnoreCase(key, "dmg_mult")) {
            var v = parseFiniteF32(val_s) orelse return "ERR FLOAT\n";
            v = std.math.clamp(v, 0.1, 1000.0);
            setAtomicF32(&g_damage_mult_bits, v);
            resetDamageLogBudgets();
            publishDiagnosticSnapshot();
            log.info("SET damage_mult={d:.2}x (hook_ok={}, off_atk={?}, off_def={?})", .{
                v,
                (g_hook_mask.load(.acquire) & HOOK_DAMAGE_MULT) != 0,
                off_dmg_attacker,
                off_dmg_defender,
            });
            return std.fmt.bufPrint(resp_buf, "OK damage_mult={d:.2}\n", .{v}) catch "ERR FMT\n";
        }
        if (std.ascii.eqlIgnoreCase(key, "inf_ult")) {
            const b = parseBool01(val_s) orelse return "ERR BOOL\n";
            g_inf_ult.store(b, .release);
            g_ult_log_budget.store(5, .release);
            publishDiagnosticSnapshot();
            log.info("SET inf_ult={d} (off_squad={?})", .{ @intFromBool(b), off_player_squad_mgr });
            return std.fmt.bufPrint(resp_buf, "OK inf_ult={d}\n", .{@intFromBool(b)}) catch "ERR FMT\n";
        }
        if (std.ascii.eqlIgnoreCase(key, "inf_atb")) {
            const b = parseBool01(val_s) orelse return "ERR BOOL\n";
            g_inf_atb.store(b, .release);
            g_atb_log_budget.store(5, .release);
            publishDiagnosticSnapshot();
            log.info("SET inf_atb={d} (hook_ok={})", .{
                @intFromBool(b),
                (g_hook_mask.load(.acquire) & HOOK_UPDATE_ATB) != 0,
            });
            return std.fmt.bufPrint(resp_buf, "OK inf_atb={d}\n", .{@intFromBool(b)}) catch "ERR FMT\n";
        }
        if (std.ascii.eqlIgnoreCase(key, "cam_sens")) {
            var v = parseFiniteF32(val_s) orelse return "ERR FLOAT\n";
            v = std.math.clamp(v, 0.2, 5.0);
            setAtomicF32(&g_cam_sens_bits, v);
            publishDiagnosticSnapshot();
            log.info("SET cam_sens={d:.2}x (hook_ok={})", .{
                v,
                (g_hook_mask.load(.acquire) & HOOK_CAM_ON_INPUT) != 0,
            });
            return std.fmt.bufPrint(resp_buf, "OK cam_sens={d:.2}\n", .{v}) catch "ERR FMT\n";
        }
        if (std.ascii.eqlIgnoreCase(key, "no_dither")) {
            const b = parseBool01(val_s) orelse return "ERR BOOL\n";
            g_no_dither.store(b, .release);
            g_dither_clear_pending.store(b, .release);
            publishDiagnosticSnapshot();
            log.info("SET no_dither={d} (dither_hooks=0x{x})", .{
                @intFromBool(b),
                g_dither_hook_mask.load(.acquire),
            });
            return std.fmt.bufPrint(resp_buf, "OK no_dither={d}\n", .{@intFromBool(b)}) catch "ERR FMT\n";
        }
        return "ERR UNKNOWN_KEY\n";
    }

    return "ERR UNKNOWN_CMD\n";
}

fn handleClient(client: SOCKET) void {
    var rx_buf: [512]u8 = undefined;
    var line_buf: [512]u8 = undefined;
    var line_len: usize = 0;
    var overflow = false;
    var resp_buf: [768]u8 = undefined;

    while (true) {
        const n = recv(client, &rx_buf, @intCast(rx_buf.len), 0);
        if (n <= 0) break;
        const chunk = rx_buf[0..@intCast(n)];
        for (chunk) |ch| {
            if (ch == '\n') {
                if (overflow) {
                    overflow = false;
                    line_len = 0;
                    _ = sendAll(client, "ERR LINE_TOO_LONG\n");
                    continue;
                }
                const trimmed = std.mem.trim(u8, line_buf[0..line_len], " \t\r");
                line_len = 0;
                if (trimmed.len > 0) {
                    const reply = processCommand(trimmed, &resp_buf);
                    if (reply.len > 0 and !sendAll(client, reply)) return;
                }
            } else if (!overflow) {
                if (line_len < line_buf.len) {
                    line_buf[line_len] = ch;
                    line_len += 1;
                } else {
                    overflow = true;
                }
            }
        }
    }
}

fn tcpServerThread(_: ?*anyopaque) callconv(.winapi) windows.DWORD {
    var wsa_data: [408]u8 align(8) = @splat(0);
    if (WSAStartup(0x0202, &wsa_data) != 0) {
        log.warn("WSAStartup failed; TCP control server disabled.", .{});
        setTcpBindFailed();
        return 0;
    }

    const srv = socket(AF_INET, SOCK_STREAM, IPPROTO_TCP);
    if (srv == INVALID_SOCKET) {
        log.warn("socket() failed; TCP control server disabled.", .{});
        setTcpBindFailed();
        return 0;
    }
    defer _ = closesocket(srv);

    const reuse: i32 = 1;
    _ = setsockopt(srv, SOL_SOCKET, SO_REUSEADDR, std.mem.asBytes(&reuse).ptr, @sizeOf(i32));

    const addr: SockAddrIn = .{
        .sin_family = AF_INET,
        .sin_port = std.mem.nativeToBig(u16, TCP_PORT),
        .sin_addr = std.mem.nativeToBig(u32, 0x7F000001), // 127.0.0.1
    };
    if (bind(srv, &addr, @sizeOf(SockAddrIn)) != 0) {
        log.warn("bind(127.0.0.1:{d}) failed; TCP control server disabled.", .{TCP_PORT});
        setTcpBindFailed();
        return 0;
    }
    if (listen(srv, 4) != 0) {
        log.warn("listen() failed; TCP control server disabled.", .{});
        setTcpBindFailed();
        return 0;
    }

    advancePhaseToTcpListening();
    log.info("TCP control server listening on 127.0.0.1:{d}", .{TCP_PORT});
    while (true) {
        const client = accept(srv, null, null);
        if (client == INVALID_SOCKET) {
            Sleep(50);
            continue;
        }
        handleClient(client);
        _ = closesocket(client);
    }
}

fn applyTeleportOnMainThread(move_comp: ?*anyopaque, pos: [3]f32) void {
    if (move_comp) |mc| {
        if (m_move_teleport_to) |m_tp| {
            var p = pos;
            var show_warning: bool = false;
            var args = [2]*anyopaque{ @ptrCast(&p), @ptrCast(&show_warning) };
            var exc: ?*anyopaque = null;
            _ = g_il2cpp.runtime_invoke(m_tp, mc, &args, &exc);
            if (exc == null) return;
        }
    }
    const tr_addr = g_player_transform.load(.acquire);
    if (tr_addr != 0) {
        if (fn_transform_set_pos) |set_pos| {
            var p = pos;
            set_pos(@ptrFromInt(tr_addr), &p, null);
        }
    }
}

fn fillSquadUltimateSp() void {
    if (t_in_ult_fill) return;
    t_in_ult_fill = true;
    defer t_in_ult_fill = false;

    const get_player = fn_gi_get_player orelse return;
    const off_sq = off_player_squad_mgr orelse return;
    const get_slot_count = fn_squad_get_slot_count orelse return;
    const get_member = fn_squad_get_member orelse return;
    const get_ability = fn_entity_get_ability orelse return;
    const get_ult_sp = fn_ability_get_ult_sp orelse return;
    const set_ult_sp = fn_ability_set_ult_sp orelse return;
    const get_max_ult_sp = fn_ability_get_max_ult_sp orelse return;

    const player = get_player(null) orelse return;
    const squad = readObjectPtr(player, off_sq) orelse return;
    const slot_count = get_slot_count(squad, null);
    if (slot_count <= 0 or slot_count > 16) return;

    var slot: i32 = 0;
    while (slot < slot_count) : (slot += 1) {
        const ent = get_member(squad, slot, null) orelse continue;
        const ab = get_ability(ent, null) orelse continue;
        const max_sp = get_max_ult_sp(ab, null);
        if (!std.math.isFinite(max_sp) or max_sp <= 0.0) continue;
        const cur_sp = get_ult_sp(ab, null);
        if (!std.math.isFinite(cur_sp) or cur_sp < max_sp - 0.5) {
            set_ult_sp(ab, max_sp, null);
            const n = g_ult_refill_count.fetchAdd(1, .acq_rel) + 1;
            if (shouldLogRateLimited(&g_ult_log_budget, &g_ult_last_log_ms, 3000)) {
                log.info("[ult] refill #{d}: slot={d} {d:.1} -> {d:.1}", .{ n, slot, cur_sp, max_sp });
            }
        }
    }
}

fn isPlayerSkill(skill: *anyopaque) bool {
    const get_owner = fn_skill_get_owner orelse return false;
    const get_char_ctrl = fn_ability_get_char_ctrl orelse return false;
    const owner = get_owner(skill, null) orelse return false;
    return get_char_ctrl(owner, null) != null;
}

// ---------------------------------------------------------------------------
// Hooks (all run on game thread)
// ---------------------------------------------------------------------------

fn hook_LateUpdate(self: *anyopaque, mi: ?*anyopaque) callconv(.c) void {
    orig_LateUpdate(self, mi);
    if (t_in_late_update) return;
    t_in_late_update = true;
    defer t_in_late_update = false;

    const fly_enabled = g_fly_enabled.load(.acquire);
    const inf_dash = g_inf_dash.load(.acquire);
    const no_cd = g_no_cd.load(.acquire);
    const no_cost = g_no_cost.load(.acquire);
    const time_scale = getAtomicF32(&g_time_scale_bits);
    const speed_mult = getAtomicF32(&g_speed_mult_bits);
    const fly_speed = getAtomicF32(&g_fly_speed_bits);
    const fov = getAtomicF32(&g_fov_bits);
    const damage_mult = getAtomicF32(&g_damage_mult_bits);
    const inf_ult = g_inf_ult.load(.acquire);
    const inf_atb = g_inf_atb.load(.acquire);
    const cam_sens = getAtomicF32(&g_cam_sens_bits);
    const no_dither = g_no_dither.load(.acquire);

    var flags: u32 = 0;
    var screen_w: i32 = 0;
    var screen_h: i32 = 0;
    var view_mat: [16]f32 = @splat(0.0);
    var proj_mat: [16]f32 = @splat(0.0);
    var cam_pos: [3]f32 = @splat(0.0);
    var cam_fwd: [3]f32 = g_cam_fwd;
    var cam_right: [3]f32 = g_cam_right;
    var player_pos: [3]f32 = g_player_pos;

    // 1. Camera snapshot & optional FOV override
    if (fn_cam_get_main) |get_main| {
        if (get_main(null)) |cam| {
            var cam_ok = false;
            if (fn_cam_get_w2c_injected) |get_w2c| {
                get_w2c(cam, &view_mat, null);
                cam_fwd = .{ -view_mat[2], -view_mat[6], -view_mat[10] };
                cam_right = .{ view_mat[0], view_mat[4], view_mat[8] };
                g_cam_fwd = cam_fwd;
                g_cam_right = cam_right;
                cam_ok = true;
            }
            if (fn_cam_get_proj_injected) |get_proj| {
                get_proj(cam, &proj_mat, null);
            }
            if (fn_cam_get_pixel_width) |get_w| {
                screen_w = get_w(cam, null);
            }
            if (fn_cam_get_pixel_height) |get_h| {
                screen_h = get_h(cam, null);
            }
            if (fn_comp_get_transform) |get_tr| {
                if (get_tr(cam, null)) |cam_tr| {
                    if (fn_transform_get_pos) |get_pos| {
                        get_pos(cam_tr, &cam_pos, null);
                    }
                }
            }
            if (fov >= 40.0 and fov <= 120.0) {
                if (fn_cam_set_fov) |set_fov| {
                    set_fov(cam, fov, null);
                }
            }
            if (cam_ok) {
                flags |= FLAG_CAMERA_VALID;
                g_cam_valid.store(true, .release);
            } else {
                g_cam_valid.store(false, .release);
            }
        } else {
            g_cam_valid.store(false, .release);
        }
    }

    // 2. Gameplay state, player cache, infinite dash
    const in_gameplay = if (fn_gi_is_in_gameplay) |fn_ig| fn_ig(null) else false;
    var active_move_comp: ?*anyopaque = null;
    if (in_gameplay) {
        flags |= FLAG_IN_GAMEPLAY;
        const fill_once = g_fill_ult_once.swap(false, .acq_rel);
        if (inf_ult or fill_once) {
            fillSquadUltimateSp();
        }
        if (fn_gi_get_player_ctrl) |get_pc| {
            if (get_pc(null)) |pc| {
                if (inf_dash) {
                    if (fn_pc_get_max_dash) |get_max| {
                        if (fn_pc_set_curr_dash) |set_curr| {
                            set_curr(pc, get_max(pc, null), null);
                        }
                    }
                    if (fn_pc_set_dash_overdraft) |set_od| {
                        set_od(pc, false, null);
                    }
                }
            }
        }
        if (fn_pc_get_main_char) |get_mc| {
            if (get_mc(null)) |main_char| {
                if (fn_entity_get_move_comp) |get_move| {
                    active_move_comp = get_move(main_char, null);
                }
                g_main_char_move_comp.store(if (active_move_comp) |mc| @intFromPtr(mc) else 0, .release);

                var tr_opt: ?*anyopaque = null;
                if (fn_entity_get_root_com) |get_root| {
                    if (get_root(main_char, null)) |root_com| {
                        if (fn_root_get_transform) |r_get_tr| {
                            tr_opt = r_get_tr(root_com, null);
                        }
                    }
                }
                g_player_transform.store(if (tr_opt) |tr| @intFromPtr(tr) else 0, .release);
                if (tr_opt) |tr| {
                    if (fn_transform_get_pos) |get_pos| {
                        get_pos(tr, &player_pos, null);
                        g_player_pos = player_pos;
                        flags |= FLAG_PLAYER_VALID;
                    }
                }
            } else {
                g_main_char_move_comp.store(0, .release);
                g_player_transform.store(0, .release);
            }
        }
    } else {
        g_main_char_move_comp.store(0, .release);
        g_player_transform.store(0, .release);
    }

    // 3. Time scale override (restore 1.0 once when deactivated)
    if (fn_time_set_scale) |set_ts| {
        if (@abs(time_scale - 1.0) >= 0.001) {
            set_ts(time_scale, null);
            g_ts_was_active = true;
            flags |= FLAG_TIME_SCALE_ACTIVE;
        } else if (g_ts_was_active) {
            set_ts(1.0, null);
            g_ts_was_active = false;
        }
    }

    // 4. Consume pending teleport
    var do_tp = false;
    var tp_target: [3]f32 = @splat(0.0);
    AcquireSRWLockExclusive(&g_tp_lock);
    if (g_tp_pending) {
        do_tp = true;
        tp_target = g_tp_pos;
        g_tp_pending = false;
    }
    ReleaseSRWLockExclusive(&g_tp_lock);
    if (do_tp) {
        applyTeleportOnMainThread(active_move_comp, tp_target);
        player_pos = tp_target;
        g_player_pos = tp_target;
    }

    if (fly_enabled) flags |= FLAG_FLY_ENABLED;
    if (inf_dash) flags |= FLAG_INF_DASH;
    if (no_cd) flags |= FLAG_NO_CD;
    if (no_cost) flags |= FLAG_NO_COST;
    if (@abs(damage_mult - 1.0) >= 0.001) flags |= FLAG_DAMAGE_MULT_ACTIVE;
    if (inf_ult) flags |= FLAG_INF_ULT;
    if (inf_atb) flags |= FLAG_INF_ATB;
    if (@abs(cam_sens - 1.0) >= 0.001) flags |= FLAG_CAM_SENS_ACTIVE;
    if (no_dither) flags |= FLAG_NO_DITHER;

    // 5. Write seqlock snapshot
    if (g_snap) |snap| {
        AcquireSRWLockExclusive(&g_snap_lock);
        defer ReleaseSRWLockExclusive(&g_snap_lock);

        g_frame_counter +%= 1;
        g_snap_seq +%= 1; // odd = writer active
        @atomicStore(u32, &snap.seq, g_snap_seq, .seq_cst);

        snap.magic = SNAP_MAGIC;
        snap.version = SNAP_VERSION;
        snap.flags = flags;
        snap.screen_width = screen_w;
        snap.screen_height = screen_h;
        snap.view_matrix = view_mat;
        snap.proj_matrix = proj_mat;
        snap.cam_pos = cam_pos;
        snap.cam_fwd = cam_fwd;
        snap.cam_right = cam_right;
        snap.player_pos = player_pos;
        snap.time_scale = time_scale;
        snap.speed_mult = speed_mult;
        snap.fly_speed = fly_speed;
        snap.fov = fov;
        snap.frame_counter = g_frame_counter;
        snap.timestamp_ms = GetTickCount64();
        snap.init_phase = g_init_phase.load(.acquire);
        snap.hook_mask = g_hook_mask.load(.acquire);
        snap.expected_hook_mask = EXPECTED_HOOK_MASK;
        snap.last_error_code = g_last_error_code.load(.acquire);
        snap.host_pid = g_host_pid;
        snap.damage_mult = damage_mult;

        g_snap_seq +%= 1; // even = stable
        @atomicStore(u32, &snap.seq, g_snap_seq, .seq_cst);
    } else {
        g_frame_counter +%= 1;
    }
}

fn hook_DecreaseDashCount(self: *anyopaque, mi: ?*anyopaque) callconv(.c) void {
    if (g_inf_dash.load(.acquire)) return;
    orig_DecreaseDashCount(self, mi);
}

fn hook_OnSprintPressed(self: *anyopaque, need_cost: bool, skip_sprint_pressed: bool, mi: ?*anyopaque) callconv(.c) bool {
    const eff_need_cost = if (g_inf_dash.load(.acquire)) false else need_cost;
    return orig_OnSprintPressed(self, eff_need_cost, skip_sprint_pressed, mi);
}

fn hook_GetGroundMoveMaxSpeed(self: *anyopaque, gait: i32, mi: ?*anyopaque) callconv(.c) f32 {
    const base_speed = orig_GetGroundMoveMaxSpeed(self, gait, mi);
    const mc = g_main_char_move_comp.load(.acquire);
    if (mc != 0 and @intFromPtr(self) == mc) {
        const mult = getAtomicF32(&g_speed_mult_bits);
        if (@abs(mult - 1.0) >= 0.001) {
            return base_speed * mult;
        }
    }
    return base_speed;
}

fn hook_FixedTick(self: *anyopaque, delta_time: f32, mi: ?*anyopaque) callconv(.c) void {
    const mc = g_main_char_move_comp.load(.acquire);
    if (!t_in_fly and g_fly_enabled.load(.acquire) and mc != 0 and @intFromPtr(self) == mc) {
        t_in_fly = true;
        defer t_in_fly = false;

        if (fn_move_set_falling_speed) |set_fall| {
            set_fall(self, 0.0, null);
        }

        var dt = delta_time;
        if (!std.math.isFinite(dt) or dt <= 0.0 or dt > 0.1) dt = 0.0166667;

        const has_cam = g_cam_valid.load(.acquire);
        const fx = if (has_cam) g_cam_fwd[0] else 0.0;
        const fy = if (has_cam) g_cam_fwd[1] else 0.0;
        const fz = if (has_cam) g_cam_fwd[2] else 1.0;
        const rx = if (has_cam) g_cam_right[0] else 1.0;
        const ry = if (has_cam) g_cam_right[1] else 0.0;
        const rz = if (has_cam) g_cam_right[2] else 0.0;

        var dx: f32 = 0.0;
        var dy: f32 = 0.0;
        var dz: f32 = 0.0;

        if (keyDown(0x57)) { // W
            dx += fx;
            dy += fy;
            dz += fz;
        }
        if (keyDown(0x53)) { // S
            dx -= fx;
            dy -= fy;
            dz -= fz;
        }
        if (keyDown(0x44)) { // D
            dx += rx;
            dy += ry;
            dz += rz;
        }
        if (keyDown(0x41)) { // A
            dx -= rx;
            dy -= ry;
            dz -= rz;
        }
        if (keyDown(0x20)) dy += 1.0; // Space
        if (keyDown(0x11)) dy -= 1.0; // Ctrl

        const len_sq = dx * dx + dy * dy + dz * dz;
        if (len_sq > 0.0001) {
            const inv_len = 1.0 / @sqrt(len_sq);
            var spd = getAtomicF32(&g_fly_speed_bits);
            if (keyDown(0x10)) spd *= 2.0; // Shift
            const step = spd * dt * inv_len;

            var pos = g_player_pos;
            const tr_addr = g_player_transform.load(.acquire);
            if (tr_addr != 0) {
                if (fn_transform_get_pos) |get_pos| {
                    get_pos(@ptrFromInt(tr_addr), &pos, null);
                }
            }
            pos[0] += dx * step;
            pos[1] += dy * step;
            pos[2] += dz * step;
            g_player_pos = pos;
            applyTeleportOnMainThread(self, pos);
        }
        return;
    }
    orig_FixedTick(self, delta_time, mi);
}

fn hook_CheckCd(self: *anyopaque, mi: ?*anyopaque) callconv(.c) bool {
    if (g_no_cd.load(.acquire) and isPlayerSkill(self)) return true;
    return orig_CheckCd(self, mi);
}

fn hook_SkillOnTick(self: *anyopaque, delta_time: f32, unscaled_delta_time: f32, mi: ?*anyopaque) callconv(.c) void {
    orig_SkillOnTick(self, delta_time, unscaled_delta_time, mi);
    if (g_no_cd.load(.acquire) and isPlayerSkill(self)) {
        if (fn_skill_set_cd_progress) |set_cd| {
            set_cd(self, 1.0, null);
        }
    }
}

fn hook_CheckCost(self: *anyopaque, mi: ?*anyopaque) callconv(.c) bool {
    if (g_no_cost.load(.acquire) and isPlayerSkill(self)) return true;
    return orig_CheckCost(self, mi);
}

fn hook_ApplyCost(self: *anyopaque, as_skill_cast: bool, mi: ?*anyopaque) callconv(.c) void {
    if (g_no_cost.load(.acquire) and isPlayerSkill(self)) return;
    orig_ApplyCost(self, as_skill_cast, mi);
}

fn hook_CostAtb(
    self: *anyopaque,
    source: ?*anyopaque,
    cost: f32,
    non_returned_atb_cost: ?*f32,
    pause_recover: bool,
    mi: ?*anyopaque,
) callconv(.c) bool {
    if (g_no_cost.load(.acquire) or g_inf_atb.load(.acquire)) {
        if (non_returned_atb_cost) |out_ptr| out_ptr.* = 0.0;
        return true;
    }
    return orig_CostAtb(self, source, cost, non_returned_atb_cost, pause_recover, mi);
}

fn hook_UpdateAtb(self: *anyopaque, delta_time: f32, mi: ?*anyopaque) callconv(.c) void {
    orig_UpdateAtb(self, delta_time, mi);
    if (t_in_atb_hook or !g_inf_atb.load(.acquire)) return;
    t_in_atb_hook = true;
    defer t_in_atb_hook = false;

    const get_max = fn_bm_get_atb_max orelse return;
    const get_atb = fn_bm_get_atb orelse return;
    const set_atb = fn_bm_set_atb orelse return;
    const max_atb = get_max(self, null);
    if (!std.math.isFinite(max_atb) or max_atb <= 0.0) return;
    const cur_atb = get_atb(self, null);
    if (!std.math.isFinite(cur_atb) or cur_atb < max_atb - 0.5) {
        set_atb(self, max_atb, null);
        const n = g_atb_refill_count.fetchAdd(1, .acq_rel) + 1;
        if (shouldLogRateLimited(&g_atb_log_budget, &g_atb_last_log_ms, 3000)) {
            log.info("[atb] refill #{d}: {d:.1} -> {d:.1}", .{ n, cur_atb, max_atb });
        }
    }
}

fn hook_CameraOnInput(self: *anyopaque, delta_x: f32, delta_y: f32, mi: ?*anyopaque) callconv(.c) void {
    const sens = getAtomicF32(&g_cam_sens_bits);
    if (std.math.isFinite(sens) and @abs(sens - 1.0) >= 0.001) {
        orig_CameraOnInput(self, delta_x * sens, delta_y * sens, mi);
        return;
    }
    orig_CameraOnInput(self, delta_x, delta_y, mi);
}

fn hook_GetFinalAttackValue(self: *anyopaque, mi: ?*anyopaque) callconv(.c) f64 {
    const base_val = orig_GetFinalAttackValue(self, mi);
    const mult = getAtomicF32(&g_damage_mult_bits);
    if (@abs(mult - 1.0) < 0.001) return base_val;
    if (t_in_dmg_hook) return base_val;
    if (!std.math.isFinite(base_val) or base_val <= 0.0) return base_val;

    t_in_dmg_hook = true;
    defer t_in_dmg_hook = false;

    const atk_ptr = if (off_dmg_attacker) |off| readObjectPtr(self, off) else null;
    const def_ptr = if (off_dmg_defender) |off| readObjectPtr(self, off) else null;
    const xfer_ptr = if (off_dmg_transferred) |off| readObjectPtr(self, off) else null;
    const dmg_type: i32 = if (off_dmg_type) |off| readI32Field(self, off) else -1;

    const atk = classifyAbility(atk_ptr);
    const def = classifyAbility(def_ptr);
    const xfer = classifyAbility(xfer_ptr);

    if ((atk.friendly or xfer.friendly) and !def.friendly) {
        const scaled = base_val * @as(f64, mult);
        if (!std.math.isFinite(scaled)) return base_val;
        const hit_no = g_dmg_hit_amplified.fetchAdd(1, .acq_rel) + 1;
        if (shouldLogRateLimited(&g_dmg_log_budget_amp, &g_dmg_last_log_amp_ms, 2000)) {
            log.info("[dmg] amplified #{d}: dmgType={d} atkChar={} atkFac={d} xferFac={d} defFac={d} base={d:.1} -> scaled={d:.1} ({d:.2}x)", .{
                hit_no,
                dmg_type,
                atk.is_char,
                atk.faction,
                xfer.faction,
                def.faction,
                base_val,
                scaled,
                mult,
            });
        }
        return scaled;
    }

    const skip_no = g_dmg_hit_skipped.fetchAdd(1, .acq_rel) + 1;
    const reason: []const u8 = if (def.friendly)
        "friendly_target"
    else if (atk_ptr == null and xfer_ptr == null)
        "no_attacker"
    else
        "non_friendly_attacker";
    if (shouldLogRateLimited(&g_dmg_log_budget_skip, &g_dmg_last_log_skip_ms, 5000)) {
        log.info("[dmg] skipped #{d}: reason={s} dmgType={d} atkChar={} atkFac={d} defFac={d} base={d:.1}", .{
            skip_no,
            reason,
            dmg_type,
            atk.is_char,
            atk.faction,
            def.faction,
            base_val,
        });
    }
    return base_val;
}

// ---------------------------------------------------------------------------
// Optional Full Anti-Dither Hooks (character / squad / weapon only;
// non-character building / wall / factory occlusion remains untouched)
// ---------------------------------------------------------------------------

fn isCharacterEntity(entity_opt: ?*anyopaque) bool {
    const ent = entity_opt orelse return false;
    if (fn_entity_get_char_ctrl) |get_cc| {
        if (get_cc(ent, null) != null) return true;
    }
    if (fn_entity_get_character) |get_ch| {
        if (get_ch(ent, null) != null) return true;
    }
    return false;
}

fn isCharacterRenderHelper(rh_opt: ?*anyopaque) bool {
    const rh = rh_opt orelse return false;
    if (off_erh_entity) |off_ent| {
        if (readObjectPtr(rh, off_ent)) |ent| {
            if (isCharacterEntity(ent)) return true;
        }
    }
    if (off_erh_type) |off_t| {
        if (readI32Field(rh, off_t) == RENDER_HELPER_TYPE_CHARACTER) return true;
    }
    return false;
}

fn isModelCharacter(model_comp: *anyopaque) bool {
    if (t_in_dither_hook) return false;
    t_in_dither_hook = true;
    defer t_in_dither_hook = false;
    const get_rh = fn_model_get_render_helper orelse return false;
    return isCharacterRenderHelper(get_rh(model_comp, null));
}

fn hook_ProcessDitherByPitch(self: *anyopaque, mi: ?*anyopaque) callconv(.c) void {
    if (g_no_dither.load(.acquire)) {
        if (!t_in_dither_hook and g_dither_clear_pending.swap(false, .acq_rel)) {
            t_in_dither_hook = true;
            defer t_in_dither_hook = false;
            if (fn_cam_force_clear_dither) |force_clear| {
                force_clear(self, null);
            }
        }
        return;
    }
    orig_ProcessDitherByPitch(self, mi);
}

fn hook_SetEntityDitherAndSaveEntityInfo(self: *anyopaque, entity: ?*anyopaque, opacity: f32, mi: ?*anyopaque) callconv(.c) void {
    if (!t_in_dither_hook and g_no_dither.load(.acquire)) {
        t_in_dither_hook = true;
        const is_char = isCharacterEntity(entity);
        t_in_dither_hook = false;
        if (is_char) return;
    }
    orig_SetEntityDitherAndSaveEntityInfo(self, entity, opacity, mi);
}

fn hook_AddNonEcsCapsuleDither(self: *anyopaque, render_helper: ?*anyopaque, mi: ?*anyopaque) callconv(.c) void {
    if (!t_in_dither_hook and g_no_dither.load(.acquire)) {
        t_in_dither_hook = true;
        const is_char = isCharacterRenderHelper(render_helper);
        t_in_dither_hook = false;
        if (is_char) return;
    }
    orig_AddNonEcsCapsuleDither(self, render_helper, mi);
}

fn hook_SquadSetDitherAlpha(self: *anyopaque, alpha: f32, mi: ?*anyopaque) callconv(.c) void {
    if (g_no_dither.load(.acquire) and std.math.isFinite(alpha) and alpha < 1.0) {
        orig_SquadSetDitherAlpha(self, 1.0, mi);
        return;
    }
    orig_SquadSetDitherAlpha(self, alpha, mi);
}

fn hook_BaseModelSetDitherAlpha(self: *anyopaque, value: f32, source: i32, mi: ?*anyopaque) callconv(.c) void {
    if (g_no_dither.load(.acquire) and std.math.isFinite(value) and value < 1.0) {
        if (source == DITHER_SRC_CAMERA_PITCH or source == DITHER_SRC_NEAR_MAIN_CHAR) {
            orig_BaseModelSetDitherAlpha(self, 1.0, source, mi);
            return;
        }
        if (source == DITHER_SRC_CAMERA_COLLISION and isModelCharacter(self)) {
            orig_BaseModelSetDitherAlpha(self, 1.0, source, mi);
            return;
        }
    }
    orig_BaseModelSetDitherAlpha(self, value, source, mi);
}

fn hook_WeaponSetDitherAlpha(self: *anyopaque, value: f32, source: i32, mi: ?*anyopaque) callconv(.c) void {
    if (g_no_dither.load(.acquire) and std.math.isFinite(value) and value < 1.0 and
        (source == DITHER_SRC_CAMERA_COLLISION or source == DITHER_SRC_CAMERA_PITCH or source == DITHER_SRC_NEAR_MAIN_CHAR))
    {
        orig_WeaponSetDitherAlpha(self, 1.0, source, mi);
        return;
    }
    orig_WeaponSetDitherAlpha(self, value, source, mi);
}

fn hook_EntityRenderHelperSetCameraDither(self: *anyopaque, enable: bool, mi: ?*anyopaque) callconv(.c) void {
    if (!t_in_dither_hook and enable and g_no_dither.load(.acquire)) {
        t_in_dither_hook = true;
        const is_char = isCharacterRenderHelper(self);
        t_in_dither_hook = false;
        if (is_char) {
            orig_EntityRenderHelperSetCameraDither(self, false, mi);
            return;
        }
    }
    orig_EntityRenderHelperSetCameraDither(self, enable, mi);
}

// ---------------------------------------------------------------------------
// Hook installation helpers (isolated so partial failure still survives)
// ---------------------------------------------------------------------------

fn installOptionalDitherHook(
    comptime T: type,
    m: ?Il2cpp.Method,
    replacement: T,
    out_orig: *T,
    bit: u32,
    label: []const u8,
) void {
    const method = m orelse {
        log.warn("Optional dither hook target not found: {s}", .{label});
        return;
    };
    if (method.address == 0) {
        log.warn("Optional dither hook target address is null: {s}", .{label});
        return;
    }
    out_orig.* = interceptor.hook(T, method.address, replacement) catch |err| {
        log.warn("Optional dither hook install failed for {s}: {s}", .{ label, @errorName(err) });
        return;
    };
    _ = g_dither_hook_mask.fetchOr(bit, .acq_rel);
}

fn installHook(
    comptime T: type,
    m: ?Il2cpp.Method,
    replacement: T,
    out_orig: *T,
    bit: u32,
    label: []const u8,
) void {
    const method = m orelse {
        log.warn("Hook target not found: {s}", .{label});
        return;
    };
    if (method.address == 0) {
        log.warn("Hook target address is null: {s}", .{label});
        return;
    }
    out_orig.* = interceptor.hook(T, method.address, replacement) catch |err| {
        log.warn("Hook install failed for {s}: {s}", .{ label, @errorName(err) });
        return;
    };
    recordHookBit(bit);
}

pub fn init(il2cpp_ptr: *const Il2cpp, dom: Il2cpp.Domain) !void {
    if (!acquireProcessMutex()) return;
    if (g_initialized.swap(true, .acq_rel)) return;

    g_host_pid = GetCurrentProcessId();
    g_il2cpp = il2cpp_ptr;
    g_domain = dom;
    InitializeSRWLock(&g_tp_lock);
    InitializeSRWLock(&g_snap_lock);
    g_init_phase.store(PHASE_STARTING, .release);

    const shm_ok = initSharedMemory();
    if (shm_ok) {
        g_init_phase.store(PHASE_SHM_MAPPED, .release);
        publishDiagnosticSnapshot();
    } else {
        g_last_error_code.store(ERR_SHM_FAIL, .release);
        g_init_phase.store(PHASE_FAILED, .release);
    }

    if (CreateThread(null, 0, tcpServerThread, null, 0, null)) |th| {
        _ = CloseHandle(th);
    } else {
        log.warn("Failed to spawn TCP control server thread.", .{});
        AcquireSRWLockExclusive(&g_snap_lock);
        _ = g_last_error_code.cmpxchgStrong(ERR_OK, ERR_TCP_THREAD_FAIL, .acq_rel, .acquire);
        if (g_snap) |snap| publishDiagnosticSnapshotLocked(snap);
        ReleaseSRWLockExclusive(&g_snap_lock);
    }

    const common_img = openImage("Common.Beyond.dll");
    const gameplay_img = openImage("Gameplay.Beyond.dll");
    const unity_core_img = openImage("UnityEngine.CoreModule.dll");

    // Resolve unhooked Unity helpers
    fn_cam_get_main = methodPtr(@TypeOf(fn_cam_get_main.?), findMethod(unity_core_img, "UnityEngine", "Camera", "get_main", 0));
    fn_cam_get_w2c_injected = methodPtr(@TypeOf(fn_cam_get_w2c_injected.?), findMethod(unity_core_img, "UnityEngine", "Camera", "get_worldToCameraMatrix_Injected", 1));
    fn_cam_get_proj_injected = methodPtr(@TypeOf(fn_cam_get_proj_injected.?), findMethod(unity_core_img, "UnityEngine", "Camera", "get_projectionMatrix_Injected", 1));
    fn_cam_get_pixel_width = methodPtr(@TypeOf(fn_cam_get_pixel_width.?), findMethod(unity_core_img, "UnityEngine", "Camera", "get_pixelWidth", 0));
    fn_cam_get_pixel_height = methodPtr(@TypeOf(fn_cam_get_pixel_height.?), findMethod(unity_core_img, "UnityEngine", "Camera", "get_pixelHeight", 0));
    fn_cam_set_fov = methodPtr(@TypeOf(fn_cam_set_fov.?), findMethod(unity_core_img, "UnityEngine", "Camera", "set_fieldOfView", 1));
    fn_comp_get_transform = methodPtr(@TypeOf(fn_comp_get_transform.?), findMethod(unity_core_img, "UnityEngine", "Component", "get_transform", 0));
    fn_transform_get_pos = methodPtr(@TypeOf(fn_transform_get_pos.?), findMethod(unity_core_img, "UnityEngine", "Transform", "get_position_Injected", 1));
    fn_transform_set_pos = methodPtr(@TypeOf(fn_transform_set_pos.?), findMethod(unity_core_img, "UnityEngine", "Transform", "set_position_Injected", 1));
    fn_time_set_scale = methodPtr(@TypeOf(fn_time_set_scale.?), findMethod(unity_core_img, "UnityEngine", "Time", "set_timeScale", 1));

    // Resolve unhooked gameplay helpers
    fn_gi_is_in_gameplay = methodPtr(@TypeOf(fn_gi_is_in_gameplay.?), findMethod(gameplay_img, "Beyond.Gameplay", "GameInstance", "get_isInGameplay", 0));
    fn_gi_get_player = methodPtr(@TypeOf(fn_gi_get_player.?), findMethod(gameplay_img, "Beyond.Gameplay", "GameInstance", "get_player", 0));
    fn_gi_get_player_ctrl = methodPtr(@TypeOf(fn_gi_get_player_ctrl.?), findMethod(gameplay_img, "Beyond.Gameplay", "GameInstance", "get_playerController", 0));
    off_player_squad_mgr = findClassFieldOffset(gameplay_img, "Beyond.Gameplay", "GamePlayer", "squadManager");
    fn_squad_get_slot_count = methodPtr(@TypeOf(fn_squad_get_slot_count.?), findMethod(gameplay_img, "Beyond.Gameplay.Core", "SquadManager", "get_slotCount", 0));
    fn_squad_get_member = methodPtr(@TypeOf(fn_squad_get_member.?), findMethod(gameplay_img, "Beyond.Gameplay.Core", "SquadManager", "GetMemberBySlot", 1));
    fn_entity_get_ability = methodPtr(@TypeOf(fn_entity_get_ability.?), findMethod(gameplay_img, "Beyond.Gameplay.Core", "Entity", "get_abilityCom", 0));
    fn_ability_get_ult_sp = methodPtr(@TypeOf(fn_ability_get_ult_sp.?), findMethod(gameplay_img, "Beyond.Gameplay.Core", "AbilitySystem", "get_ultimateSp", 0));
    fn_ability_set_ult_sp = methodPtr(@TypeOf(fn_ability_set_ult_sp.?), findMethod(gameplay_img, "Beyond.Gameplay.Core", "AbilitySystem", "set_ultimateSp", 1));
    fn_ability_get_max_ult_sp = methodPtr(@TypeOf(fn_ability_get_max_ult_sp.?), findMethod(gameplay_img, "Beyond.Gameplay.Core", "AbilitySystem", "get_maxUltimateSp", 0));
    fn_bm_get_atb = methodPtr(@TypeOf(fn_bm_get_atb.?), findMethod(gameplay_img, "Beyond.Gameplay.Core", "BattleManager", "get_atb", 0));
    fn_bm_set_atb = methodPtr(@TypeOf(fn_bm_set_atb.?), findMethod(gameplay_img, "Beyond.Gameplay.Core", "BattleManager", "set_atb", 1));
    fn_bm_get_atb_max = methodPtr(@TypeOf(fn_bm_get_atb_max.?), findMethod(gameplay_img, "Beyond.Gameplay.Core", "BattleManager", "get_atbMax", 0));
    log.info("Squad/ATB helpers: off_squad={?} get_ult={} set_ult={} set_atb={}", .{
        off_player_squad_mgr,
        fn_ability_get_ult_sp != null,
        fn_ability_set_ult_sp != null,
        fn_bm_set_atb != null,
    });
    fn_pc_get_main_char = methodPtr(@TypeOf(fn_pc_get_main_char.?), findMethod(gameplay_img, "Beyond.Gameplay.Core", "PlayerController", "GetMainCharacter", 0));
    fn_pc_get_max_dash = methodPtr(@TypeOf(fn_pc_get_max_dash.?), findMethod(gameplay_img, "Beyond.Gameplay.Core", "PlayerController", "get_maxDashCount", 0));
    fn_pc_set_curr_dash = methodPtr(@TypeOf(fn_pc_set_curr_dash.?), findMethod(gameplay_img, "Beyond.Gameplay.Core", "PlayerController", "set_currentDashCount", 1));
    fn_pc_set_dash_overdraft = methodPtr(@TypeOf(fn_pc_set_dash_overdraft.?), findMethod(gameplay_img, "Beyond.Gameplay.Core", "PlayerController", "set_isInDashOverdraft", 1));
    fn_entity_get_move_comp = methodPtr(@TypeOf(fn_entity_get_move_comp.?), findMethod(gameplay_img, "Beyond.Gameplay.Core", "Entity", "get_movementComponent", 0));
    fn_entity_get_root_com = methodPtr(@TypeOf(fn_entity_get_root_com.?), findMethod(gameplay_img, "Beyond.Gameplay.Core", "Entity", "get_rootCom", 0));
    fn_root_get_transform = methodPtr(@TypeOf(fn_root_get_transform.?), findMethod(gameplay_img, "Beyond.Gameplay.Core", "RootComponent", "get_transform", 0));
    fn_move_set_falling_speed = methodPtr(@TypeOf(fn_move_set_falling_speed.?), findMethod(gameplay_img, "Beyond.Gameplay.Core", "MovementComponent", "set_fallingSpeed", 1));
    m_move_teleport_to = findMethod(gameplay_img, "Beyond.Gameplay.Core", "MovementComponent", "TeleportTo", 2);
    fn_skill_get_owner = methodPtr(@TypeOf(fn_skill_get_owner.?), findMethod(gameplay_img, "Beyond.Gameplay.Core", "Skill", "get_owner", 0));
    fn_skill_set_cd_progress = methodPtr(@TypeOf(fn_skill_set_cd_progress.?), findMethod(gameplay_img, "Beyond.Gameplay.Core", "Skill", "SetCdProgress", 1));
    fn_ability_get_char_ctrl = methodPtr(@TypeOf(fn_ability_get_char_ctrl.?), findMethod(gameplay_img, "Beyond.Gameplay.Core", "AbilitySystem", "get_characterCtrl", 0));
    fn_ability_get_faction_index = methodPtr(@TypeOf(fn_ability_get_faction_index.?), findMethod(gameplay_img, "Beyond.Gameplay.Core", "AbilitySystem", "get_factionIndex", 0));

    off_dmg_attacker = findValueTypeFieldOffset(gameplay_img, "Beyond.Gameplay.Core", "DamagePackData", "attacker");
    off_dmg_defender = findValueTypeFieldOffset(gameplay_img, "Beyond.Gameplay.Core", "DamagePackData", "defender");
    off_dmg_transferred = findValueTypeFieldOffset(gameplay_img, "Beyond.Gameplay.Core", "DamagePackData", "transferredSource");
    off_dmg_type = findValueTypeFieldOffset(gameplay_img, "Beyond.Gameplay.Core", "DamagePackData", "damageType");
    log.info("DamagePackData offsets: attacker={?} defender={?} transferred={?} dmgType={?}", .{
        off_dmg_attacker,
        off_dmg_defender,
        off_dmg_transferred,
        off_dmg_type,
    });

    // Resolve optional anti-dither helpers & offsets
    fn_cam_force_clear_dither = methodPtr(@TypeOf(fn_cam_force_clear_dither.?), findMethod(gameplay_img, "Beyond.Gameplay.View", "CameraMono", "ForceClearDither", 0));
    fn_entity_get_char_ctrl = methodPtr(@TypeOf(fn_entity_get_char_ctrl.?), findMethod(gameplay_img, "Beyond.Gameplay.Core", "Entity", "get_charCtrl", 0));
    fn_entity_get_character = methodPtr(@TypeOf(fn_entity_get_character.?), findMethod(gameplay_img, "Beyond.Gameplay.Core", "Entity", "get_character", 0));
    fn_model_get_render_helper = methodPtr(@TypeOf(fn_model_get_render_helper.?), findMethod(gameplay_img, "Beyond.Gameplay.View", "BaseModelComponent", "get_entityRenderHelper", 0));
    off_erh_entity = findClassFieldOffset(gameplay_img, "Beyond.Gameplay.View", "EntityRenderHelper", "m_entity");
    off_erh_type = findClassFieldOffset(gameplay_img, "Beyond.Gameplay.View", "EntityRenderHelper", "m_renderHelperType");

    // Install each hook independently
    if (shm_ok) {
        g_init_phase.store(PHASE_HOOKS_INSTALLING, .release);
        publishDiagnosticSnapshot();
    }

    installHook(@TypeOf(orig_LateUpdate), findMethod(common_img, "Beyond", "TimeManager", "LateUpdate", 0), hook_LateUpdate, &orig_LateUpdate, HOOK_LATE_UPDATE, "TimeManager.LateUpdate(0)");
    installHook(@TypeOf(orig_DecreaseDashCount), findMethod(gameplay_img, "Beyond.Gameplay.Core", "PlayerController", "DecreaseDashCount", 0), hook_DecreaseDashCount, &orig_DecreaseDashCount, HOOK_DECREASE_DASH, "PlayerController.DecreaseDashCount(0)");
    installHook(@TypeOf(orig_OnSprintPressed), findMethod(gameplay_img, "Beyond.Gameplay.Core", "PlayerController", "OnSprintPressed", 2), hook_OnSprintPressed, &orig_OnSprintPressed, HOOK_ON_SPRINT, "PlayerController.OnSprintPressed(2)");
    installHook(@TypeOf(orig_GetGroundMoveMaxSpeed), findMethod(gameplay_img, "Beyond.Gameplay.Core", "MovementComponent", "GetGroundMoveMaxSpeed", 1), hook_GetGroundMoveMaxSpeed, &orig_GetGroundMoveMaxSpeed, HOOK_MOVE_SPEED, "MovementComponent.GetGroundMoveMaxSpeed(1)");
    installHook(@TypeOf(orig_FixedTick), findMethod(gameplay_img, "Beyond.Gameplay.Core", "MovementComponent", "FixedTick", 1), hook_FixedTick, &orig_FixedTick, HOOK_FIXED_TICK, "MovementComponent.FixedTick(1)");
    installHook(@TypeOf(orig_CheckCd), findMethod(gameplay_img, "Beyond.Gameplay.Core", "Skill", "CheckCd", 0), hook_CheckCd, &orig_CheckCd, HOOK_CHECK_CD, "Skill.CheckCd(0)");
    installHook(@TypeOf(orig_SkillOnTick), findMethod(gameplay_img, "Beyond.Gameplay.Core", "Skill", "OnTick", 2), hook_SkillOnTick, &orig_SkillOnTick, HOOK_SKILL_ON_TICK, "Skill.OnTick(2)");
    installHook(@TypeOf(orig_CheckCost), findMethod(gameplay_img, "Beyond.Gameplay.Core", "Skill", "CheckCost", 0), hook_CheckCost, &orig_CheckCost, HOOK_CHECK_COST, "Skill.CheckCost(0)");
    installHook(@TypeOf(orig_ApplyCost), findMethod(gameplay_img, "Beyond.Gameplay.Core", "Skill", "_ApplyCost", 1), hook_ApplyCost, &orig_ApplyCost, HOOK_APPLY_COST, "Skill._ApplyCost(1)");
    installHook(@TypeOf(orig_CostAtb), findMethod(gameplay_img, "Beyond.Gameplay.Core", "BattleManager", "CostAtb", 4), hook_CostAtb, &orig_CostAtb, HOOK_COST_ATB, "BattleManager.CostAtb(4)");
    installHook(@TypeOf(orig_GetFinalAttackValue), findMethod(gameplay_img, "Beyond.Gameplay.Core", "DamagePackData", "GetFinalAttackValue", 0), hook_GetFinalAttackValue, &orig_GetFinalAttackValue, HOOK_DAMAGE_MULT, "DamagePackData.GetFinalAttackValue(0)");
    installHook(@TypeOf(orig_UpdateAtb), findMethod(gameplay_img, "Beyond.Gameplay.Core", "BattleManager", "_UpdateAtb", 1), hook_UpdateAtb, &orig_UpdateAtb, HOOK_UPDATE_ATB, "BattleManager._UpdateAtb(1)");
    installHook(@TypeOf(orig_CameraOnInput), findMethod(gameplay_img, "Beyond.Gameplay.View", "LevelCameraController", "OnInput", 2), hook_CameraOnInput, &orig_CameraOnInput, HOOK_CAM_ON_INPUT, "LevelCameraController.OnInput(2)");

    // Optional best-effort anti-dither hooks (pitch + zoom-in trace + capsule + squad + weapon + camera dither)
    installOptionalDitherHook(@TypeOf(orig_ProcessDitherByPitch), findMethod(gameplay_img, "Beyond.Gameplay.View", "CameraMono", "_ProcessDitherByPitch", 0), hook_ProcessDitherByPitch, &orig_ProcessDitherByPitch, DITHER_HOOK_PITCH, "CameraMono._ProcessDitherByPitch(0)");
    installOptionalDitherHook(@TypeOf(orig_SetEntityDitherAndSaveEntityInfo), findMethod(gameplay_img, "Beyond.Gameplay.View", "CameraMono", "_SetEntityDitherAndSaveEntityInfo", 2), hook_SetEntityDitherAndSaveEntityInfo, &orig_SetEntityDitherAndSaveEntityInfo, DITHER_HOOK_ENTITY_TRACE, "CameraMono._SetEntityDitherAndSaveEntityInfo(2)");
    installOptionalDitherHook(@TypeOf(orig_AddNonEcsCapsuleDither), findMethod(gameplay_img, "Beyond.Gameplay.View", "CameraMono", "_AddNonEcsCapsuleDitherRenderHelper", 1), hook_AddNonEcsCapsuleDither, &orig_AddNonEcsCapsuleDither, DITHER_HOOK_CAPSULE_RH, "CameraMono._AddNonEcsCapsuleDitherRenderHelper(1)");
    installOptionalDitherHook(@TypeOf(orig_SquadSetDitherAlpha), findMethod(gameplay_img, "Beyond.Gameplay.Core", "SquadDither", "_SetDitherAlpha", 1), hook_SquadSetDitherAlpha, &orig_SquadSetDitherAlpha, DITHER_HOOK_SQUAD, "SquadDither._SetDitherAlpha(1)");
    installOptionalDitherHook(@TypeOf(orig_BaseModelSetDitherAlpha), findMethod(gameplay_img, "Beyond.Gameplay.View", "BaseModelComponent", "SetDitherAlpha", 2), hook_BaseModelSetDitherAlpha, &orig_BaseModelSetDitherAlpha, DITHER_HOOK_MODEL_ALPHA, "BaseModelComponent.SetDitherAlpha(2)");
    installOptionalDitherHook(@TypeOf(orig_WeaponSetDitherAlpha), findMethod(gameplay_img, "Beyond.Gameplay.View", "WeaponComponent", "SetDitherAlpha", 2), hook_WeaponSetDitherAlpha, &orig_WeaponSetDitherAlpha, DITHER_HOOK_WEAPON_ALPHA, "WeaponComponent.SetDitherAlpha(2)");
    installOptionalDitherHook(@TypeOf(orig_EntityRenderHelperSetCameraDither), findMethod(gameplay_img, "Beyond.Gameplay.View", "EntityRenderHelper", "SetCameraDither", 1), hook_EntityRenderHelperSetCameraDither, &orig_EntityRenderHelperSetCameraDither, DITHER_HOOK_CAM_DITHER, "EntityRenderHelper.SetCameraDither(1)");

    log.info("Anti-dither hooks: mask=0x{x}/0x7f no_dither={} force_clear={} char_ctrl={} erh_ent={?} erh_type={?}", .{
        g_dither_hook_mask.load(.acquire),
        g_no_dither.load(.acquire),
        fn_cam_force_clear_dither != null,
        fn_entity_get_char_ctrl != null,
        off_erh_entity,
        off_erh_type,
    });

    const mask = g_hook_mask.load(.acquire);
    {
        AcquireSRWLockExclusive(&g_snap_lock);
        defer ReleaseSRWLockExclusive(&g_snap_lock);

        if (!shm_ok) {
            g_last_error_code.store(ERR_SHM_FAIL, .release);
            g_init_phase.store(if (mask == 0) PHASE_FAILED else PHASE_DEGRADED, .release);
        } else {
            const prev_err = g_last_error_code.load(.acquire);
            if ((mask & HOOK_LATE_UPDATE) == 0) {
                g_last_error_code.store(ERR_MISSING_LATE_UPDATE, .release);
                g_init_phase.store(if (mask == 0) PHASE_FAILED else PHASE_DEGRADED, .release);
            } else if (mask != EXPECTED_HOOK_MASK) {
                g_last_error_code.store(ERR_PARTIAL_HOOKS, .release);
                g_init_phase.store(PHASE_DEGRADED, .release);
            } else if (prev_err == ERR_TCP_BIND_FAIL or prev_err == ERR_TCP_THREAD_FAIL) {
                g_init_phase.store(PHASE_DEGRADED, .release);
            } else {
                g_init_phase.store(PHASE_READY, .release);
            }
            if (g_snap) |snap| publishDiagnosticSnapshotLocked(snap);
        }
    }

    log.info("TrainerBridge initialized (phase={d}, hook_mask=0x{x}, err={d}).", .{
        g_init_phase.load(.acquire),
        mask,
        g_last_error_code.load(.acquire),
    });
}
'''


def _check_lrc_local_trainer_bridge() -> bool:
    raw = CLIENT_ROOT_FILE.read_bytes()
    return (
        CLIENT_TRAINER_BRIDGE_FILE.is_file()
        and CLIENT_TRAINER_BRIDGE_FILE.read_bytes() == TRAINER_BRIDGE_ZIG.encode("utf-8")
        and TRAINER_BRIDGE_MARKER in raw
        and DITHER_DELEGATE_MARKER in raw
    )


def _apply_lrc_local_trainer_bridge() -> str:
    actions: list[str] = []
    bridge_bytes = TRAINER_BRIDGE_ZIG.encode("utf-8")
    if not CLIENT_TRAINER_BRIDGE_FILE.is_file() or CLIENT_TRAINER_BRIDGE_FILE.read_bytes() != bridge_bytes:
        CLIENT_TRAINER_BRIDGE_FILE.write_bytes(bridge_bytes)
        actions.append("wrote client/src/trainer_bridge.zig")

    raw = CLIENT_ROOT_FILE.read_bytes()
    root_changed = False
    nl = _detect_nl(raw)

    def j(lines: list[bytes]) -> bytes:
        return nl.join(lines)

    if TRAINER_BRIDGE_MARKER not in raw:
        old_import = b'const Il2cpp = @import("Il2cpp.zig");'
        new_import = j(
            [
                b'const Il2cpp = @import("Il2cpp.zig");',
                b'const TrainerBridge = @import("trainer_bridge.zig");',
            ]
        )
        raw = _replace_once(raw, old_import, new_import, "root.zig TrainerBridge import")

        old_after_goon = j(
            [
                b"    GoonCameraPatch.init() catch |err| {",
                b'        log.warn("GoonCameraPatch skipped: {t}", .{err});',
                b"    };",
            ]
        )
        new_after_goon = j(
            [
                b"    GoonCameraPatch.init() catch |err| {",
                b'        log.warn("GoonCameraPatch skipped: {t}", .{err});',
                b"    };",
                b'    log.info("step: TrainerBridge", .{});',
                b"    TrainerBridge.init(&il2cpp, domain) catch |err| {",
                b'        log.warn("TrainerBridge init skipped: {s}", .{@errorName(err)});',
                b"    };",
            ]
        )
        raw = _replace_once(raw, old_after_goon, new_after_goon, "root.zig TrainerBridge.init call")
        root_changed = True

    if DITHER_DELEGATE_MARKER not in raw:
        old_dither_struct = j(
            [
                b"pub const DitherPatch = struct {",
                b"    var force_clear: *const fn (instance: *anyopaque) callconv(.c) void = undefined;",
                b"",
                b"    pub fn init() !void {",
                b'        const gameplay_asm = il2cpp.domain_assembly_open(domain, "Gameplay.Beyond.dll") orelse return error.SymbolNotFound;',
                b"        const gameplay_module = il2cpp.assembly_get_image(gameplay_asm);",
                b'        const camera_mono = il2cpp.class_from_name(gameplay_module, "Beyond.Gameplay.View", "CameraMono") orelse return error.SymbolNotFound;',
                b'        const process_pitch = il2cpp.class_get_method_from_name(camera_mono, "_ProcessDitherByPitch", 0) orelse return error.SymbolNotFound;',
                b'        const force_clear_method = il2cpp.class_get_method_from_name(camera_mono, "ForceClearDither", 0) orelse return error.SymbolNotFound;',
                b"        force_clear = @ptrFromInt(force_clear_method.address);",
                b"",
                b"        interceptor.replace(process_pitch.address, process_dither);",
                b"    }",
                b"",
                b"    fn process_dither(instance: *anyopaque) callconv(.c) void {",
                b"        force_clear(instance);",
                b"    }",
                b"};",
            ]
        )
        new_dither_struct = j(
            [
                b"pub const DitherPatch = struct {",
                b"    pub fn init() !void {",
                b"        const log = std.log.scoped(.lr);",
                b'        log.info("DitherPatch delegated to TrainerBridge (runtime-toggleable full anti-dither).", .{});',
                b"    }",
                b"};",
            ]
        )
        raw = _replace_once(raw, old_dither_struct, new_dither_struct, "root.zig DitherPatch delegation")
        root_changed = True

    if root_changed:
        CLIENT_ROOT_FILE.write_bytes(raw)
        actions.append("patched client/src/root.zig")

    return ", ".join(actions) if actions else "already applied"


INTERCEPTOR_ZIG = r'''const std = @import("std");
const windows = std.os.windows;

const MEMORY_BASIC_INFORMATION = extern struct {
    BaseAddress: ?*anyopaque,
    AllocationBase: ?*anyopaque,
    AllocationProtect: windows.DWORD,
    PartitionId: u16,
    RegionSize: usize,
    State: windows.DWORD,
    Protect: windows.DWORD,
    Type: windows.DWORD,
};

comptime {
    if (@sizeOf(MEMORY_BASIC_INFORMATION) != 48) {
        @compileError("MEMORY_BASIC_INFORMATION must be exactly 48 bytes on x64 Windows!");
    }
}

extern "kernel32" fn VirtualProtect(
    ?*anyopaque,
    windows.SIZE_T,
    windows.PAGE,
    *windows.PAGE,
) callconv(.winapi) void;
extern "kernel32" fn VirtualAlloc(
    ?*anyopaque,
    windows.SIZE_T,
    windows.DWORD,
    windows.PAGE,
) callconv(.winapi) ?*anyopaque;
extern "kernel32" fn VirtualFree(
    lpAddress: ?*anyopaque,
    dwSize: usize,
    dwFreeType: windows.DWORD,
) callconv(.winapi) windows.BOOL;
extern "kernel32" fn VirtualQuery(
    lpAddress: ?*const anyopaque,
    lpBuffer: *MEMORY_BASIC_INFORMATION,
    dwLength: usize,
) callconv(.winapi) usize;

const MEM_COMMIT: windows.DWORD = 0x1000;
const MEM_RESERVE: windows.DWORD = 0x2000;
const MEM_RELEASE: windows.DWORD = 0x8000;
const MEM_FREE: windows.DWORD = 0x10000;
const ALLOC_GRANULARITY: usize = 0x10000;
const MAX_NEAR_DISTANCE: usize = 0x7800_0000; // ~1.875 GiB
const HOOK_SIZE: usize = 12;

pub fn replace(address: usize, comptime replacement: anytype) void {
    const trampoline_size: usize = 12;
    const replacement_address = &replacement;

    var permissions: windows.PAGE = .{ .EXECUTE_READWRITE = true };
    VirtualProtect(@ptrFromInt(address), trampoline_size, permissions, &permissions);

    const location: [*]u8 = @ptrFromInt(address);
    var writer: std.Io.Writer = .fixed(location[0..12]);
    writer.writeAll(&.{ 0x48, 0xB8 }) catch unreachable; // mov ${}, %rax
    writer.writeInt(u64, @intFromPtr(replacement_address), .little) catch unreachable; // ${}
    writer.writeAll(&.{ 0x50, 0xC3 }) catch unreachable; // push %rax; ret

    VirtualProtect(@ptrFromInt(address), trampoline_size, permissions, &permissions);
}

pub fn write(address: usize, data: []const u8) void {
    var permissions: windows.PAGE = .{ .EXECUTE_READWRITE = true };
    VirtualProtect(@ptrFromInt(address), data.len, permissions, &permissions);
    const location: [*]u8 = @ptrFromInt(address);
    @memcpy(location[0..data.len], data);
    VirtualProtect(@ptrFromInt(address), data.len, permissions, &permissions);
}

fn jumpRax(target: usize) [12]u8 {
    var b: [12]u8 = undefined;
    b[0..2].* = .{ 0x48, 0xB8 };
    std.mem.writeInt(u64, b[2..10], target, .little);
    b[10..12].* = .{ 0xFF, 0xE0 };
    return b;
}

fn jumpAbs(target: usize) [14]u8 {
    var b: [14]u8 = undefined;
    b[0..6].* = .{ 0xFF, 0x25, 0, 0, 0, 0 };
    std.mem.writeInt(u64, b[6..14], target, .little);
    return b;
}

fn alignForwardGranularity(addr: usize) ?usize {
    const rem = addr % ALLOC_GRANULARITY;
    if (rem == 0) return addr;
    const add = ALLOC_GRANULARITY - rem;
    if (addr > std.math.maxInt(usize) - add) return null;
    return addr + add;
}

fn inNearRange(addr: usize, target: usize) bool {
    const diff = if (addr >= target) addr - target else target - addr;
    return diff <= MAX_NEAR_DISTANCE;
}

fn allocNear(target: usize, size: usize) ?*anyopaque {
    const min_addr: usize = @max(@as(usize, ALLOC_GRANULARITY), target -| MAX_NEAR_DISTANCE);
    const max_addr: usize = target +| MAX_NEAR_DISTANCE;

    // Upward scan from target
    if (alignForwardGranularity(target)) |start_up| {
        var addr = start_up;
        var iters: usize = 0;
        while (iters < 4096 and addr <= max_addr) : (iters += 1) {
            var mbi: MEMORY_BASIC_INFORMATION = undefined;
            if (VirtualQuery(@ptrFromInt(addr), &mbi, @sizeOf(MEMORY_BASIC_INFORMATION)) == 0) break;
            if (mbi.RegionSize == 0) break;
            const base = @intFromPtr(mbi.BaseAddress);
            const region_end = base +| mbi.RegionSize;
            if (mbi.State == MEM_FREE) {
                if (alignForwardGranularity(@max(addr, base))) |cand| {
                    if (cand >= base and cand <= max_addr and region_end > cand and (region_end - cand) >= size and inNearRange(cand, target)) {
                        if (VirtualAlloc(@ptrFromInt(cand), size, MEM_COMMIT | MEM_RESERVE, .{ .EXECUTE_READWRITE = true })) |p| {
                            return p;
                        }
                        if (cand > std.math.maxInt(usize) - ALLOC_GRANULARITY) break;
                        const step = cand + ALLOC_GRANULARITY;
                        if (step <= addr) break;
                        addr = step;
                        continue;
                    }
                }
            }
            const next = alignForwardGranularity(region_end) orelse break;
            if (next <= addr) break;
            addr = next;
        }
    }

    // Downward scan from target
    var addr_opt: ?usize = std.mem.alignBackward(usize, target, ALLOC_GRANULARITY);
    var iters: usize = 0;
    while (iters < 4096) : (iters += 1) {
        const cur = addr_opt orelse break;
        if (cur < min_addr) break;
        var mbi: MEMORY_BASIC_INFORMATION = undefined;
        if (VirtualQuery(@ptrFromInt(cur), &mbi, @sizeOf(MEMORY_BASIC_INFORMATION)) == 0) break;
        if (mbi.RegionSize == 0) break;
        const base = @intFromPtr(mbi.BaseAddress);
        const region_end = base +| mbi.RegionSize;
        if (mbi.State == MEM_FREE and region_end > base) {
            const max_cand_raw = @min(cur, region_end -| size);
            const cand = std.mem.alignBackward(usize, max_cand_raw, ALLOC_GRANULARITY);
            if (cand >= base and cand >= min_addr and region_end > cand and (region_end - cand) >= size and inNearRange(cand, target)) {
                if (VirtualAlloc(@ptrFromInt(cand), size, MEM_COMMIT | MEM_RESERVE, .{ .EXECUTE_READWRITE = true })) |p| {
                    return p;
                }
                if (cand < min_addr +| ALLOC_GRANULARITY) break;
                const step = cand - ALLOC_GRANULARITY;
                if (step >= cur) break;
                addr_opt = step;
                continue;
            }
        }
        if (base <= min_addr or base < ALLOC_GRANULARITY) break;
        const next_down = base - ALLOC_GRANULARITY;
        if (next_down >= cur) break;
        addr_opt = next_down;
    }

    return null;
}

const RelocKind = enum { none, rip_rel, call_rel32, jmp_rel32 };

const DecodedInsn = struct {
    len: usize,
    reloc: RelocKind = .none,
    disp_offset: usize = 0,
};

fn decodeInstruction(b: *const [15]u8) !DecodedInsn {
    var i: usize = 0;
    var opsize16 = false;
    var rex_w = false;

    while (i < b.len) : (i += 1) switch (b[i]) {
        0x66 => opsize16 = true,
        0x40...0x4F => rex_w = (b[i] & 8) != 0,
        0x67, 0xF0, 0xF2, 0xF3, 0x2E, 0x36, 0x3E, 0x26, 0x64, 0x65 => {},
        else => break,
    };

    if (i >= b.len) return error.InvalidLength;
    var op = b[i];
    i += 1;
    const two_byte = op == 0x0F;
    if (two_byte) {
        if (i >= b.len) return error.InvalidLength;
        op = b[i];
        i += 1;
    }

    const imm32: usize = if (opsize16) 2 else 4;
    var has_modrm = false;
    var imm: usize = 0;
    var reloc: RelocKind = .none;
    var disp_offset: usize = 0;

    if (!two_byte) switch (op) {
        0x00...0x3B => {
            const low = op & 7;
            if (low < 4) {
                has_modrm = true;
            } else if (low == 4) {
                imm = 1;
            } else if (low == 5) {
                imm = imm32;
            } else {
                return error.Unsupported;
            }
        },
        0x63, 0x84...0x8B, 0x8D, 0xD0...0xD3, 0xFE, 0xFF => has_modrm = true,
        0x69 => {
            has_modrm = true;
            imm = imm32;
        },
        0x6B, 0x80, 0x83, 0xC0, 0xC1, 0xC6 => {
            has_modrm = true;
            imm = 1;
        },
        0x81, 0xC7 => {
            has_modrm = true;
            imm = imm32;
        },
        0xF6, 0xF7 => {
            if (i >= b.len) return error.InvalidLength;
            has_modrm = true;
            if (((b[i] >> 3) & 7) < 2) imm = if (op == 0xF6) 1 else imm32;
        },
        0x50...0x5F, 0x90, 0x98, 0x99, 0xC3, 0xCC => {},
        0x68 => imm = imm32,
        0x6A, 0xB0...0xB7 => imm = 1,
        0xB8...0xBF => imm = if (rex_w) 8 else imm32,
        0xE8 => {
            if (i + 4 > b.len) return error.InvalidLength;
            return .{ .len = i + 4, .reloc = .call_rel32, .disp_offset = i };
        },
        0xE9 => {
            if (i + 4 > b.len) return error.InvalidLength;
            return .{ .len = i + 4, .reloc = .jmp_rel32, .disp_offset = i };
        },
        0x70...0x7F, 0xEB => return error.Unsupported,
        else => return error.Unsupported,
    } else switch (op) {
        0x80...0x8F => return error.Unsupported,
        0x10...0x17, 0x1F, 0x28, 0x29, 0x2E, 0x2F, 0x40...0x4F, 0x51...0x5F, 0x6E, 0x6F, 0x7E, 0x7F, 0x90...0x9F, 0xAF, 0xB6, 0xB7, 0xBE, 0xBF => has_modrm = true,
        else => return error.Unsupported,
    }

    if (has_modrm) {
        if (i >= b.len) return error.InvalidLength;
        const mod = b[i] >> 6;
        const rm = b[i] & 7;
        i += 1;
        if (mod == 0 and rm == 5) {
            reloc = .rip_rel;
            disp_offset = i;
            i += 4;
        } else {
            if (mod != 3 and rm == 4) {
                if (i >= b.len) return error.InvalidLength;
                const sib = b[i];
                i += 1;
                if (mod == 0 and (sib & 7) == 5) i += 4;
            }
            i += switch (mod) {
                1 => 1,
                2 => 4,
                else => 0,
            };
        }
    }

    const total = i + imm;
    if (total > b.len) return error.InvalidLength;
    return .{ .len = total, .reloc = reloc, .disp_offset = disp_offset };
}

const PrologueInfo = struct {
    stolen: usize,
    needs_near: bool,
};

fn analyzePrologue(code: [*]const u8, min: usize) !PrologueInfo {
    var n: usize = 0;
    var needs_near = false;
    while (n < min) {
        const insn = try decodeInstruction(code[n..][0..15]);
        if (insn.reloc != .none) needs_near = true;
        n += insn.len;
    }
    return .{ .stolen = n, .needs_near = needs_near };
}

fn relocatePrologue(src: []const u8, src_base: usize, dst: []u8, dst_base: usize) !void {
    if (dst.len < src.len) return error.BufferTooSmall;
    var off: usize = 0;
    while (off < src.len) {
        var buf: [15]u8 = @splat(0);
        const copy_len = @min(src.len - off, buf.len);
        @memcpy(buf[0..copy_len], src[off .. off + copy_len]);

        const insn = try decodeInstruction(&buf);
        if (off + insn.len > src.len) return error.InvalidLength;
        @memcpy(dst[off .. off + insn.len], src[off .. off + insn.len]);

        if (insn.reloc != .none) {
            const old_disp = std.mem.readInt(i32, src[off + insn.disp_offset ..][0..4], .little);
            const src_next: i128 = @as(i128, src_base) + @as(i128, off) + @as(i128, insn.len);
            const target_abs: i128 = src_next + @as(i128, old_disp);
            if (insn.reloc == .call_rel32 or insn.reloc == .jmp_rel32) {
                const src_start: i128 = @as(i128, src_base);
                const src_end: i128 = src_start + @as(i128, src.len);
                if (target_abs >= src_start and target_abs < src_end) {
                    return error.RelocationIntoStolenRegion;
                }
            }
            const dst_next: i128 = @as(i128, dst_base) + @as(i128, off) + @as(i128, insn.len);
            const new_disp: i128 = target_abs - dst_next;
            if (new_disp < std.math.minInt(i32) or new_disp > std.math.maxInt(i32)) {
                return error.RelocationOutOfRange;
            }
            std.mem.writeInt(i32, dst[off + insn.disp_offset ..][0..4], @intCast(new_disp), .little);
        }
        off += insn.len;
    }
}

pub fn hook(comptime T: type, address: usize, replacement: T) !T {
    const info = try analyzePrologue(@ptrFromInt(address), HOOK_SIZE);
    if (info.stolen > 32) return error.StolenTooLong;

    const stub_size = info.stolen + 14;
    const mem = if (info.needs_near)
        allocNear(address, stub_size) orelse return error.NearAllocFailed
    else
        allocNear(address, stub_size) orelse VirtualAlloc(null, stub_size, MEM_COMMIT | MEM_RESERVE, .{ .EXECUTE_READWRITE = true }) orelse return error.VirtualAllocFailed;
    errdefer _ = VirtualFree(mem, 0, MEM_RELEASE);

    const stub: [*]u8 = @ptrCast(mem);
    const original: [*]const u8 = @ptrFromInt(address);

    try relocatePrologue(original[0..info.stolen], address, stub[0..info.stolen], @intFromPtr(mem));
    stub[info.stolen..][0..14].* = jumpAbs(address + info.stolen);

    var patch: [32]u8 = @splat(0x90);
    patch[0..HOOK_SIZE].* = jumpRax(@intFromPtr(replacement));
    write(address, patch[0..info.stolen]);

    return @ptrCast(@alignCast(mem));
}

fn dummyNearTarget() void {}

test "decode & relocate RIP-relative mov/cmp/movss and E8/E9" {
    const src = [_]u8{
        // mov rax, [rip + 0x1234] (offset 0, len 7, disp_offset 3)
        0x48, 0x8B, 0x05, 0x34, 0x12, 0x00, 0x00,
        // cmp dword ptr [rip + 0x2000], 0 (offset 7, len 7, disp_offset 2, imm 0x00)
        0x83, 0x3D, 0x00, 0x20, 0x00, 0x00, 0x00,
        // movss xmm0, [rip + 0x3000] (offset 14, len 8, disp_offset 4)
        0xF3, 0x0F, 0x10, 0x05, 0x00, 0x30, 0x00, 0x00,
        // movsxd rax, dword ptr [rip + 0x4000] (offset 22, len 7, disp_offset 3)
        0x48, 0x63, 0x05, 0x00, 0x40, 0x00, 0x00,
        // call rel32 (+0x5000) (offset 29, len 5, disp_offset 1)
        0xE8, 0x00, 0x50, 0x00, 0x00,
        // jmp rel32 (+0x6000) (offset 34, len 5, disp_offset 1)
        0xE9, 0x00, 0x60, 0x00, 0x00,
    };

    const src_base: usize = 0x0000_7FF6_1000_0000;
    const dst_base: usize = 0x0000_7FF6_0800_0000;
    var dst: [src.len]u8 = @splat(0);

    try relocatePrologue(&src, src_base, &dst, dst_base);

    const expected = [_]struct { off: usize, len: usize, disp_off: usize, reloc: RelocKind }{
        .{ .off = 0, .len = 7, .disp_off = 3, .reloc = .rip_rel },
        .{ .off = 7, .len = 7, .disp_off = 2, .reloc = .rip_rel },
        .{ .off = 14, .len = 8, .disp_off = 4, .reloc = .rip_rel },
        .{ .off = 22, .len = 7, .disp_off = 3, .reloc = .rip_rel },
        .{ .off = 29, .len = 5, .disp_off = 1, .reloc = .call_rel32 },
        .{ .off = 34, .len = 5, .disp_off = 1, .reloc = .jmp_rel32 },
    };

    for (expected) |e| {
        var buf: [15]u8 = @splat(0);
        const copy_len = @min(src.len - e.off, buf.len);
        @memcpy(buf[0..copy_len], src[e.off .. e.off + copy_len]);
        const insn = try decodeInstruction(&buf);
        try std.testing.expectEqual(e.len, insn.len);
        try std.testing.expectEqual(e.disp_off, insn.disp_offset);
        try std.testing.expectEqual(e.reloc, insn.reloc);

        const old_disp = std.mem.readInt(i32, src[e.off + e.disp_off ..][0..4], .little);
        const new_disp = std.mem.readInt(i32, dst[e.off + e.disp_off ..][0..4], .little);
        const old_target = @as(i128, src_base) + @as(i128, e.off) + @as(i128, e.len) + @as(i128, old_disp);
        const new_target = @as(i128, dst_base) + @as(i128, e.off) + @as(i128, e.len) + @as(i128, new_disp);
        try std.testing.expectEqual(old_target, new_target);
    }

    // Trailing immediate byte on cmp dword ptr [rip+disp32], 0 must remain intact.
    try std.testing.expectEqual(@as(u8, 0x00), dst[13]);
}

test "out-of-range relocation rejected" {
    const src = [_]u8{ 0x48, 0x8B, 0x05, 0x00, 0x01, 0x00, 0x00 };
    var dst: [src.len]u8 = @splat(0);
    const src_base: usize = 0x0000_7FF6_1000_0000;
    const dst_base: usize = 0x0000_7FF5_1000_0000; // 4 GiB away
    try std.testing.expectError(error.RelocationOutOfRange, relocatePrologue(&src, src_base, &dst, dst_base));
}

test "self-targeted E9 rejected" {
    const src_self = [_]u8{ 0xE9, 0xFB, 0xFF, 0xFF, 0xFF }; // -5 -> src_base + 0
    var dst_self: [src_self.len]u8 = @splat(0);
    const base: usize = 0x0000_7FF6_1000_0000;
    try std.testing.expectError(error.RelocationIntoStolenRegion, relocatePrologue(&src_self, base, &dst_self, base + 0x10000));

    const src_mid = [_]u8{ 0x90, 0xE8, 0xFA, 0xFF, 0xFF, 0xFF }; // -6 -> src_base + 0
    var dst_mid: [src_mid.len]u8 = @splat(0);
    try std.testing.expectError(error.RelocationIntoStolenRegion, relocatePrologue(&src_mid, base, &dst_mid, base + 0x10000));
}

test "allocNear within 2GB" {
    const target = @intFromPtr(&dummyNearTarget);
    const mem = allocNear(target, 64) orelse return error.NearAllocFailed;
    defer _ = VirtualFree(mem, 0, MEM_RELEASE);
    const addr = @intFromPtr(mem);
    const diff = if (addr >= target) addr - target else target - addr;
    try std.testing.expect(diff <= MAX_NEAR_DISTANCE);
}
'''


def _check_lrc_interceptor_rip_reloc() -> bool:
    return (
        CLIENT_INTERCEPTOR_FILE.is_file()
        and CLIENT_INTERCEPTOR_FILE.read_bytes() == INTERCEPTOR_ZIG.encode("utf-8")
    )


def _apply_lrc_interceptor_rip_reloc() -> str:
    interceptor_bytes = INTERCEPTOR_ZIG.encode("utf-8")
    if CLIENT_INTERCEPTOR_FILE.is_file() and CLIENT_INTERCEPTOR_FILE.read_bytes() == interceptor_bytes:
        return "already applied"
    CLIENT_INTERCEPTOR_FILE.write_bytes(interceptor_bytes)
    return "wrote client/src/interceptor.zig with RIP-relative relocation"


def _check_lrc_custom_server_url() -> bool:
    return CUSTOM_SERVER_URL_MARKER in CLIENT_ROOT_FILE.read_bytes()


def _apply_lrc_custom_server_url() -> str:
    raw = CLIENT_ROOT_FILE.read_bytes()
    if CUSTOM_SERVER_URL_MARKER in raw:
        return "already applied"

    nl = _detect_nl(raw)

    def j(lines: list[bytes]) -> bytes:
        return nl.join(lines)

    # 1. Track DLL module handle for DLL-relative lrc_server.txt lookup
    old_domain_var = b"var domain: Il2cpp.Domain = undefined;"
    new_domain_var = j(
        [
            b"var domain: Il2cpp.Domain = undefined;",
            b"var self_module: ?windows.HMODULE = null;",
        ]
    )
    raw = _replace_once(raw, old_domain_var, new_domain_var, "self_module global")

    # 2. Add default/configurable server URL state inside WebRequestPatch
    old_uwr_vars = j(
        [
            b"const WebRequestPatch = struct {",
            b"    const log = std.log.scoped(.uwr);",
            b'    const https_prefix = "https://";',
            b"",
            b"    var uwrInternalSetUrl: *const fn (uwr: *anyopaque, url: *Il2cpp.String) callconv(.c) void = undefined;",
        ]
    )
    new_uwr_vars = j(
        [
            b"const WebRequestPatch = struct {",
            b"    const log = std.log.scoped(.uwr);",
            b'    const https_prefix = "https://";',
            b'    const default_server_url = "http://127.0.0.1:10001";',
            b"",
            b"    var server_url_buf: [512]u8 = undefined;",
            b"    var server_url: []const u8 = default_server_url;",
            b"    var uwrInternalSetUrl: *const fn (uwr: *anyopaque, url: *Il2cpp.String) callconv(.c) void = undefined;",
        ]
    )
    raw = _replace_once(raw, old_uwr_vars, new_uwr_vars, "WebRequestPatch server_url state")

    # 3. Load custom server URL before installing set_url replacement
    old_replace_call = b"        interceptor.replace(set_url.address, onUwrSetUrl);"
    new_replace_call = j(
        [
            b"        loadCustomServerUrl();",
            b"        interceptor.replace(set_url.address, onUwrSetUrl);",
        ]
    )
    raw = _replace_once(raw, old_replace_call, new_replace_call, "WebRequestPatch.init loadCustomServerUrl")

    # 4. Use configured server_url instead of hardcoded localhost URL
    old_replacement_arg = b'                    .{ "http://127.0.0.1:10001", url[https_prefix.len + i + 1 ..] },'
    new_replacement_arg = b"                    .{ server_url, url[https_prefix.len + i + 1 ..] },"
    raw = _replace_once(raw, old_replacement_arg, new_replacement_arg, "onUwrSetUrl server_url")

    # 5. Add lrc_server.txt loader helpers inside WebRequestPatch
    old_uwr_end = j(
        [
            b"        uwrInternalSetUrl(uwr, makeInitialUrl(url_string, localhost));",
            b"    }",
            b"};",
        ]
    )
    new_uwr_end = j(
        [
            b"        uwrInternalSetUrl(uwr, makeInitialUrl(url_string, localhost));",
            b"    }",
            b"",
            b"    const LoadResult = enum {",
            b"        missing,",
            b"        loaded,",
            b"        invalid,",
            b"    };",
            b"",
            b"    fn tryLoadServerUrlFromPathW(path_w: [*:0]const u16) LoadResult {",
            b"        const h = CreateFileW(",
            b"            path_w,",
            b"            OVERLAY_GENERIC_READ,",
            b"            OVERLAY_FILE_SHARE_ALL,",
            b"            null,",
            b"            OVERLAY_OPEN_EXISTING,",
            b"            OVERLAY_FILE_ATTRIBUTE_NORMAL,",
            b"            null,",
            b"        );",
            b"        if (h == windows.INVALID_HANDLE_VALUE) return .missing;",
            b"        defer _ = CloseHandle(h);",
            b"",
            b"        var raw_buf: [4096]u8 = undefined;",
            b"        var total_read: usize = 0;",
            b"        while (total_read < raw_buf.len) {",
            b"            var chunk_read: windows.DWORD = 0;",
            b"            const ok = ReadFile(",
            b"                h,",
            b"                raw_buf[total_read..].ptr,",
            b"                @intCast(raw_buf.len - total_read),",
            b"                &chunk_read,",
            b"                null,",
            b"            );",
            b"            if (ok == .FALSE or chunk_read == 0) break;",
            b"            total_read += chunk_read;",
            b"        }",
            b"",
            b"        var content: []const u8 = raw_buf[0..total_read];",
            b"        if (content.len >= 3 and content[0] == 0xEF and content[1] == 0xBB and content[2] == 0xBF) {",
            b"            content = content[3..];",
            b"        }",
            b"",
            b"        var lines = std.mem.splitScalar(u8, content, '\\n');",
            b"        while (lines.next()) |raw_line| {",
            b'            const trimmed = std.mem.trim(u8, raw_line, " \\t\\r");',
            b"            if (trimmed.len == 0 or trimmed[0] == '#' or trimmed[0] == ';') continue;",
            b"",
            b'            const candidate = std.mem.trimEnd(u8, trimmed, "/");',
            b'            const scheme_len: usize = if (std.mem.startsWith(u8, candidate, "http://"))',
            b'                "http://".len',
            b'            else if (std.mem.startsWith(u8, candidate, "https://"))',
            b'                "https://".len',
            b"            else {",
            b'                log.warn("ignoring invalid server URL in lrc_server.txt: {s}", .{trimmed});',
            b"                return .invalid;",
            b"            };",
            b"",
            b"            if (candidate.len <= scheme_len or",
            b"                candidate.len > server_url_buf.len or",
            b'                std.mem.findAny(u8, candidate, " \\t\\r\\n") != null)',
            b"            {",
            b'                log.warn("ignoring invalid server URL in lrc_server.txt: {s}", .{trimmed});',
            b"                return .invalid;",
            b"            }",
            b"",
            b"            @memcpy(server_url_buf[0..candidate.len], candidate);",
            b"            server_url = server_url_buf[0..candidate.len];",
            b"            return .loaded;",
            b"        }",
            b"        return .invalid;",
            b"    }",
            b"",
            b"    fn tryLoadServerUrlFromModuleDir(module: ?windows.HMODULE) LoadResult {",
            b"        var mod_path_w: [1024]u16 = undefined;",
            b"        const mod_len_u32 = GetModuleFileNameW(module, &mod_path_w, @intCast(mod_path_w.len));",
            b"        if (mod_len_u32 == 0 or mod_len_u32 >= mod_path_w.len) return .missing;",
            b"",
            b"        const mod_path_slice_w = mod_path_w[0..mod_len_u32];",
            b"        const last_sep = std.mem.findScalarLast(u16, mod_path_slice_w, '\\\\') orelse",
            b"            std.mem.findScalarLast(u16, mod_path_slice_w, '/') orelse",
            b"            return .missing;",
            b"        const mod_dir_w = mod_path_slice_w[0..last_sep];",
            b"",
            b"        var cfg_path_w_buf: [1024]u16 = undefined;",
            b'        const cfg_path_w = buildChildPathW(&cfg_path_w_buf, mod_dir_w, "lrc_server.txt") orelse return .missing;',
            b"        return tryLoadServerUrlFromPathW(cfg_path_w);",
            b"    }",
            b"",
            b"    fn loadCustomServerUrl() void {",
            b"        server_url = default_server_url;",
            b"",
            b"        var res: LoadResult = .missing;",
            b'        var source: []const u8 = "default";',
            b"",
            b"        if (self_module != null) {",
            b"            res = tryLoadServerUrlFromModuleDir(self_module);",
            b'            if (res == .loaded) source = "DLL dir";',
            b"        }",
            b"        if (res == .missing) {",
            b"            res = tryLoadServerUrlFromModuleDir(null);",
            b'            if (res == .loaded) source = "EXE dir";',
            b"        }",
            b"        if (res == .missing) {",
            b'            res = tryLoadServerUrlFromPathW(unicode.utf8ToUtf16LeStringLiteral("lrc_server.txt"));',
            b'            if (res == .loaded) source = "CWD";',
            b"        }",
            b"",
            b"        if (res == .loaded) {",
            b'            log.info("server URL ({s}): {s}", .{ source, server_url });',
            b"        } else {",
            b'            log.info("server URL (default): {s}", .{server_url});',
            b"        }",
            b"    }",
            b"};",
        ]
    )
    raw = _replace_once(raw, old_uwr_end, new_uwr_end, "WebRequestPatch loader helpers")

    # 6. Capture self_module in DllMain
    old_dllmain = j(
        [
            b"pub export fn DllMain(_: windows.HINSTANCE, reason: windows.DWORD, _: windows.LPVOID) callconv(.winapi) windows.BOOL {",
            b"    if (reason == 1) { // DLL_PROCESS_ATTACH",
        ]
    )
    new_dllmain = j(
        [
            b"pub export fn DllMain(hinst: windows.HINSTANCE, reason: windows.DWORD, _: windows.LPVOID) callconv(.winapi) windows.BOOL {",
            b"    if (reason == 1) { // DLL_PROCESS_ATTACH",
            b"        self_module = @as(windows.HMODULE, @ptrCast(hinst));",
        ]
    )
    raw = _replace_once(raw, old_dllmain, new_dllmain, "DllMain self_module capture")

    CLIENT_ROOT_FILE.write_bytes(raw)
    return "added lrc_server.txt custom server URL loader"


CUSTOM_CONSOLE_BANNER_MARKER = b"configureEndfieldConsole"


def _check_lrc_custom_console_banner() -> bool:
    raw = CLIENT_ROOT_FILE.read_bytes()
    return CUSTOM_CONSOLE_BANNER_MARKER in raw


def _apply_lrc_custom_console_banner() -> str:
    raw = CLIENT_ROOT_FILE.read_bytes()
    nl = _detect_nl(raw)

    def j(lines: list[bytes]) -> bytes:
        return nl.join(lines)

    # 1. Add Win32 console externs + configureEndfieldConsole() helper right after FreeConsole.
    old_extern = b'extern "kernel32" fn FreeConsole() callconv(.winapi) void;'
    new_extern = j(
        [
            b'extern "kernel32" fn FreeConsole() callconv(.winapi) void;',
            b'extern "kernel32" fn GetStdHandle(nStdHandle: windows.DWORD) callconv(.winapi) windows.HANDLE;',
            b'extern "kernel32" fn GetConsoleMode(hConsoleHandle: windows.HANDLE, lpMode: *windows.DWORD) callconv(.winapi) windows.BOOL;',
            b'extern "kernel32" fn SetConsoleMode(hConsoleHandle: windows.HANDLE, dwMode: windows.DWORD) callconv(.winapi) windows.BOOL;',
            b'extern "kernel32" fn SetConsoleOutputCP(wCodePageID: windows.UINT) callconv(.winapi) windows.BOOL;',
            b'extern "kernel32" fn SetConsoleTitleA(lpConsoleTitle: [*:0]const u8) callconv(.winapi) windows.BOOL;',
            b"",
            b"var g_quick_edit_disabled: bool = false;",
            b"",
            b"fn configureEndfieldConsole() void {",
            b"    const STD_INPUT_HANDLE: windows.DWORD = @bitCast(@as(i32, -10));",
            b"    const STD_OUTPUT_HANDLE: windows.DWORD = @bitCast(@as(i32, -11));",
            b"    const STD_ERROR_HANDLE: windows.DWORD = @bitCast(@as(i32, -12));",
            b"    const ENABLE_QUICK_EDIT_MODE: windows.DWORD = 0x0040;",
            b"    const ENABLE_EXTENDED_FLAGS: windows.DWORD = 0x0080;",
            b"    const ENABLE_VIRTUAL_TERMINAL_PROCESSING: windows.DWORD = 0x0004;",
            b"",
            b"    _ = SetConsoleOutputCP(65001);",
            b'    _ = SetConsoleTitleA("ArknightsEndifieldCS // Client Console (v1.7.2)");',
            b"",
            b"    // Disable QuickEdit mode and verify readback so status accurately reflects reality.",
            b"    g_quick_edit_disabled = false;",
            b"    const h_in = GetStdHandle(STD_INPUT_HANDLE);",
            b"    if (h_in != windows.INVALID_HANDLE_VALUE) {",
            b"        var in_mode: windows.DWORD = 0;",
            b"        if (GetConsoleMode(h_in, &in_mode) != .FALSE) {",
            b"            const next_in_mode = (in_mode & ~ENABLE_QUICK_EDIT_MODE) | ENABLE_EXTENDED_FLAGS;",
            b"            if (SetConsoleMode(h_in, next_in_mode) != .FALSE) {",
            b"                var verify_mode: windows.DWORD = 0;",
            b"                if (GetConsoleMode(h_in, &verify_mode) != .FALSE and (verify_mode & ENABLE_QUICK_EDIT_MODE) == 0) {",
            b"                    g_quick_edit_disabled = true;",
            b"                }",
            b"            }",
            b"        }",
            b"    }",
            b"",
            b"    // Enable VT100 ANSI colors on both stdout and stderr (std.debug.print writes to stderr).",
            b"    inline for (.{ STD_OUTPUT_HANDLE, STD_ERROR_HANDLE }) |std_id| {",
            b"        const h_out = GetStdHandle(std_id);",
            b"        if (h_out != windows.INVALID_HANDLE_VALUE) {",
            b"            var out_mode: windows.DWORD = 0;",
            b"            if (GetConsoleMode(h_out, &out_mode) != .FALSE) {",
            b"                _ = SetConsoleMode(h_out, out_mode | ENABLE_VIRTUAL_TERMINAL_PROCESSING);",
            b"            }",
            b"        }",
            b"    }",
            b"}",
            b"",
            b"fn printEndfieldBanner() void {",
            b'    const c_gold = "\\x1b[1;38;5;220m";',
            b'    const c_cyan = "\\x1b[38;5;45m";',
            b'    const c_dim = "\\x1b[38;5;244m";',
            b'    const c_warn = "\\x1b[38;5;214m";',
            b'    const c_rst = "\\x1b[0m";',
            b"    const art =",
            b"        \\\\+----------------------------------------------------------------------+",
            b"        \\\\|  _____ _   _ ____  _____ ___ _____ _     ____       ____ ____        |",
            b"        \\\\| | ____| \\ | |  _ \\|  ___|_ _| ____| |   |  _ \\     / ___/ ___|       |",
            b"        \\\\| |  _| |  \\| | | | | |_   | ||  _| | |   | | | |   | |   \\___ \\       |",
            b"        \\\\| | |___| |\\  | |_| |  _|  | || |___| |___| |_| |   | |___ ___) |      |",
            b"        \\\\| |_____|_| \\_|____/|_|   |___|_____|_____|____/     \\____|____/       |",
            b"        \\\\+----------------------------------------------------------------------+",
            b"    ;",
            b'    std.debug.print("{s}{s}{s}\\n", .{ c_gold, art, c_rst });',
            b'    std.debug.print("  {s}ArknightsEndifieldCS{s} {s}// Client Bridge Console (v1.7.2){s}\\n", .{ c_cyan, c_rst, c_dim, c_rst });',
            b'    const qe_status = if (g_quick_edit_disabled) "DISABLED (safe to click)" else "FAILED (do not click console)";',
            b'    std.debug.print("  {s}QuickEdit:{s} {s}  {s}|{s}  {s}Logs:{s} lrc.log\\n", .{ c_cyan, c_rst, qe_status, c_dim, c_rst, c_cyan, c_rst });',
            b'    std.debug.print("  {s}Tip: Minimize this window; do NOT close [X] while playing.{s}\\n", .{ c_warn, c_rst });',
            b'    std.debug.print("{s}------------------------------------------------------------------------{s}\\n", .{ c_dim, c_rst });',
            b"}",
        ]
    )
    raw = _replace_once(raw, old_extern, new_extern, "console helper externs")

    # 2. Replace AllocConsole + upstream ASCII art block with configureEndfieldConsole + printEndfieldBanner.
    start_marker = j([b"    FreeConsole();", b"    AllocConsole();"])
    end_marker = b'    log.info("step: LauncherCheckBypass", .{});'
    start_idx = raw.find(start_marker)
    if start_idx == -1:
        raise SystemExit("Could not find FreeConsole/AllocConsole block in client/src/root.zig")
    end_idx = raw.find(end_marker, start_idx)
    if end_idx == -1:
        raise SystemExit("Could not find LauncherCheckBypass marker after AllocConsole in client/src/root.zig")

    replacement = j(
        [
            b"    FreeConsole();",
            b"    AllocConsole();",
            b"    configureEndfieldConsole();",
            b"    printEndfieldBanner();",
            b"",
            b"",
        ]
    )
    raw = raw[:start_idx] + replacement + raw[end_idx:]

    CLIENT_ROOT_FILE.write_bytes(raw)
    return "disabled QuickEdit freeze and installed Endfield ANSI console banner"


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
    PatchSpec(
        name="optional_local_overlay_loader",
        target="client",
        check=_check_optional_local_overlay_loader,
        apply=_apply_optional_local_overlay_loader,
    ),
    PatchSpec(
        name="lrc_local_trainer_bridge",
        target="client",
        check=_check_lrc_local_trainer_bridge,
        apply=_apply_lrc_local_trainer_bridge,
        created_files=[CLIENT_TRAINER_BRIDGE_FILE],
    ),
    PatchSpec(
        name="lrc_interceptor_rip_reloc",
        target="client",
        check=_check_lrc_interceptor_rip_reloc,
        apply=_apply_lrc_interceptor_rip_reloc,
    ),
    PatchSpec(
        name="lrc_custom_server_url",
        target="client",
        check=_check_lrc_custom_server_url,
        apply=_apply_lrc_custom_server_url,
    ),
    PatchSpec(
        name="lrc_custom_console_banner",
        target="client",
        check=_check_lrc_custom_console_banner,
        apply=_apply_lrc_custom_console_banner,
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
