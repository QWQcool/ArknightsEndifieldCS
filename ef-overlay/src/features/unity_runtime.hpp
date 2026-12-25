#pragma once

#include <cstdint>
#include <string>

namespace ef::features {

struct Vec3 {
    float x = 0.0f;
    float y = 0.0f;
    float z = 0.0f;
};

// Unity Matrix4x4 is column-major: element at (row, col) is m[row + col * 4].
struct Mat4 {
    float m[16] = {};

    float At(int row, int col) const {
        return m[row + col * 4];
    }
};

// Hand-written 3D world -> 2D ImGui screen-space projection using Unity's
// column-major worldToCameraMatrix (view) and projectionMatrix (proj).
//
// Coordinate-system note (classic Unity vs ImGui gotcha):
//   - Unity's Camera.worldToCameraMatrix follows OpenGL camera space (-Z is forward).
//   - Unity's Camera.projectionMatrix maps visible points into OpenGL NDC [-1, +1]^3
//     with +Y pointing UP.
//   - Unity's Camera.WorldToScreenPoint returns bottom-left pixel coordinates
//     (y = 0 at bottom, y = screenH at top). Converting Unity's output to ImGui
//     requires flipping Y: imguiY = screenH - unityScreen.y.
//   - This function directly outputs ImGui top-left screen coordinates:
//       outScreen.x in [0, screenW] (left -> right)
//       outScreen.y in [0, screenH] (top  -> bottom)
//       outScreen.z = positive camera-space depth in meters (-viewPos.z)
// Returns false if the point lies behind the camera plane.
bool WorldToScreen(
    const Vec3& world,
    const Mat4& view,
    const Mat4& proj,
    float screenW,
    float screenH,
    Vec3& outScreen);

// Thread-safe read-only snapshot produced on Unity's Main Thread (LateUpdate)
// and consumed by the DX11 Present / ImGui render thread.
struct RuntimeSnapshot {
    bool hookInstalled = false;
    std::string hookTargetName;
    int resolvedMethods = 0;
    int totalMethods = 0;

    uint64_t mainThreadTicks = 0;
    int screenW = 0;
    int screenH = 0;

    float currentTimeScale = 1.0f;

    bool hasMainCamera = false;
    Vec3 camPos{};
    Vec3 camForward{0.0f, 0.0f, 1.0f};
    float camFov = 0.0f;
    float originalFov = 0.0f;
    bool hasOriginalFov = false;
    Mat4 viewMatrix{};
    Mat4 projMatrix{};

    // 3D -> 2D test marker projection comparison (Unity built-in vs hand-written Mat4)
    bool markerEnabled = false;
    Vec3 markerWorldPos{};
    bool unityProjected = false;
    Vec3 unityScreenImgui{};
    bool customProjected = false;
    Vec3 customScreenImgui{};
    float deltaPx = 0.0f;
};

// Thread-safe user control requests written by the ImGui UI and applied safely
// on Unity's Main Thread inside LateUpdate.
struct RuntimeControls {
    bool overrideTimeScale = false;
    float desiredTimeScale = 1.0f; // clamped [0.1f, 5.0f]; restores 1.0f on disable & shutdown

    bool overrideFov = false;
    float desiredFov = 60.0f;      // clamped [30.0f, 110.0f]; restores original FOV on disable & shutdown

    bool captureMarkerAhead5m = false; // one-shot trigger: places marker 5m in front of camera
    bool clearMarker = false;          // one-shot trigger: hides test marker
};

class UnityRuntime {
public:
    // Resolve 1.7.2 IL2CPP methods and hook LateUpdate via MinHook.
    // Safe to retry if IL2CPP assemblies have not finished loading yet.
    static bool Install();

    // Safely restores overridden TimeScale / FOV on Unity's main thread (if running),
    // unhooks LateUpdate, and waits for any in-flight hook execution to finish.
    static void Shutdown();

    static bool IsInstalled();

    static RuntimeSnapshot GetSnapshot();
    static RuntimeControls GetControls();
    static void UpdateControls(const RuntimeControls& controls);
    static void TriggerCaptureMarkerAhead5m();
    static void TriggerClearMarker();
};

} // namespace ef::features
