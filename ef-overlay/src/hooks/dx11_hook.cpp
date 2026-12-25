#include "hooks/dx11_hook.hpp"

#include "core/config.hpp"
#include "core/logger.hpp"
#include "ui/menu.hpp"

#include <MinHook.h>
#include <d3d11.h>
#include <dxgi.h>
#include <imgui.h>
#include <imgui_impl_dx11.h>
#include <imgui_impl_win32.h>

#include <atomic>
#include <chrono>
#include <mutex>
#include <string>

// ImGui Win32 backend WndProc handler (intentionally omitted from imgui_impl_win32.h)
extern IMGUI_IMPL_API LRESULT ImGui_ImplWin32_WndProcHandler(
    HWND hWnd, UINT msg, WPARAM wParam, LPARAM lParam);

namespace ef::hooks {

namespace {

using PresentFn = HRESULT(WINAPI*)(IDXGISwapChain* pSwapChain, UINT syncInterval, UINT flags);
using ResizeBuffersFn = HRESULT(WINAPI*)(
    IDXGISwapChain* pSwapChain,
    UINT bufferCount,
    UINT width,
    UINT height,
    DXGI_FORMAT newFormat,
    UINT swapChainFlags);

void* g_presentAddr = nullptr;
void* g_resizeBuffersAddr = nullptr;
PresentFn g_origPresent = nullptr;
ResizeBuffersFn g_origResizeBuffers = nullptr;

std::atomic<bool> g_hooksInstalled{false};
std::atomic<bool> g_shuttingDown{false};
std::atomic<bool> g_menuOpen{true};

std::atomic<int> g_inFlightPresent{0};
std::atomic<int> g_inFlightResize{0};
std::atomic<int> g_inFlightWndProc{0};

std::mutex g_renderMutex;
bool g_imguiInitialized = false;
ID3D11Device* g_device = nullptr;
ID3D11DeviceContext* g_context = nullptr;
ID3D11RenderTargetView* g_mainRtv = nullptr;
HWND g_hwnd = nullptr;
WNDPROC g_origWndProc = nullptr;

Dx11Stats g_stats{};
std::chrono::steady_clock::time_point g_lastFrameTime{};
bool g_hasLastFrameTime = false;

template <typename T>
void SafeRelease(T*& ptr) {
    if (ptr) {
        ptr->Release();
        ptr = nullptr;
    }
}

struct ScopedAtomicCounter {
    std::atomic<int>& counter;
    explicit ScopedAtomicCounter(std::atomic<int>& c) : counter(c) {
        counter.fetch_add(1, std::memory_order_acq_rel);
    }
    ~ScopedAtomicCounter() {
        counter.fetch_sub(1, std::memory_order_acq_rel);
    }
};

void ReleaseRenderTargetUnlocked() {
    SafeRelease(g_mainRtv);
}

bool CreateRenderTargetUnlocked(IDXGISwapChain* pSwapChain) {
    if (!g_device || !pSwapChain) {
        return false;
    }

    ID3D11Texture2D* backBuffer = nullptr;
    HRESULT hr = pSwapChain->GetBuffer(0, __uuidof(ID3D11Texture2D), reinterpret_cast<void**>(&backBuffer));
    if (FAILED(hr) || !backBuffer) {
        core::LogError("dx11", "IDXGISwapChain::GetBuffer(0) failed (hr=0x%08lX).", static_cast<unsigned long>(hr));
        return false;
    }

    D3D11_TEXTURE2D_DESC bbDesc{};
    backBuffer->GetDesc(&bbDesc);
    g_stats.backBufferW = bbDesc.Width;
    g_stats.backBufferH = bbDesc.Height;

    hr = g_device->CreateRenderTargetView(backBuffer, nullptr, &g_mainRtv);
    backBuffer->Release();
    if (FAILED(hr) || !g_mainRtv) {
        core::LogError("dx11", "CreateRenderTargetView failed (hr=0x%08lX).", static_cast<unsigned long>(hr));
        return false;
    }
    return true;
}

bool ShouldSwallowMessageWhenMenuOpen(UINT msg) {
    switch (msg) {
        case WM_MOUSEMOVE:
        case WM_NCMOUSEMOVE:
        case WM_LBUTTONDOWN:
        case WM_LBUTTONUP:
        case WM_LBUTTONDBLCLK:
        case WM_RBUTTONDOWN:
        case WM_RBUTTONUP:
        case WM_RBUTTONDBLCLK:
        case WM_MBUTTONDOWN:
        case WM_MBUTTONUP:
        case WM_MBUTTONDBLCLK:
        case WM_XBUTTONDOWN:
        case WM_XBUTTONUP:
        case WM_XBUTTONDBLCLK:
        case WM_MOUSEWHEEL:
        case WM_MOUSEHWHEEL:
        case WM_KEYDOWN:
        case WM_SYSKEYDOWN:
        case WM_CHAR:
        case WM_SYSCHAR:
        case WM_INPUT:
            return true;
        default:
            return false;
    }
}

LRESULT CALLBACK HookedWndProc(HWND hWnd, UINT msg, WPARAM wParam, LPARAM lParam) {
    ScopedAtomicCounter guard(g_inFlightWndProc);

    WNDPROC origProc = g_origWndProc;
    if (g_shuttingDown.load(std::memory_order_acquire) || !origProc) {
        return origProc ? CallWindowProcW(origProc, hWnd, msg, wParam, lParam)
                        : DefWindowProcW(hWnd, msg, wParam, lParam);
    }

    // Non-repeat keydown hotkeys: Insert toggles menu, End requests clean DLL unload.
    if (msg == WM_KEYDOWN && ((lParam & (1LL << 30)) == 0)) {
        if (wParam == VK_INSERT) {
            const bool nowOpen = !g_menuOpen.load(std::memory_order_acquire);
            g_menuOpen.store(nowOpen, std::memory_order_release);
            if (nowOpen) {
                ClipCursor(nullptr);
            }
            core::LogInfo("dx11", "Menu visibility toggled: %s", nowOpen ? "OPEN" : "HIDDEN");
            return 0;
        }
        if (wParam == VK_END) {
            core::LogInfo("dx11", "VK_END pressed: requesting clean DLL unload.");
            core::RequestUnload();
            return 0;
        }
    }

    if (g_menuOpen.load(std::memory_order_acquire)) {
        ImGui_ImplWin32_WndProcHandler(hWnd, msg, wParam, lParam);

        if (msg == WM_SETCURSOR && LOWORD(lParam) == HTCLIENT) {
            return TRUE;
        }

        if (ShouldSwallowMessageWhenMenuOpen(msg)) {
            return 0;
        }
    }

    return CallWindowProcW(origProc, hWnd, msg, wParam, lParam);
}

void LoadOverlayChineseFont(ImGuiIO& io) {
    constexpr const char* kCandidates[] = {
        "C:\\Windows\\Fonts\\msyh.ttc",
        "C:\\Windows\\Fonts\\msyh.ttf",
        "C:\\Windows\\Fonts\\simhei.ttf",
    };

    ImFontConfig fontCfg{};
    fontCfg.OversampleH = 1;
    fontCfg.OversampleV = 1;
    fontCfg.PixelSnapH = true;

    for (const char* path : kCandidates) {
        if (GetFileAttributesA(path) != INVALID_FILE_ATTRIBUTES) {
            ImFont* loaded = io.Fonts->AddFontFromFileTTF(
                path,
                17.0f,
                &fontCfg,
                io.Fonts->GetGlyphRangesChineseFull());
            if (loaded) {
                g_stats.fontName = path;
                core::LogInfo("dx11", "Loaded Chinese UI font: %s", path);
                return;
            }
        }
    }

    io.Fonts->AddFontDefault();
    g_stats.fontName = "ImGui Default (ProggyClean)";
    core::LogWarn("dx11", "No Chinese system font found; fell back to ImGui default font.");
}

bool InitImGuiUnlocked(IDXGISwapChain* pSwapChain) {
    if (g_imguiInitialized) {
        return true;
    }

    HRESULT hr = pSwapChain->GetDevice(__uuidof(ID3D11Device), reinterpret_cast<void**>(&g_device));
    if (FAILED(hr) || !g_device) {
        core::LogError("dx11", "IDXGISwapChain::GetDevice failed (hr=0x%08lX).", static_cast<unsigned long>(hr));
        return false;
    }
    g_device->GetImmediateContext(&g_context);

    DXGI_SWAP_CHAIN_DESC desc{};
    hr = pSwapChain->GetDesc(&desc);
    if (FAILED(hr) || !desc.OutputWindow) {
        core::LogError("dx11", "IDXGISwapChain::GetDesc failed (hr=0x%08lX).", static_cast<unsigned long>(hr));
        SafeRelease(g_context);
        SafeRelease(g_device);
        return false;
    }

    g_hwnd = desc.OutputWindow;
    g_stats.hwnd = g_hwnd;

    if (!CreateRenderTargetUnlocked(pSwapChain)) {
        SafeRelease(g_context);
        SafeRelease(g_device);
        g_hwnd = nullptr;
        return false;
    }

    IMGUI_CHECKVERSION();
    ImGui::CreateContext();
    ImGuiIO& io = ImGui::GetIO();
    io.IniFilename = nullptr; // Do not write imgui.ini into game directory
    io.LogFilename = nullptr;
    io.ConfigFlags |= ImGuiConfigFlags_NavEnableKeyboard;

    ui::ApplyOverlayTheme();
    LoadOverlayChineseFont(io);

    const bool win32Ok = ImGui_ImplWin32_Init(g_hwnd);
    const bool dx11Ok = win32Ok && ImGui_ImplDX11_Init(g_device, g_context);
    if (!dx11Ok) {
        core::LogError("dx11", "Failed to initialize ImGui Win32/DX11 backends.");
        if (win32Ok) {
            ImGui_ImplWin32_Shutdown();
        }
        ImGui::DestroyContext();
        ReleaseRenderTargetUnlocked();
        SafeRelease(g_context);
        SafeRelease(g_device);
        g_hwnd = nullptr;
        return false;
    }

    g_origWndProc = reinterpret_cast<WNDPROC>(
        SetWindowLongPtrW(g_hwnd, GWLP_WNDPROC, reinterpret_cast<LONG_PTR>(&HookedWndProc)));

    g_imguiInitialized = true;
    g_stats.initialized = true;
    core::LogInfo(
        "dx11",
        "ImGui DX11 overlay initialized (HWND=0x%p, BackBuffer=%ux%u).",
        static_cast<void*>(g_hwnd),
        g_stats.backBufferW,
        g_stats.backBufferH);
    return true;
}

void RenderOverlayFrameUnlocked(IDXGISwapChain* pSwapChain) {
    if (!g_imguiInitialized) {
        if (!InitImGuiUnlocked(pSwapChain)) {
            return;
        }
    }

    if (!g_mainRtv) {
        if (!CreateRenderTargetUnlocked(pSwapChain)) {
            return;
        }
    }

    // Track FPS & frame time
    const auto now = std::chrono::steady_clock::now();
    if (g_hasLastFrameTime) {
        const float dtSec = std::chrono::duration<float>(now - g_lastFrameTime).count();
        if (dtSec > 0.0001f && dtSec < 1.0f) {
            const float instMs = dtSec * 1000.0f;
            const float instFps = 1.0f / dtSec;
            g_stats.frameTimeMs = (g_stats.frameTimeMs <= 0.0f)
                                      ? instMs
                                      : (g_stats.frameTimeMs * 0.90f + instMs * 0.10f);
            g_stats.fps = (g_stats.fps <= 0.0f)
                              ? instFps
                              : (g_stats.fps * 0.90f + instFps * 0.10f);
        }
    }
    g_lastFrameTime = now;
    g_hasLastFrameTime = true;
    ++g_stats.presentCount;

    bool menuOpen = g_menuOpen.load(std::memory_order_acquire);
    ImGui::GetIO().MouseDrawCursor = menuOpen;

    ImGui_ImplDX11_NewFrame();
    ImGui_ImplWin32_NewFrame();
    ImGui::NewFrame();

    ui::RenderFrame(g_stats, menuOpen);
    g_menuOpen.store(menuOpen, std::memory_order_release);

    ImGui::Render();

    // Save & restore Unity's active OM render target / depth-stencil view so
    // drawing ImGui leaves zero side-effects on the game's DX11 pipeline.
    ID3D11RenderTargetView* prevRtv = nullptr;
    ID3D11DepthStencilView* prevDsv = nullptr;
    g_context->OMGetRenderTargets(1, &prevRtv, &prevDsv);

    g_context->OMSetRenderTargets(1, &g_mainRtv, nullptr);
    ImGui_ImplDX11_RenderDrawData(ImGui::GetDrawData());

    g_context->OMSetRenderTargets(1, &prevRtv, prevDsv);
    SafeRelease(prevRtv);
    SafeRelease(prevDsv);
}

HRESULT WINAPI HookedPresent(IDXGISwapChain* pSwapChain, UINT syncInterval, UINT flags) {
    ScopedAtomicCounter guard(g_inFlightPresent);

    if (!g_shuttingDown.load(std::memory_order_acquire) && pSwapChain) {
        std::lock_guard<std::mutex> lock(g_renderMutex);
        if (!g_shuttingDown.load(std::memory_order_acquire)) {
            RenderOverlayFrameUnlocked(pSwapChain);
        }
    }

    return g_origPresent(pSwapChain, syncInterval, flags);
}

HRESULT WINAPI HookedResizeBuffers(
    IDXGISwapChain* pSwapChain,
    UINT bufferCount,
    UINT width,
    UINT height,
    DXGI_FORMAT newFormat,
    UINT swapChainFlags) {
    ScopedAtomicCounter guard(g_inFlightResize);

    if (!g_shuttingDown.load(std::memory_order_acquire)) {
        std::lock_guard<std::mutex> lock(g_renderMutex);
        ReleaseRenderTargetUnlocked();
    }

    return g_origResizeBuffers(pSwapChain, bufferCount, width, height, newFormat, swapChainFlags);
}

bool ObtainSwapChainVTable(void*& outPresent, void*& outResizeBuffers) {
    constexpr const wchar_t* kDummyClass = L"EfOverlayDummyDx11WindowClass";

    WNDCLASSEXW wc{};
    wc.cbSize = sizeof(wc);
    wc.style = CS_CLASSDC;
    wc.lpfnWndProc = DefWindowProcW;
    wc.hInstance = GetModuleHandleW(nullptr);
    wc.lpszClassName = kDummyClass;
    RegisterClassExW(&wc);

    HWND dummyHwnd = CreateWindowExW(
        0,
        kDummyClass,
        L"EfOverlayDummy",
        WS_OVERLAPPEDWINDOW,
        0, 0, 100, 100,
        nullptr,
        nullptr,
        wc.hInstance,
        nullptr);

    if (!dummyHwnd) {
        UnregisterClassW(kDummyClass, wc.hInstance);
        core::LogError("dx11", "Failed to create dummy window for DX11 vtable discovery.");
        return false;
    }

    DXGI_SWAP_CHAIN_DESC sd{};
    sd.BufferCount = 1;
    sd.BufferDesc.Width = 2;
    sd.BufferDesc.Height = 2;
    sd.BufferDesc.Format = DXGI_FORMAT_R8G8B8A8_UNORM;
    sd.BufferDesc.RefreshRate.Numerator = 60;
    sd.BufferDesc.RefreshRate.Denominator = 1;
    sd.BufferUsage = DXGI_USAGE_RENDER_TARGET_OUTPUT;
    sd.OutputWindow = dummyHwnd;
    sd.SampleDesc.Count = 1;
    sd.SampleDesc.Quality = 0;
    sd.Windowed = TRUE;
    sd.SwapEffect = DXGI_SWAP_EFFECT_DISCARD;

    const D3D_FEATURE_LEVEL featureLevels[] = {
        D3D_FEATURE_LEVEL_11_0,
        D3D_FEATURE_LEVEL_10_1,
        D3D_FEATURE_LEVEL_10_0,
    };

    IDXGISwapChain* dummySwapChain = nullptr;
    ID3D11Device* dummyDevice = nullptr;
    ID3D11DeviceContext* dummyContext = nullptr;
    D3D_FEATURE_LEVEL createdLevel = D3D_FEATURE_LEVEL_11_0;

    HRESULT hr = D3D11CreateDeviceAndSwapChain(
        nullptr,
        D3D_DRIVER_TYPE_HARDWARE,
        nullptr,
        0,
        featureLevels,
        static_cast<UINT>(sizeof(featureLevels) / sizeof(featureLevels[0])),
        D3D11_SDK_VERSION,
        &sd,
        &dummySwapChain,
        &dummyDevice,
        &createdLevel,
        &dummyContext);

    if (FAILED(hr)) {
        core::LogWarn(
            "dx11",
            "Hardware dummy DX11 swapchain failed (hr=0x%08lX); trying WARP fallback.",
            static_cast<unsigned long>(hr));
        hr = D3D11CreateDeviceAndSwapChain(
            nullptr,
            D3D_DRIVER_TYPE_WARP,
            nullptr,
            0,
            featureLevels,
            static_cast<UINT>(sizeof(featureLevels) / sizeof(featureLevels[0])),
            D3D11_SDK_VERSION,
            &sd,
            &dummySwapChain,
            &dummyDevice,
            &createdLevel,
            &dummyContext);
    }

    bool ok = false;
    if (SUCCEEDED(hr) && dummySwapChain) {
        void** vtable = *reinterpret_cast<void***>(dummySwapChain);
        outPresent = vtable[8];        // IDXGISwapChain::Present
        outResizeBuffers = vtable[13]; // IDXGISwapChain::ResizeBuffers
        ok = (outPresent != nullptr && outResizeBuffers != nullptr);
        core::LogInfo(
            "dx11",
            "Discovered DXGI SwapChain vtable: Present=%p, ResizeBuffers=%p.",
            outPresent,
            outResizeBuffers);
    } else {
        core::LogError(
            "dx11",
            "D3D11CreateDeviceAndSwapChain failed for both HARDWARE and WARP (hr=0x%08lX).",
            static_cast<unsigned long>(hr));
    }

    SafeRelease(dummySwapChain);
    SafeRelease(dummyContext);
    SafeRelease(dummyDevice);
    DestroyWindow(dummyHwnd);
    UnregisterClassW(kDummyClass, wc.hInstance);
    return ok;
}

} // namespace

bool Dx11Hook::Install() {
    if (g_hooksInstalled.load(std::memory_order_acquire)) {
        return true;
    }

    g_shuttingDown.store(false, std::memory_order_release);

    if (!ObtainSwapChainVTable(g_presentAddr, g_resizeBuffersAddr)) {
        return false;
    }

    MH_STATUS status = MH_CreateHook(
        g_presentAddr,
        reinterpret_cast<void*>(&HookedPresent),
        reinterpret_cast<void**>(&g_origPresent));
    if (status != MH_OK) {
        core::LogError("dx11", "MH_CreateHook(Present) failed: status=%d", static_cast<int>(status));
        return false;
    }

    status = MH_CreateHook(
        g_resizeBuffersAddr,
        reinterpret_cast<void*>(&HookedResizeBuffers),
        reinterpret_cast<void**>(&g_origResizeBuffers));
    if (status != MH_OK) {
        core::LogError("dx11", "MH_CreateHook(ResizeBuffers) failed: status=%d", static_cast<int>(status));
        MH_RemoveHook(g_presentAddr);
        return false;
    }

    status = MH_EnableHook(g_presentAddr);
    if (status != MH_OK) {
        core::LogError("dx11", "MH_EnableHook(Present) failed: status=%d", static_cast<int>(status));
        MH_RemoveHook(g_presentAddr);
        MH_RemoveHook(g_resizeBuffersAddr);
        return false;
    }

    status = MH_EnableHook(g_resizeBuffersAddr);
    if (status != MH_OK) {
        core::LogError("dx11", "MH_EnableHook(ResizeBuffers) failed: status=%d", static_cast<int>(status));
        MH_DisableHook(g_presentAddr);
        MH_RemoveHook(g_presentAddr);
        MH_RemoveHook(g_resizeBuffersAddr);
        return false;
    }

    g_hooksInstalled.store(true, std::memory_order_release);
    core::LogInfo("dx11", "DX11 Present & ResizeBuffers hooks enabled.");
    return true;
}

void Dx11Hook::Shutdown() {
    if (!g_hooksInstalled.exchange(false, std::memory_order_acq_rel)) {
        return;
    }

    core::LogInfo("dx11", "Shutting down DX11 hooks and ImGui...");
    g_shuttingDown.store(true, std::memory_order_release);

    // 1. Restore original WndProc first so no new messages enter HookedWndProc.
    if (g_hwnd && g_origWndProc) {
        SetWindowLongPtrW(g_hwnd, GWLP_WNDPROC, reinterpret_cast<LONG_PTR>(g_origWndProc));
        g_origWndProc = nullptr;
    }

    // 2. Disable and remove DX11 MinHook detours.
    if (g_presentAddr) {
        MH_DisableHook(g_presentAddr);
        MH_RemoveHook(g_presentAddr);
        g_presentAddr = nullptr;
    }
    if (g_resizeBuffersAddr) {
        MH_DisableHook(g_resizeBuffersAddr);
        MH_RemoveHook(g_resizeBuffersAddr);
        g_resizeBuffersAddr = nullptr;
    }

    // 3. Wait for all in-flight Present / ResizeBuffers / WndProc calls to unwind.
    for (int i = 0; i < 200; ++i) {
        const int busy = g_inFlightPresent.load(std::memory_order_acquire) +
                         g_inFlightResize.load(std::memory_order_acquire) +
                         g_inFlightWndProc.load(std::memory_order_acquire);
        if (busy == 0) {
            break;
        }
        Sleep(5);
    }
    Sleep(20);

    // 4. Destroy ImGui context and release DX11 COM references cleanly.
    {
        std::lock_guard<std::mutex> lock(g_renderMutex);
        if (g_imguiInitialized) {
            ImGui_ImplDX11_Shutdown();
            ImGui_ImplWin32_Shutdown();
            ImGui::DestroyContext();
            g_imguiInitialized = false;
        }
        ReleaseRenderTargetUnlocked();
        SafeRelease(g_context);
        SafeRelease(g_device);
        g_hwnd = nullptr;
        g_stats = {};
        g_hasLastFrameTime = false;
    }

    g_origPresent = nullptr;
    g_origResizeBuffers = nullptr;
    core::LogInfo("dx11", "DX11 hook shutdown complete.");
}

bool Dx11Hook::IsMenuOpen() {
    return g_menuOpen.load(std::memory_order_acquire);
}

void Dx11Hook::SetMenuOpen(bool open) {
    g_menuOpen.store(open, std::memory_order_release);
}

} // namespace ef::hooks
