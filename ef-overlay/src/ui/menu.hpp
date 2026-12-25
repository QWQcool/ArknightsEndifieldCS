#pragma once

#include "hooks/dx11_hook.hpp"

namespace ef::ui {

// Configures the dark Dear ImGui color palette and spacing.
void ApplyOverlayTheme();

// Renders the background 3D->2D marker, compact status pill, and (when open) the 3-tab overlay window.
void RenderFrame(const hooks::Dx11Stats& dxStats, bool& menuOpen);

} // namespace ef::ui
