#pragma once

#ifndef WIN32_LEAN_AND_MEAN
#define WIN32_LEAN_AND_MEAN
#endif
#ifndef NOMINMAX
#define NOMINMAX
#endif
#include <Windows.h>

#include <cstdint>
#include <string>

namespace ef::hooks {

struct Dx11Stats {
    bool initialized = false;
    HWND hwnd = nullptr;
    uint32_t backBufferW = 0;
    uint32_t backBufferH = 0;
    float fps = 0.0f;
    float frameTimeMs = 0.0f;
    uint64_t presentCount = 0;
    std::string fontName;
};

class Dx11Hook {
public:
    // Creates a dummy DX11 swapchain to read Present (slot 8) and ResizeBuffers (slot 13)
    // vtable entries and hooks both via MinHook.
    static bool Install();

    // Restores WndProc, removes DX11 hooks, waits for in-flight calls, shuts down ImGui,
    // and releases COM objects cleanly.
    static void Shutdown();

    static bool IsMenuOpen();
    static void SetMenuOpen(bool open);
};

} // namespace ef::hooks
