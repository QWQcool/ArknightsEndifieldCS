cmake_minimum_required(VERSION 3.24)
project(ef-overlay LANGUAGES CXX C)

set(CMAKE_CXX_STANDARD 20)
set(CMAKE_CXX_STANDARD_REQUIRED ON)
set(CMAKE_CXX_EXTENSIONS OFF)

# Ensure compatibility with older third-party CMakeLists (e.g. MinHook v1.3.3)
set(CMAKE_POLICY_VERSION_MINIMUM 3.5)

# Link MSVC runtime statically (/MT in Release, /MTd in Debug) across all targets
# so ef-overlay.dll runs cleanly across PCs without VC++ Redistributable issues.
set(CMAKE_MSVC_RUNTIME_LIBRARY "MultiThreaded$<$<CONFIG:Debug>:Debug>")

include(FetchContent)

# ---------------------------------------------------------------------------
# Dear ImGui v1.91.8 (DX11 + Win32 backend)
# ---------------------------------------------------------------------------
FetchContent_Declare(
    imgui
    GIT_REPOSITORY https://github.com/ocornut/imgui.git
    GIT_TAG        v1.91.8
    GIT_SHALLOW    TRUE
)

# ---------------------------------------------------------------------------
# MinHook v1.3.3
# ---------------------------------------------------------------------------
FetchContent_Declare(
    minhook
    GIT_REPOSITORY https://github.com/TsudaKageyu/minhook.git
    GIT_TAG        v1.3.3
    GIT_SHALLOW    TRUE
)

FetchContent_MakeAvailable(imgui minhook)

# Build Dear ImGui static library (DX11 + Win32)
add_library(imgui_dx11 STATIC
    "${imgui_SOURCE_DIR}/imgui.cpp"
    "${imgui_SOURCE_DIR}/imgui_draw.cpp"
    "${imgui_SOURCE_DIR}/imgui_tables.cpp"
    "${imgui_SOURCE_DIR}/imgui_widgets.cpp"
    "${imgui_SOURCE_DIR}/backends/imgui_impl_win32.cpp"
    "${imgui_SOURCE_DIR}/backends/imgui_impl_dx11.cpp"
)

target_include_directories(imgui_dx11 SYSTEM PUBLIC
    "${imgui_SOURCE_DIR}"
    "${imgui_SOURCE_DIR}/backends"
)

target_link_libraries(imgui_dx11 PUBLIC d3d11 dxgi)

# MinHook v1.3.3 does not ship a CMakeLists.txt; build it as a static library directly.
if(NOT TARGET minhook)
    if(CMAKE_SIZEOF_VOID_P EQUAL 8)
        set(MINHOOK_HDE_SRC "${minhook_SOURCE_DIR}/src/hde/hde64.c")
    else()
        set(MINHOOK_HDE_SRC "${minhook_SOURCE_DIR}/src/hde/hde32.c")
    endif()

    add_library(minhook STATIC
        "${minhook_SOURCE_DIR}/src/buffer.c"
        "${minhook_SOURCE_DIR}/src/hook.c"
        "${minhook_SOURCE_DIR}/src/trampoline.c"
        "${MINHOOK_HDE_SRC}"
    )

    target_include_directories(minhook SYSTEM PUBLIC
        "${minhook_SOURCE_DIR}/include"
    )
    target_include_directories(minhook PRIVATE
        "${minhook_SOURCE_DIR}/src"
        "${minhook_SOURCE_DIR}/src/hde"
    )
endif()

set_property(TARGET minhook PROPERTY
    MSVC_RUNTIME_LIBRARY "MultiThreaded$<$<CONFIG:Debug>:Debug>"
)

# ---------------------------------------------------------------------------
# ef-overlay DLL
# ---------------------------------------------------------------------------
add_library(ef-overlay SHARED
    src/dllmain.cpp
    src/il2cpp/il2cpp_api.cpp
    src/features/unity_runtime.cpp
    src/hooks/dx11_hook.cpp
    src/ui/menu.cpp
)

set_target_properties(ef-overlay PROPERTIES
    OUTPUT_NAME "ef-overlay"
    PREFIX ""
    RUNTIME_OUTPUT_DIRECTORY "${CMAKE_BINARY_DIR}"
    RUNTIME_OUTPUT_DIRECTORY_RELEASE "${CMAKE_BINARY_DIR}"
    RUNTIME_OUTPUT_DIRECTORY_DEBUG "${CMAKE_BINARY_DIR}"
    ARCHIVE_OUTPUT_DIRECTORY "${CMAKE_BINARY_DIR}/lib"
    LIBRARY_OUTPUT_DIRECTORY "${CMAKE_BINARY_DIR}"
    MSVC_RUNTIME_LIBRARY "MultiThreaded$<$<CONFIG:Debug>:Debug>"
)

target_include_directories(ef-overlay PRIVATE
    "${CMAKE_CURRENT_SOURCE_DIR}/src"
)

target_compile_definitions(ef-overlay PRIVATE
    _CRT_SECURE_NO_WARNINGS
    NOMINMAX
    WIN32_LEAN_AND_MEAN
    UNICODE
    _UNICODE
)

if(MSVC)
    target_compile_options(ef-overlay PRIVATE
        /W4
        /utf-8
        /permissive-
    )
endif()

target_link_libraries(ef-overlay PRIVATE
    imgui_dx11
    minhook
    d3d11
    dxgi
    user32
    gdi32
)
