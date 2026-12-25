#include "ui/menu.hpp"

#include "core/config.hpp"
#include "core/logger.hpp"
#include "features/unity_runtime.hpp"

#include <imgui.h>

#include <cmath>
#include <cstdio>
#include <string>
#include <vector>

namespace ef::ui {

namespace {

bool g_showStatusPill = true;
bool g_logAutoScroll = true;

void DrawMatrix4x4Table(const char* tableId, const features::Mat4& mat) {
    constexpr ImGuiTableFlags kFlags =
        ImGuiTableFlags_Borders | ImGuiTableFlags_RowBg | ImGuiTableFlags_SizingFixedFit;
    if (!ImGui::BeginTable(tableId, 4, kFlags)) {
        return;
    }
    for (int r = 0; r < 4; ++r) {
        ImGui::TableNextRow();
        for (int c = 0; c < 4; ++c) {
            ImGui::TableSetColumnIndex(c);
            ImGui::Text("%9.4f", static_cast<double>(mat.At(r, c)));
        }
    }
    ImGui::EndTable();
}

void DrawStatusPill(const hooks::Dx11Stats& dx, const features::RuntimeSnapshot& snap) {
    if (!g_showStatusPill) {
        return;
    }

    ImDrawList* draw = ImGui::GetBackgroundDrawList();
    char pillText[256]{};
    std::snprintf(
        pillText,
        sizeof(pillText),
        "EF-Overlay  |  %.1f FPS (%.2f ms)  |  %ux%u  |  MainTick: %llu  |  [Insert] 菜单  [End] 卸载",
        static_cast<double>(dx.fps),
        static_cast<double>(dx.frameTimeMs),
        dx.backBufferW,
        dx.backBufferH,
        static_cast<unsigned long long>(snap.mainThreadTicks));

    const ImVec2 textSize = ImGui::CalcTextSize(pillText);
    const ImVec2 pad(10.0f, 6.0f);
    const ImVec2 pos(14.0f, 14.0f);
    const ImVec2 boxMax(pos.x + textSize.x + pad.x * 2.0f, pos.y + textSize.y + pad.y * 2.0f);

    draw->AddRectFilled(pos, boxMax, IM_COL32(16, 20, 26, 210), 6.0f);
    draw->AddRect(pos, boxMax, IM_COL32(72, 184, 224, 180), 6.0f, 0, 1.2f);
    draw->AddText(ImVec2(pos.x + pad.x, pos.y + pad.y), IM_COL32(232, 240, 248, 255), pillText);
}

void DrawBackgroundMarker(const features::RuntimeSnapshot& snap) {
    if (!snap.markerEnabled || !snap.hasMainCamera) {
        return;
    }

    ImDrawList* bg = ImGui::GetBackgroundDrawList();
    const ImVec2 disp = ImGui::GetIO().DisplaySize;
    const float scaleX =
        (snap.screenW > 0 && disp.x > 0.0f) ? (disp.x / static_cast<float>(snap.screenW)) : 1.0f;
    const float scaleY =
        (snap.screenH > 0 && disp.y > 0.0f) ? (disp.y / static_cast<float>(snap.screenH)) : 1.0f;

    ImVec2 labelAnchor{};
    bool hasLabelAnchor = false;

    // 1. Unity Camera::WorldToScreenPoint marker (Cyan circle + crosshair)
    if (snap.unityProjected) {
        const ImVec2 p(snap.unityScreenImgui.x * scaleX, snap.unityScreenImgui.y * scaleY);
        const ImU32 colCyan = IM_COL32(64, 224, 255, 240);
        bg->AddCircle(p, 11.0f, colCyan, 24, 2.0f);
        bg->AddLine(ImVec2(p.x - 16.0f, p.y), ImVec2(p.x - 5.0f, p.y), colCyan, 1.8f);
        bg->AddLine(ImVec2(p.x + 5.0f, p.y), ImVec2(p.x + 16.0f, p.y), colCyan, 1.8f);
        bg->AddLine(ImVec2(p.x, p.y - 16.0f), ImVec2(p.x, p.y - 5.0f), colCyan, 1.8f);
        bg->AddLine(ImVec2(p.x, p.y + 5.0f), ImVec2(p.x, p.y + 16.0f), colCyan, 1.8f);
        labelAnchor = p;
        hasLabelAnchor = true;
    }

    // 2. Hand-written Mat4 WorldToScreen marker (Amber diamond)
    if (snap.customProjected) {
        const ImVec2 p(snap.customScreenImgui.x * scaleX, snap.customScreenImgui.y * scaleY);
        const ImU32 colAmber = IM_COL32(255, 196, 54, 240);
        const float r = 8.0f;
        const ImVec2 pts[4] = {
            ImVec2(p.x, p.y - r),
            ImVec2(p.x + r, p.y),
            ImVec2(p.x, p.y + r),
            ImVec2(p.x - r, p.y),
        };
        bg->AddPolyline(pts, 4, colAmber, ImDrawFlags_Closed, 2.0f);
        bg->AddCircleFilled(p, 2.5f, colAmber);
        if (!hasLabelAnchor) {
            labelAnchor = p;
            hasLabelAnchor = true;
        }
    }

    // 3. Projection info badge next to the projected marker
    if (hasLabelAnchor) {
        const float depth = snap.unityProjected ? snap.unityScreenImgui.z : snap.customScreenImgui.z;
        char badge[192]{};
        std::snprintf(
            badge,
            sizeof(badge),
            "3D 测试标点 (%.2fm)\nUnity(青圆) vs Mat4(黄菱)  Δ=%.2f px",
            static_cast<double>(depth),
            static_cast<double>(snap.deltaPx));

        const ImVec2 txtPos(labelAnchor.x + 18.0f, labelAnchor.y - 14.0f);
        const ImVec2 txtSize = ImGui::CalcTextSize(badge);
        bg->AddRectFilled(
            ImVec2(txtPos.x - 6.0f, txtPos.y - 4.0f),
            ImVec2(txtPos.x + txtSize.x + 6.0f, txtPos.y + txtSize.y + 4.0f),
            IM_COL32(14, 18, 24, 210),
            4.0f);
        bg->AddRect(
            ImVec2(txtPos.x - 6.0f, txtPos.y - 4.0f),
            ImVec2(txtPos.x + txtSize.x + 6.0f, txtPos.y + txtSize.y + 4.0f),
            IM_COL32(255, 196, 54, 160),
            4.0f);
        bg->AddText(txtPos, IM_COL32(240, 244, 250, 255), badge);
    }
}

void RenderTabOverview(const hooks::Dx11Stats& dx, const features::RuntimeSnapshot& snap) {
    ImGui::TextColored(ImVec4(0.35f, 0.82f, 0.98f, 1.0f), "渲染管线与钩子状态 (DX11 + Unity Main Thread)");
    ImGui::Separator();

    if (ImGui::BeginTable("overview_stats", 2, ImGuiTableFlags_BordersInnerV | ImGuiTableFlags_RowBg)) {
        ImGui::TableSetupColumn("项目", ImGuiTableColumnFlags_WidthFixed, 170.0f);
        ImGui::TableSetupColumn("数值", ImGuiTableColumnFlags_WidthStretch);

        auto rowText = [](const char* label, const char* fmt, auto... args) {
            ImGui::TableNextRow();
            ImGui::TableSetColumnIndex(0);
            ImGui::TextUnformatted(label);
            ImGui::TableSetColumnIndex(1);
            ImGui::Text(fmt, args...);
        };

        rowText("帧率 / 帧耗时", "%.1f FPS  (%.2f ms)", static_cast<double>(dx.fps), static_cast<double>(dx.frameTimeMs));
        rowText("DX11 BackBuffer", "%u x %u  (Present #%llu)", dx.backBufferW, dx.backBufferH, static_cast<unsigned long long>(dx.presentCount));
        rowText("Unity Screen 分辨率", "%d x %d", snap.screenW, snap.screenH);
        rowText("目标窗口 HWND", "0x%p", static_cast<void*>(dx.hwnd));
        rowText("中文字体", "%s", dx.fontName.c_str());
        rowText(
            "主线程 LateUpdate 钩子",
            "%s",
            snap.hookInstalled ? snap.hookTargetName.c_str() : "等待 GameAssembly.dll / 场景初始化...");
        rowText(
            "主线程 Tick / API 解析",
            "Tick #%llu  (%d / %d methods)",
            static_cast<unsigned long long>(snap.mainThreadTicks),
            snap.resolvedMethods,
            snap.totalMethods);
        ImGui::EndTable();
    }

    ImGui::Spacing();
    ImGui::TextColored(ImVec4(0.35f, 0.82f, 0.98f, 1.0f), "时间流速测试 (UnityEngine.Time::timeScale)");
    ImGui::Separator();

    features::RuntimeControls ctrl = features::UnityRuntime::GetControls();
    bool controlsDirty = false;

    ImGui::Text("当前实时 Time.timeScale: %.3fx", static_cast<double>(snap.currentTimeScale));
    if (ImGui::Checkbox("启用 TimeScale 覆盖（关闭或卸载时自动恢复 1.0x）", &ctrl.overrideTimeScale)) {
        controlsDirty = true;
    }

    ImGui::BeginDisabled(!ctrl.overrideTimeScale);
    if (ImGui::SliderFloat("目标倍率", &ctrl.desiredTimeScale, 0.1f, 5.0f, "%.2fx")) {
        controlsDirty = true;
    }
    const float presets[] = {0.25f, 0.5f, 1.0f, 2.0f, 3.0f};
    for (int i = 0; i < 5; ++i) {
        if (i > 0) {
            ImGui::SameLine();
        }
        char btnLabel[24]{};
        std::snprintf(btnLabel, sizeof(btnLabel), "%.2gx", static_cast<double>(presets[i]));
        if (ImGui::Button(btnLabel, ImVec2(54.0f, 0.0f))) {
            ctrl.desiredTimeScale = presets[i];
            controlsDirty = true;
        }
    }
    ImGui::EndDisabled();

    if (controlsDirty) {
        features::UnityRuntime::UpdateControls(ctrl);
    }

    ImGui::Spacing();
    ImGui::Separator();
    ImGui::Checkbox("显示左上角悬浮状态条", &g_showStatusPill);
    ImGui::TextDisabled("快捷键：Insert 切换面板显示/隐藏，End 安全卸载 DLL。");

    ImGui::Spacing();
    ImGui::PushStyleColor(ImGuiCol_Button, ImVec4(0.68f, 0.18f, 0.20f, 0.90f));
    ImGui::PushStyleColor(ImGuiCol_ButtonHovered, ImVec4(0.82f, 0.24f, 0.26f, 1.00f));
    ImGui::PushStyleColor(ImGuiCol_ButtonActive, ImVec4(0.55f, 0.14f, 0.16f, 1.00f));
    if (ImGui::Button("安全卸载 DLL (End)", ImVec2(200.0f, 32.0f))) {
        core::LogInfo("ui", "Unload button clicked: requesting clean DLL unload.");
        core::RequestUnload();
    }
    ImGui::PopStyleColor(3);
}

void RenderTabCameraAndProjection(const features::RuntimeSnapshot& snap) {
    ImGui::TextColored(ImVec4(0.35f, 0.82f, 0.98f, 1.0f), "主相机状态 (Camera.main)");
    ImGui::Separator();

    if (!snap.hookInstalled) {
        ImGui::TextColored(ImVec4(1.0f, 0.78f, 0.30f, 1.0f), "IL2CPP 主线程钩子尚未就绪，等待游戏加载完成...");
        return;
    }

    if (!snap.hasMainCamera) {
        ImGui::TextColored(ImVec4(1.0f, 0.78f, 0.30f, 1.0f), "当前无激活的 Camera.main（例如仍在加载画面）。");
    } else {
        ImGui::Text(
            "相机世界坐标 (Position):  X=%.3f   Y=%.3f   Z=%.3f",
            static_cast<double>(snap.camPos.x),
            static_cast<double>(snap.camPos.y),
            static_cast<double>(snap.camPos.z));
        ImGui::Text(
            "相机前向单位向量 (Fwd) :  X=%.3f   Y=%.3f   Z=%.3f",
            static_cast<double>(snap.camForward.x),
            static_cast<double>(snap.camForward.y),
            static_cast<double>(snap.camForward.z));
        ImGui::Text(
            "当前视野角 (FOV)       :  %.2f°   (原始记录: %s%.2f°)",
            static_cast<double>(snap.camFov),
            snap.hasOriginalFov ? "" : "~",
            static_cast<double>(snap.originalFov));
    }

    features::RuntimeControls ctrl = features::UnityRuntime::GetControls();
    bool controlsDirty = false;
    if (ImGui::Checkbox("启用 FOV 覆盖（关闭或卸载时恢复原始 FOV）", &ctrl.overrideFov)) {
        if (ctrl.overrideFov && snap.camFov >= 30.0f && snap.camFov <= 110.0f) {
            ctrl.desiredFov = snap.camFov;
        }
        controlsDirty = true;
    }
    ImGui::BeginDisabled(!ctrl.overrideFov);
    if (ImGui::SliderFloat("目标 FOV (°)", &ctrl.desiredFov, 30.0f, 110.0f, "%.1f°")) {
        controlsDirty = true;
    }
    ImGui::SameLine();
    if (ImGui::Button("恢复原值")) {
        ctrl.overrideFov = false;
        controlsDirty = true;
    }
    ImGui::EndDisabled();
    if (controlsDirty) {
        features::UnityRuntime::UpdateControls(ctrl);
    }

    ImGui::Spacing();
    ImGui::TextColored(ImVec4(0.35f, 0.82f, 0.98f, 1.0f), "3D → 2D 投影验证 (Unity 内置 vs 手写 View×Proj 矩阵)");
    ImGui::Separator();

    ImGui::BeginDisabled(!snap.hasMainCamera);
    if (ImGui::Button("在相机前方 5m 放置测试标点", ImVec2(230.0f, 30.0f))) {
        features::UnityRuntime::TriggerCaptureMarkerAhead5m();
    }
    ImGui::EndDisabled();
    ImGui::SameLine();
    ImGui::BeginDisabled(!snap.markerEnabled);
    if (ImGui::Button("清除测试标点", ImVec2(120.0f, 30.0f))) {
        features::UnityRuntime::TriggerClearMarker();
    }
    ImGui::EndDisabled();

    if (snap.markerEnabled) {
        ImGui::Text(
            "标点世界坐标: (%.3f, %.3f, %.3f)",
            static_cast<double>(snap.markerWorldPos.x),
            static_cast<double>(snap.markerWorldPos.y),
            static_cast<double>(snap.markerWorldPos.z));

        if (ImGui::BeginTable("proj_compare", 4, ImGuiTableFlags_Borders | ImGuiTableFlags_RowBg)) {
            ImGui::TableSetupColumn("投影来源", ImGuiTableColumnFlags_WidthFixed, 175.0f);
            ImGui::TableSetupColumn("可见性", ImGuiTableColumnFlags_WidthFixed, 72.0f);
            ImGui::TableSetupColumn("ImGui 屏幕坐标 (X, Y)", ImGuiTableColumnFlags_WidthStretch);
            ImGui::TableSetupColumn("深度 Z (m)", ImGuiTableColumnFlags_WidthFixed, 90.0f);
            ImGui::TableHeadersRow();

            ImGui::TableNextRow();
            ImGui::TableSetColumnIndex(0);
            ImGui::TextColored(ImVec4(0.25f, 0.88f, 1.0f, 1.0f), "Unity WorldToScreenPoint");
            ImGui::TableSetColumnIndex(1);
            ImGui::TextUnformatted(snap.unityProjected ? "前方" : "背面");
            ImGui::TableSetColumnIndex(2);
            if (snap.unityProjected) {
                ImGui::Text("(%.2f, %.2f)", static_cast<double>(snap.unityScreenImgui.x), static_cast<double>(snap.unityScreenImgui.y));
            } else {
                ImGui::TextUnformatted("--");
            }
            ImGui::TableSetColumnIndex(3);
            if (snap.unityProjected) {
                ImGui::Text("%.3f", static_cast<double>(snap.unityScreenImgui.z));
            } else {
                ImGui::TextUnformatted("--");
            }

            ImGui::TableNextRow();
            ImGui::TableSetColumnIndex(0);
            ImGui::TextColored(ImVec4(1.0f, 0.77f, 0.21f, 1.0f), "手写 C++ Mat4 WorldToScreen");
            ImGui::TableSetColumnIndex(1);
            ImGui::TextUnformatted(snap.customProjected ? "前方" : "背面");
            ImGui::TableSetColumnIndex(2);
            if (snap.customProjected) {
                ImGui::Text("(%.2f, %.2f)", static_cast<double>(snap.customScreenImgui.x), static_cast<double>(snap.customScreenImgui.y));
            } else {
                ImGui::TextUnformatted("--");
            }
            ImGui::TableSetColumnIndex(3);
            if (snap.customProjected) {
                ImGui::Text("%.3f", static_cast<double>(snap.customScreenImgui.z));
            } else {
                ImGui::TextUnformatted("--");
            }

            ImGui::EndTable();
        }

        if (snap.unityProjected && snap.customProjected) {
            const ImVec4 errCol = (snap.deltaPx < 1.0f)
                                      ? ImVec4(0.30f, 0.90f, 0.45f, 1.0f)
                                      : ImVec4(1.0f, 0.55f, 0.25f, 1.0f);
            ImGui::TextColored(errCol, "两者像素偏差 Δ = %.4f px  (青色圆环与黄色菱形应在屏幕上完全重合)", static_cast<double>(snap.deltaPx));
        } else {
            ImGui::TextDisabled("当前标点位于相机背后，转动视角面向标点即可在屏幕看到叠加图形。");
        }
    } else {
        ImGui::TextDisabled("点击上方按钮在相机前方 5 米放置 3D 测试标点，转动视角可验证矩阵投影精度。");
    }

    ImGui::Spacing();
    if (ImGui::CollapsingHeader("查看实时 4x4 视图/投影矩阵 (Column-Major)")) {
        ImGui::TextUnformatted("Camera.worldToCameraMatrix (View):");
        DrawMatrix4x4Table("view_mat_table", snap.viewMatrix);
        ImGui::Spacing();
        ImGui::TextUnformatted("Camera.projectionMatrix (Proj):");
        DrawMatrix4x4Table("proj_mat_table", snap.projMatrix);
    }
}

void RenderTabConfigAndLogs() {
    const core::ConfigResult cfg = core::ActiveConfigStore::Instance().Get();

    ImGui::TextColored(ImVec4(0.35f, 0.82f, 0.98f, 1.0f), "目录白名单配置 (ef-overlay.txt)");
    ImGui::Separator();

    ImGui::Text(
        "授权状态 : %s",
        cfg.authorized ? "已授权 (Authorized)" : "未授权 (Blocked)");
    ImGui::TextWrapped("配置文件 : %s", core::WideToUtf8(cfg.configPath).c_str());
    ImGui::TextWrapped("当前目录 : %s", core::WideToUtf8(cfg.exeDir).c_str());
    ImGui::TextWrapped("命中规则 : %s", core::WideToUtf8(cfg.matchedRule).c_str());
    if (!cfg.customDllPath.empty()) {
        ImGui::TextWrapped("自定义 dll= : %s", core::WideToUtf8(cfg.customDllPath).c_str());
    }
    ImGui::TextWrapped("日志文件 : %s", core::WideToUtf8(core::Logger::Instance().GetLogFilePath()).c_str());

    if (ImGui::TreeNode("已解析的允许目录列表")) {
        for (size_t i = 0; i < cfg.allowedDirs.size(); ++i) {
            ImGui::BulletText("[%zu] %s", i + 1, core::WideToUtf8(cfg.allowedDirs[i]).c_str());
        }
        ImGui::TreePop();
    }

    ImGui::Spacing();
    ImGui::TextColored(ImVec4(0.35f, 0.82f, 0.98f, 1.0f), "运行日志 (环形缓冲区，最近 128 条)");
    ImGui::Separator();

    if (ImGui::Button("清空显示")) {
        core::Logger::Instance().ClearRing();
    }
    ImGui::SameLine();
    ImGui::Checkbox("自动滚动到底部", &g_logAutoScroll);

    const std::vector<core::LogEntry> logs = core::Logger::Instance().Snapshot();
    if (ImGui::BeginChild("log_scroll_region", ImVec2(0.0f, 220.0f), ImGuiChildFlags_Borders, ImGuiWindowFlags_HorizontalScrollbar)) {
        for (const auto& entry : logs) {
            ImVec4 color(0.86f, 0.90f, 0.94f, 1.0f);
            if (entry.level == core::LogLevel::Warn) {
                color = ImVec4(1.0f, 0.82f, 0.35f, 1.0f);
            } else if (entry.level == core::LogLevel::Error) {
                color = ImVec4(1.0f, 0.42f, 0.42f, 1.0f);
            }
            ImGui::PushStyleColor(ImGuiCol_Text, color);
            ImGui::TextUnformatted(entry.text.c_str());
            ImGui::PopStyleColor();
        }
        if (g_logAutoScroll && ImGui::GetScrollY() >= ImGui::GetScrollMaxY() - 20.0f) {
            ImGui::SetScrollHereY(1.0f);
        }
    }
    ImGui::EndChild();
}

} // namespace

void ApplyOverlayTheme() {
    ImGui::StyleColorsDark();
    ImGuiStyle& style = ImGui::GetStyle();
    style.WindowRounding = 8.0f;
    style.FrameRounding = 5.0f;
    style.GrabRounding = 4.0f;
    style.TabRounding = 5.0f;
    style.ChildRounding = 5.0f;
    style.WindowPadding = ImVec2(12.0f, 10.0f);
    style.FramePadding = ImVec2(8.0f, 5.0f);
    style.ItemSpacing = ImVec2(8.0f, 6.0f);

    ImVec4* c = style.Colors;
    c[ImGuiCol_WindowBg] = ImVec4(0.07f, 0.09f, 0.12f, 0.93f);
    c[ImGuiCol_TitleBg] = ImVec4(0.05f, 0.07f, 0.10f, 0.96f);
    c[ImGuiCol_TitleBgActive] = ImVec4(0.09f, 0.14f, 0.20f, 0.98f);
    c[ImGuiCol_Border] = ImVec4(0.24f, 0.42f, 0.56f, 0.55f);
    c[ImGuiCol_FrameBg] = ImVec4(0.12f, 0.16f, 0.22f, 0.88f);
    c[ImGuiCol_FrameBgHovered] = ImVec4(0.18f, 0.26f, 0.36f, 0.95f);
    c[ImGuiCol_FrameBgActive] = ImVec4(0.22f, 0.34f, 0.46f, 1.00f);
    c[ImGuiCol_Tab] = ImVec4(0.10f, 0.14f, 0.20f, 0.90f);
    c[ImGuiCol_TabHovered] = ImVec4(0.20f, 0.48f, 0.66f, 0.95f);
    c[ImGuiCol_TabSelected] = ImVec4(0.16f, 0.40f, 0.56f, 1.00f);
    c[ImGuiCol_Button] = ImVec4(0.15f, 0.34f, 0.48f, 0.90f);
    c[ImGuiCol_ButtonHovered] = ImVec4(0.22f, 0.48f, 0.66f, 1.00f);
    c[ImGuiCol_ButtonActive] = ImVec4(0.12f, 0.28f, 0.40f, 1.00f);
    c[ImGuiCol_CheckMark] = ImVec4(0.35f, 0.85f, 1.00f, 1.00f);
    c[ImGuiCol_SliderGrab] = ImVec4(0.30f, 0.76f, 0.95f, 0.95f);
    c[ImGuiCol_SliderGrabActive] = ImVec4(0.45f, 0.88f, 1.00f, 1.00f);
    c[ImGuiCol_Header] = ImVec4(0.14f, 0.24f, 0.34f, 0.85f);
    c[ImGuiCol_HeaderHovered] = ImVec4(0.20f, 0.36f, 0.50f, 0.95f);
}

void RenderFrame(const hooks::Dx11Stats& dxStats, bool& menuOpen) {
    const features::RuntimeSnapshot snap = features::UnityRuntime::GetSnapshot();

    DrawBackgroundMarker(snap);
    DrawStatusPill(dxStats, snap);

    if (!menuOpen) {
        return;
    }

    ImGui::SetNextWindowSize(ImVec2(640.0f, 520.0f), ImGuiCond_FirstUseEver);
    ImGui::SetNextWindowPos(ImVec2(40.0f, 56.0f), ImGuiCond_FirstUseEver);

    if (ImGui::Begin("EF-Overlay — DX11 + IL2CPP 教学调试面板", &menuOpen)) {
        if (ImGui::BeginTabBar("ef_overlay_tabs")) {
            if (ImGui::BeginTabItem("概览 & DX11")) {
                RenderTabOverview(dxStats, snap);
                ImGui::EndTabItem();
            }
            if (ImGui::BeginTabItem("IL2CPP & 相机/投影")) {
                RenderTabCameraAndProjection(snap);
                ImGui::EndTabItem();
            }
            if (ImGui::BeginTabItem("配置 & 日志")) {
                RenderTabConfigAndLogs();
                ImGui::EndTabItem();
            }
            ImGui::EndTabBar();
        }
    }
    ImGui::End();
}

} // namespace ef::ui
