#ifndef WIN32_LEAN_AND_MEAN
#define WIN32_LEAN_AND_MEAN
#endif
#ifndef NOMINMAX
#define NOMINMAX
#endif
#include <Windows.h>

#include "core/config.hpp"
#include "core/logger.hpp"
#include "features/unity_runtime.hpp"
#include "hooks/dx11_hook.hpp"
#include "il2cpp/il2cpp_api.hpp"

#include <MinHook.h>

namespace {

void SleepInterruptibleMs(int totalMs) {
    constexpr int kStepMs = 50;
    for (int elapsed = 0; elapsed < totalMs && !ef::core::IsUnloadRequested(); elapsed += kStepMs) {
        Sleep(kStepMs);
    }
}

DWORD WINAPI WorkerThread(LPVOID lpParam) {
    auto hModule = reinterpret_cast<HMODULE>(lpParam);

    // 1. Verify ef-overlay.txt allowlist next to current executable.
    const ef::core::ConfigResult cfg = ef::core::LoadAndVerifyConfig();
    const bool allowFileLog = !ef::core::ContainsBlockedLauncherPath(cfg.exeDir);
    ef::core::Logger::Instance().Init(cfg.exeDir, allowFileLog);
    ef::core::ActiveConfigStore::Instance().Set(cfg);

    if (!cfg.authorized) {
        ef::core::LogWarn("main", "Authorization denied: %s", cfg.reason.c_str());
        ef::core::LogWarn("main", "Exiting cleanly without installing any hooks.");
        FreeLibraryAndExitThread(hModule, 0);
        return 0;
    }

    ef::core::LogInfo(
        "main",
        "ef-overlay started (authorized dir=%s, rule=%s).",
        ef::core::WideToUtf8(cfg.exeDir).c_str(),
        ef::core::WideToUtf8(cfg.matchedRule).c_str());

    // 2. Initialize MinHook.
    const MH_STATUS mhInit = MH_Initialize();
    if (mhInit != MH_OK && mhInit != MH_ERROR_ALREADY_INITIALIZED) {
        ef::core::LogError("main", "MH_Initialize failed: status=%d", static_cast<int>(mhInit));
        FreeLibraryAndExitThread(hModule, 0);
        return 0;
    }

    // 3. Install DX11 Present / ResizeBuffers hooks (Phase 1).
    if (!ef::hooks::Dx11Hook::Install()) {
        ef::core::LogError("main", "Dx11Hook::Install failed; aborting overlay startup.");
        MH_Uninitialize();
        FreeLibraryAndExitThread(hModule, 0);
        return 0;
    }

    // 4. Wait for GameAssembly.dll and initialize IL2CPP + Unity Main-Thread hook (Phase 2).
    HMODULE gameAssembly = nullptr;
    while (!ef::core::IsUnloadRequested()) {
        gameAssembly = GetModuleHandleW(L"GameAssembly.dll");
        if (gameAssembly != nullptr) {
            break;
        }
        SleepInterruptibleMs(100);
    }

    if (gameAssembly && !ef::core::IsUnloadRequested()) {
        if (ef::il2cpp::Init(gameAssembly)) {
            // Retry briefly while IL2CPP finishes loading managed assemblies during early launch.
            constexpr int kMaxAttempts = 120; // up to ~60s
            for (int attempt = 1; attempt <= kMaxAttempts && !ef::core::IsUnloadRequested(); ++attempt) {
                if (ef::features::UnityRuntime::Install()) {
                    break;
                }
                if (attempt == 1) {
                    ef::core::LogInfo("main", "Waiting for IL2CPP assemblies to finish initializing...");
                }
                SleepInterruptibleMs(500);
            }
            if (!ef::features::UnityRuntime::IsInstalled() && !ef::core::IsUnloadRequested()) {
                ef::core::LogWarn(
                    "main",
                    "UnityRuntime did not attach within timeout; DX11 overlay remains active.");
            }
        }
    }

    // 5. Idle until user presses End or clicks the ImGui Unload button.
    while (!ef::core::IsUnloadRequested()) {
        Sleep(50);
    }

    // 6. Clean, ordered shutdown: Unity Main-Thread hook -> DX11/ImGui -> IL2CPP -> MinHook.
    ef::core::LogInfo("main", "Unload requested; tearing down hooks and resources...");
    ef::features::UnityRuntime::Shutdown();
    ef::hooks::Dx11Hook::Shutdown();
    ef::il2cpp::Shutdown();
    MH_Uninitialize();
    ef::core::LogInfo("main", "ef-overlay shutdown complete. Unloading module.");

    FreeLibraryAndExitThread(hModule, 0);
    return 0;
}

} // namespace

BOOL APIENTRY DllMain(HMODULE hModule, DWORD ulReasonForCall, LPVOID /*lpReserved*/) {
    if (ulReasonForCall == DLL_PROCESS_ATTACH) {
        DisableThreadLibraryCalls(hModule);
        // Never perform LoadLibrary, DirectX, or MinHook work inside the OS loader lock.
        HANDLE hThread = CreateThread(nullptr, 0, WorkerThread, hModule, 0, nullptr);
        if (hThread) {
            CloseHandle(hThread);
        } else {
            return FALSE;
        }
    }
    return TRUE;
}
