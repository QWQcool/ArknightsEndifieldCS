#include "features/unity_runtime.hpp"

#include "core/logger.hpp"
#include "il2cpp/il2cpp_api.hpp"

#include <MinHook.h>

#include <algorithm>
#include <atomic>
#include <cmath>
#include <mutex>

namespace ef::features {

namespace {

// UnityEngine.Camera.MonoOrStereoscopicEye enum values
constexpr int32_t kCameraEyeMono = 2;

// Verified 1.7.2 IL2CPP method function-pointer signatures (Windows x64 __cdecl + trailing MethodInfo*)
using LateUpdateFn = void(__cdecl*)(void* arg0, void* arg1);
using GetTimeScaleFn = float(__cdecl*)(const il2cpp::MethodInfo*);
using SetTimeScaleFn = void(__cdecl*)(float, const il2cpp::MethodInfo*);
using GetScreenIntFn = int32_t(__cdecl*)(const il2cpp::MethodInfo*);
using GetMainCameraFn = void*(__cdecl*)(const il2cpp::MethodInfo*);
using GetFovFn = float(__cdecl*)(void*, const il2cpp::MethodInfo*);
using SetFovFn = void(__cdecl*)(void*, float, const il2cpp::MethodInfo*);
using GetMatrixInjectedFn = void(__cdecl*)(void*, Mat4*, const il2cpp::MethodInfo*);
using WorldToScreenInjectedFn = void(__cdecl*)(void*, const Vec3*, int32_t, Vec3*, const il2cpp::MethodInfo*);
using GetTransformFn = void*(__cdecl*)(void*, const il2cpp::MethodInfo*);
using GetPositionInjectedFn = void(__cdecl*)(void*, Vec3*, const il2cpp::MethodInfo*);

struct ResolvedMethods {
    const il2cpp::MethodInfo* lateUpdate = nullptr;

    const il2cpp::MethodInfo* timeGetScale = nullptr;
    const il2cpp::MethodInfo* timeSetScale = nullptr;
    const il2cpp::MethodInfo* screenGetWidth = nullptr;
    const il2cpp::MethodInfo* screenGetHeight = nullptr;
    const il2cpp::MethodInfo* cameraGetMain = nullptr;
    const il2cpp::MethodInfo* cameraGetFov = nullptr;
    const il2cpp::MethodInfo* cameraSetFov = nullptr;
    const il2cpp::MethodInfo* cameraGetViewMat = nullptr;
    const il2cpp::MethodInfo* cameraGetProjMat = nullptr;
    const il2cpp::MethodInfo* cameraWorldToScreen = nullptr;
    const il2cpp::MethodInfo* componentGetTransform = nullptr;
    const il2cpp::MethodInfo* transformGetPosition = nullptr;

    int countResolved = 0;
    static constexpr int kTotalApiMethods = 12;
};

ResolvedMethods g_methods{};
void* g_hookTargetAddr = nullptr;
LateUpdateFn g_origLateUpdate = nullptr;

std::atomic<bool> g_installed{false};
std::atomic<bool> g_restoreAndStop{false};
std::atomic<bool> g_restoredOnMainThread{false};
std::atomic<int> g_inFlightHooks{0};

std::mutex g_stateMutex;
RuntimeSnapshot g_snapshot{};
RuntimeControls g_controls{};

// Main-thread-only tracking state (never touched outside HookedLateUpdate)
bool g_weOverrodeTimeScale = false;
bool g_weOverrodeFov = false;
bool g_hasOriginalFov = false;
float g_originalFov = 60.0f;
bool g_markerEnabled = false;
Vec3 g_markerWorldPos{};
uint64_t g_tickCounter = 0;

struct InFlightGuard {
    InFlightGuard() { g_inFlightHooks.fetch_add(1, std::memory_order_acq_rel); }
    ~InFlightGuard() { g_inFlightHooks.fetch_sub(1, std::memory_order_acq_rel); }
};

float CallGetTimeScale() {
    if (!g_methods.timeGetScale || !g_methods.timeGetScale->methodPointer) {
        return 1.0f;
    }
    auto fn = reinterpret_cast<GetTimeScaleFn>(g_methods.timeGetScale->methodPointer);
    return fn(g_methods.timeGetScale);
}

void CallSetTimeScale(float value) {
    if (!g_methods.timeSetScale || !g_methods.timeSetScale->methodPointer) {
        return;
    }
    auto fn = reinterpret_cast<SetTimeScaleFn>(g_methods.timeSetScale->methodPointer);
    fn(value, g_methods.timeSetScale);
}

int32_t CallGetScreenWidth() {
    if (!g_methods.screenGetWidth || !g_methods.screenGetWidth->methodPointer) {
        return 0;
    }
    auto fn = reinterpret_cast<GetScreenIntFn>(g_methods.screenGetWidth->methodPointer);
    return fn(g_methods.screenGetWidth);
}

int32_t CallGetScreenHeight() {
    if (!g_methods.screenGetHeight || !g_methods.screenGetHeight->methodPointer) {
        return 0;
    }
    auto fn = reinterpret_cast<GetScreenIntFn>(g_methods.screenGetHeight->methodPointer);
    return fn(g_methods.screenGetHeight);
}

void* CallGetMainCamera() {
    if (!g_methods.cameraGetMain || !g_methods.cameraGetMain->methodPointer) {
        return nullptr;
    }
    auto fn = reinterpret_cast<GetMainCameraFn>(g_methods.cameraGetMain->methodPointer);
    return fn(g_methods.cameraGetMain);
}

float CallGetFov(void* cam) {
    if (!cam || !g_methods.cameraGetFov || !g_methods.cameraGetFov->methodPointer) {
        return 0.0f;
    }
    auto fn = reinterpret_cast<GetFovFn>(g_methods.cameraGetFov->methodPointer);
    return fn(cam, g_methods.cameraGetFov);
}

void CallSetFov(void* cam, float fov) {
    if (!cam || !g_methods.cameraSetFov || !g_methods.cameraSetFov->methodPointer) {
        return;
    }
    auto fn = reinterpret_cast<SetFovFn>(g_methods.cameraSetFov->methodPointer);
    fn(cam, fov, g_methods.cameraSetFov);
}

bool CallGetViewMatrix(void* cam, Mat4& outMat) {
    if (!cam || !g_methods.cameraGetViewMat || !g_methods.cameraGetViewMat->methodPointer) {
        return false;
    }
    auto fn = reinterpret_cast<GetMatrixInjectedFn>(g_methods.cameraGetViewMat->methodPointer);
    fn(cam, &outMat, g_methods.cameraGetViewMat);
    return true;
}

bool CallGetProjMatrix(void* cam, Mat4& outMat) {
    if (!cam || !g_methods.cameraGetProjMat || !g_methods.cameraGetProjMat->methodPointer) {
        return false;
    }
    auto fn = reinterpret_cast<GetMatrixInjectedFn>(g_methods.cameraGetProjMat->methodPointer);
    fn(cam, &outMat, g_methods.cameraGetProjMat);
    return true;
}

bool CallWorldToScreenUnity(void* cam, const Vec3& worldPos, Vec3& outUnityScreen) {
    if (!cam || !g_methods.cameraWorldToScreen || !g_methods.cameraWorldToScreen->methodPointer) {
        return false;
    }
    auto fn = reinterpret_cast<WorldToScreenInjectedFn>(g_methods.cameraWorldToScreen->methodPointer);
    fn(cam, &worldPos, kCameraEyeMono, &outUnityScreen, g_methods.cameraWorldToScreen);
    return true;
}

void* CallGetTransform(void* component) {
    if (!component || !g_methods.componentGetTransform || !g_methods.componentGetTransform->methodPointer) {
        return nullptr;
    }
    auto fn = reinterpret_cast<GetTransformFn>(g_methods.componentGetTransform->methodPointer);
    return fn(component, g_methods.componentGetTransform);
}

bool CallGetPosition(void* transform, Vec3& outPos) {
    if (!transform || !g_methods.transformGetPosition || !g_methods.transformGetPosition->methodPointer) {
        return false;
    }
    auto fn = reinterpret_cast<GetPositionInjectedFn>(g_methods.transformGetPosition->methodPointer);
    fn(transform, &outPos, g_methods.transformGetPosition);
    return true;
}

Vec3 ExtractForwardFromViewMatrix(const Mat4& view) {
    // Unity's worldToCameraMatrix follows OpenGL camera space (-Z forward).
    // Row 2 of the rotation part is (m[2], m[6], m[10]) = camera -Forward,
    // so negating row 2 gives the camera's world-space Forward unit vector.
    Vec3 fwd{-view.m[2], -view.m[6], -view.m[10]};
    const float len = std::sqrt(fwd.x * fwd.x + fwd.y * fwd.y + fwd.z * fwd.z);
    if (len > 1e-5f) {
        fwd.x /= len;
        fwd.y /= len;
        fwd.z /= len;
    } else {
        fwd = {0.0f, 0.0f, 1.0f};
    }
    return fwd;
}

void RestoreStateOnMainThread() {
    if (g_weOverrodeTimeScale) {
        CallSetTimeScale(1.0f);
        g_weOverrodeTimeScale = false;
    }
    if (g_weOverrodeFov && g_hasOriginalFov) {
        if (void* cam = CallGetMainCamera()) {
            CallSetFov(cam, g_originalFov);
        }
        g_weOverrodeFov = false;
    }
    g_restoredOnMainThread.store(true, std::memory_order_release);
}

void __cdecl HookedLateUpdate(void* arg0, void* arg1) {
    InFlightGuard guard;

    static thread_local bool inReentry = false;
    if (inReentry) {
        if (g_origLateUpdate) {
            g_origLateUpdate(arg0, arg1);
        }
        return;
    }
    inReentry = true;

    // Run the game's LateUpdate FIRST so camera controllers finish updating
    // transforms for this frame before we sample view/projection matrices.
    if (g_origLateUpdate) {
        g_origLateUpdate(arg0, arg1);
    }

    if (g_restoreAndStop.load(std::memory_order_acquire)) {
        if (!g_restoredOnMainThread.load(std::memory_order_acquire)) {
            RestoreStateOnMainThread();
        }
        inReentry = false;
        return;
    }

    // Grab current UI control requests and clear one-shot triggers.
    RuntimeControls ctrl{};
    {
        std::lock_guard<std::mutex> lock(g_stateMutex);
        ctrl = g_controls;
        g_controls.captureMarkerAhead5m = false;
        g_controls.clearMarker = false;
    }

    // 1. TimeScale control (clamped to [0.1, 5.0], restores 1.0 on disable)
    if (ctrl.overrideTimeScale) {
        const float clampedTs = std::clamp(ctrl.desiredTimeScale, 0.1f, 5.0f);
        CallSetTimeScale(clampedTs);
        g_weOverrodeTimeScale = true;
    } else if (g_weOverrodeTimeScale) {
        CallSetTimeScale(1.0f);
        g_weOverrodeTimeScale = false;
    }

    const float currentTimeScale = CallGetTimeScale();
    const int screenW = CallGetScreenWidth();
    const int screenH = CallGetScreenHeight();

    // 2. Main camera sampling & FOV control
    void* cam = CallGetMainCamera();
    bool hasMainCam = (cam != nullptr);
    Vec3 camPos{};
    Vec3 camForward{0.0f, 0.0f, 1.0f};
    float camFov = 0.0f;
    Mat4 viewMat{};
    Mat4 projMat{};

    if (hasMainCam) {
        const float liveFov = CallGetFov(cam);
        if (!g_hasOriginalFov && liveFov > 1.0f) {
            g_originalFov = liveFov;
            g_hasOriginalFov = true;
        }

        if (ctrl.overrideFov) {
            if (!g_weOverrodeFov && liveFov > 1.0f) {
                g_originalFov = liveFov;
                g_hasOriginalFov = true;
            }
            const float clampedFov = std::clamp(ctrl.desiredFov, 30.0f, 110.0f);
            CallSetFov(cam, clampedFov);
            g_weOverrodeFov = true;
        } else if (g_weOverrodeFov && g_hasOriginalFov) {
            CallSetFov(cam, g_originalFov);
            g_weOverrodeFov = false;
        }

        camFov = CallGetFov(cam);

        if (void* transform = CallGetTransform(cam)) {
            CallGetPosition(transform, camPos);
        }

        const bool gotView = CallGetViewMatrix(cam, viewMat);
        CallGetProjMatrix(cam, projMat);
        if (gotView) {
            camForward = ExtractForwardFromViewMatrix(viewMat);
        }
    }

    // 3. Test 3D marker placement and dual WorldToScreen verification
    if (ctrl.clearMarker) {
        g_markerEnabled = false;
    }
    if (ctrl.captureMarkerAhead5m && hasMainCam) {
        constexpr float kAheadMeters = 5.0f;
        g_markerWorldPos = Vec3{
            camPos.x + camForward.x * kAheadMeters,
            camPos.y + camForward.y * kAheadMeters,
            camPos.z + camForward.z * kAheadMeters,
        };
        g_markerEnabled = true;
    }

    bool unityProjected = false;
    Vec3 unityScreenImgui{};
    bool customProjected = false;
    Vec3 customScreenImgui{};
    float deltaPx = 0.0f;

    if (g_markerEnabled && hasMainCam && screenW > 0 && screenH > 0) {
        Vec3 unityRaw{};
        if (CallWorldToScreenUnity(cam, g_markerWorldPos, unityRaw) && unityRaw.z > 0.0f) {
            unityProjected = true;
            // Unity's WorldToScreenPoint has bottom-left origin (y=0 at bottom);
            // ImGui uses top-left origin (y=0 at top), so flip Y via screenH - y.
            unityScreenImgui = Vec3{
                unityRaw.x,
                static_cast<float>(screenH) - unityRaw.y,
                unityRaw.z,
            };
        }

        customProjected = WorldToScreen(
            g_markerWorldPos,
            viewMat,
            projMat,
            static_cast<float>(screenW),
            static_cast<float>(screenH),
            customScreenImgui);

        if (unityProjected && customProjected) {
            const float dx = unityScreenImgui.x - customScreenImgui.x;
            const float dy = unityScreenImgui.y - customScreenImgui.y;
            deltaPx = std::hypot(dx, dy);
        }
    }

    ++g_tickCounter;

    // Publish snapshot for DX11 render thread
    {
        std::lock_guard<std::mutex> lock(g_stateMutex);
        g_snapshot.mainThreadTicks = g_tickCounter;
        g_snapshot.screenW = screenW;
        g_snapshot.screenH = screenH;
        g_snapshot.currentTimeScale = currentTimeScale;
        g_snapshot.hasMainCamera = hasMainCam;
        g_snapshot.camPos = camPos;
        g_snapshot.camForward = camForward;
        g_snapshot.camFov = camFov;
        g_snapshot.originalFov = g_originalFov;
        g_snapshot.hasOriginalFov = g_hasOriginalFov;
        g_snapshot.viewMatrix = viewMat;
        g_snapshot.projMatrix = projMat;
        g_snapshot.markerEnabled = g_markerEnabled;
        g_snapshot.markerWorldPos = g_markerWorldPos;
        g_snapshot.unityProjected = unityProjected;
        g_snapshot.unityScreenImgui = unityScreenImgui;
        g_snapshot.customProjected = customProjected;
        g_snapshot.customScreenImgui = customScreenImgui;
        g_snapshot.deltaPx = deltaPx;
    }

    inReentry = false;
}

} // namespace

bool WorldToScreen(
    const Vec3& world,
    const Mat4& view,
    const Mat4& proj,
    float screenW,
    float screenH,
    Vec3& outScreen) {
    if (screenW <= 0.0f || screenH <= 0.0f) {
        return false;
    }

    // Step 1: World space -> Camera (view) space using column-major Mat4 (m[row + col*4]).
    const float vx = view.m[0] * world.x + view.m[4] * world.y + view.m[8] * world.z + view.m[12];
    const float vy = view.m[1] * world.x + view.m[5] * world.y + view.m[9] * world.z + view.m[13];
    const float vz = view.m[2] * world.x + view.m[6] * world.y + view.m[10] * world.z + view.m[14];
    const float vw = view.m[3] * world.x + view.m[7] * world.y + view.m[11] * world.z + view.m[15];

    // Unity's worldToCameraMatrix uses OpenGL convention (-Z forward).
    // Points with vz >= 0 are on or behind the camera plane.
    if (vz >= -1e-4f) {
        return false;
    }

    // Step 2: Camera space -> Homogeneous clip space (OpenGL NDC [-1, 1]).
    const float cx = proj.m[0] * vx + proj.m[4] * vy + proj.m[8] * vz + proj.m[12] * vw;
    const float cy = proj.m[1] * vx + proj.m[5] * vy + proj.m[9] * vz + proj.m[13] * vw;
    const float cw = proj.m[3] * vx + proj.m[7] * vy + proj.m[11] * vz + proj.m[15] * vw;

    if (cw <= 1e-4f) {
        return false;
    }

    // Step 3: Perspective divide -> NDC [-1, +1].
    const float invW = 1.0f / cw;
    const float ndcX = cx * invW;
    const float ndcY = cy * invW;

    // Step 4: NDC -> ImGui top-left screen coordinates (Y flipped compared to Unity's bottom-left).
    outScreen.x = (ndcX * 0.5f + 0.5f) * screenW;
    outScreen.y = (0.5f - ndcY * 0.5f) * screenH;
    outScreen.z = -vz; // positive distance in front of camera, matching Unity WorldToScreenPoint.z
    return true;
}

bool UnityRuntime::Install() {
    if (g_installed.load(std::memory_order_acquire)) {
        return true;
    }
    if (!il2cpp::IsReady()) {
        core::LogWarn("unity", "UnityRuntime::Install called before IL2CPP API is ready.");
        return false;
    }

    // Attach our worker thread to the IL2CPP domain for safe metadata lookups.
    il2cpp::ScopedThreadAttach attach;
    if (!attach.IsAttached()) {
        core::LogWarn("unity", "Failed to attach worker thread to IL2CPP domain (domain not ready yet).");
        return false;
    }

    // Locate Main-Thread LateUpdate hook target (primary: Beyond.GameApp, fallback: Beyond.TimeManager).
    std::string hookName;
    const il2cpp::MethodInfo* lateUpdate = il2cpp::FindMethod(
        "Entry.Beyond.dll", "Beyond", "GameApp", "LateUpdate", 0);
    if (lateUpdate && lateUpdate->methodPointer) {
        hookName = "[Entry.Beyond.dll] Beyond.GameApp::LateUpdate";
    } else {
        lateUpdate = il2cpp::FindMethod(
            "Common.Beyond.dll", "Beyond", "TimeManager", "LateUpdate", 0);
        if (lateUpdate && lateUpdate->methodPointer) {
            hookName = "[Common.Beyond.dll] Beyond.TimeManager::LateUpdate";
        }
    }

    if (!lateUpdate || !lateUpdate->methodPointer) {
        core::LogWarn("unity", "Could not resolve LateUpdate hook target yet.");
        return false;
    }

    ResolvedMethods resolved{};
    resolved.lateUpdate = lateUpdate;

    auto resolve = [&](const char* asmName, const char* ns, const char* cls, const char* name, int argc) {
        const il2cpp::MethodInfo* m = il2cpp::FindMethod(asmName, ns, cls, name, argc);
        if (m && m->methodPointer) {
            ++resolved.countResolved;
        }
        return m;
    };

    constexpr const char* kCoreMod = "UnityEngine.CoreModule.dll";
    resolved.timeGetScale = resolve(kCoreMod, "UnityEngine", "Time", "get_timeScale", 0);
    resolved.timeSetScale = resolve(kCoreMod, "UnityEngine", "Time", "set_timeScale", 1);
    resolved.screenGetWidth = resolve(kCoreMod, "UnityEngine", "Screen", "get_width", 0);
    resolved.screenGetHeight = resolve(kCoreMod, "UnityEngine", "Screen", "get_height", 0);
    resolved.cameraGetMain = resolve(kCoreMod, "UnityEngine", "Camera", "get_main", 0);
    resolved.cameraGetFov = resolve(kCoreMod, "UnityEngine", "Camera", "get_fieldOfView", 0);
    resolved.cameraSetFov = resolve(kCoreMod, "UnityEngine", "Camera", "set_fieldOfView", 1);
    resolved.cameraGetViewMat = resolve(kCoreMod, "UnityEngine", "Camera", "get_worldToCameraMatrix_Injected", 1);
    resolved.cameraGetProjMat = resolve(kCoreMod, "UnityEngine", "Camera", "get_projectionMatrix_Injected", 1);
    resolved.cameraWorldToScreen = resolve(kCoreMod, "UnityEngine", "Camera", "WorldToScreenPoint_Injected", 3);
    resolved.componentGetTransform = resolve(kCoreMod, "UnityEngine", "Component", "get_transform", 0);
    resolved.transformGetPosition = resolve(kCoreMod, "UnityEngine", "Transform", "get_position_Injected", 1);

    g_methods = resolved;
    g_restoreAndStop.store(false, std::memory_order_release);
    g_restoredOnMainThread.store(false, std::memory_order_release);

    g_hookTargetAddr = lateUpdate->methodPointer;
    MH_STATUS status = MH_CreateHook(
        g_hookTargetAddr,
        reinterpret_cast<void*>(&HookedLateUpdate),
        reinterpret_cast<void**>(&g_origLateUpdate));
    if (status != MH_OK) {
        core::LogError("unity", "MH_CreateHook(%s) failed: status=%d", hookName.c_str(), static_cast<int>(status));
        g_hookTargetAddr = nullptr;
        return false;
    }

    status = MH_EnableHook(g_hookTargetAddr);
    if (status != MH_OK) {
        core::LogError("unity", "MH_EnableHook(%s) failed: status=%d", hookName.c_str(), static_cast<int>(status));
        MH_RemoveHook(g_hookTargetAddr);
        g_hookTargetAddr = nullptr;
        g_origLateUpdate = nullptr;
        return false;
    }

    {
        std::lock_guard<std::mutex> lock(g_stateMutex);
        g_snapshot.hookInstalled = true;
        g_snapshot.hookTargetName = hookName;
        g_snapshot.resolvedMethods = resolved.countResolved;
        g_snapshot.totalMethods = ResolvedMethods::kTotalApiMethods;
    }

    g_installed.store(true, std::memory_order_release);
    core::LogInfo(
        "unity",
        "Installed Main-Thread hook on %s (API methods: %d/%d).",
        hookName.c_str(),
        resolved.countResolved,
        ResolvedMethods::kTotalApiMethods);
    return true;
}

void UnityRuntime::Shutdown() {
    if (!g_installed.exchange(false, std::memory_order_acq_rel)) {
        return;
    }

    core::LogInfo("unity", "Shutting down UnityRuntime (restoring TimeScale/FOV on main thread)...");

    // Request the next LateUpdate tick on Unity's main thread to restore modified TimeScale/FOV.
    g_restoreAndStop.store(true, std::memory_order_release);
    for (int i = 0; i < 30 && !g_restoredOnMainThread.load(std::memory_order_acquire); ++i) {
        Sleep(10);
    }

    if (g_hookTargetAddr) {
        MH_DisableHook(g_hookTargetAddr);
        MH_RemoveHook(g_hookTargetAddr);
        g_hookTargetAddr = nullptr;
    }

    // Wait for any in-flight LateUpdate hook invocation to finish cleanly.
    for (int i = 0; i < 200 && g_inFlightHooks.load(std::memory_order_acquire) > 0; ++i) {
        Sleep(5);
    }
    Sleep(10);

    g_origLateUpdate = nullptr;
    g_methods = {};

    {
        std::lock_guard<std::mutex> lock(g_stateMutex);
        g_snapshot.hookInstalled = false;
    }

    core::LogInfo("unity", "UnityRuntime shutdown complete.");
}

bool UnityRuntime::IsInstalled() {
    return g_installed.load(std::memory_order_acquire);
}

RuntimeSnapshot UnityRuntime::GetSnapshot() {
    std::lock_guard<std::mutex> lock(g_stateMutex);
    return g_snapshot;
}

RuntimeControls UnityRuntime::GetControls() {
    std::lock_guard<std::mutex> lock(g_stateMutex);
    return g_controls;
}

void UnityRuntime::UpdateControls(const RuntimeControls& controls) {
    std::lock_guard<std::mutex> lock(g_stateMutex);
    g_controls.overrideTimeScale = controls.overrideTimeScale;
    g_controls.desiredTimeScale = std::clamp(controls.desiredTimeScale, 0.1f, 5.0f);
    g_controls.overrideFov = controls.overrideFov;
    g_controls.desiredFov = std::clamp(controls.desiredFov, 30.0f, 110.0f);
}

void UnityRuntime::TriggerCaptureMarkerAhead5m() {
    std::lock_guard<std::mutex> lock(g_stateMutex);
    g_controls.captureMarkerAhead5m = true;
}

void UnityRuntime::TriggerClearMarker() {
    std::lock_guard<std::mutex> lock(g_stateMutex);
    g_controls.clearMarker = true;
}

} // namespace ef::features
