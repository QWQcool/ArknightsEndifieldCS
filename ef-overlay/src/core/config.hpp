#pragma once

#ifndef WIN32_LEAN_AND_MEAN
#define WIN32_LEAN_AND_MEAN
#endif
#ifndef NOMINMAX
#define NOMINMAX
#endif
#include <Windows.h>

#include <algorithm>
#include <atomic>
#include <cctype>
#include <fstream>
#include <mutex>
#include <string>
#include <string_view>
#include <vector>

namespace ef::core {

// ---------------------------------------------------------------------------
// Global clean-unload signal shared across WndProc, ImGui UI, and WorkerThread
// ---------------------------------------------------------------------------
inline std::atomic<bool>& UnloadSignal() {
    static std::atomic<bool> flag{false};
    return flag;
}

inline void RequestUnload() {
    UnloadSignal().store(true, std::memory_order_release);
}

inline bool IsUnloadRequested() {
    return UnloadSignal().load(std::memory_order_acquire);
}

// ---------------------------------------------------------------------------
// UTF-8 <-> UTF-16 helpers for Windows paths and ImGui display
// ---------------------------------------------------------------------------
inline std::string WideToUtf8(std::wstring_view wide) {
    if (wide.empty()) {
        return {};
    }
    const int needed = WideCharToMultiByte(
        CP_UTF8, 0, wide.data(), static_cast<int>(wide.size()), nullptr, 0, nullptr, nullptr);
    if (needed <= 0) {
        return {};
    }
    std::string out(static_cast<size_t>(needed), '\0');
    WideCharToMultiByte(
        CP_UTF8, 0, wide.data(), static_cast<int>(wide.size()), out.data(), needed, nullptr, nullptr);
    return out;
}

inline std::wstring Utf8ToWide(std::string_view utf8) {
    if (utf8.empty()) {
        return {};
    }
    const int needed = MultiByteToWideChar(
        CP_UTF8, 0, utf8.data(), static_cast<int>(utf8.size()), nullptr, 0);
    if (needed <= 0) {
        return {};
    }
    std::wstring out(static_cast<size_t>(needed), L'\0');
    MultiByteToWideChar(
        CP_UTF8, 0, utf8.data(), static_cast<int>(utf8.size()), out.data(), needed);
    return out;
}

inline std::string TrimAscii(std::string_view s) {
    size_t start = 0;
    while (start < s.size() && std::isspace(static_cast<unsigned char>(s[start]))) {
        ++start;
    }
    size_t end = s.size();
    while (end > start && std::isspace(static_cast<unsigned char>(s[end - 1]))) {
        --end;
    }
    return std::string(s.substr(start, end - start));
}

inline std::wstring NormalizePathForCompare(const std::wstring& raw) {
    if (raw.empty()) {
        return {};
    }

    // Resolve full path when possible so relative segments normalize cleanly.
    std::wstring path = raw;
    DWORD fullLen = GetFullPathNameW(raw.c_str(), 0, nullptr, nullptr);
    if (fullLen > 0) {
        std::wstring fullBuf(fullLen, L'\0');
        DWORD written = GetFullPathNameW(raw.c_str(), fullLen, fullBuf.data(), nullptr);
        if (written > 0 && written < fullLen) {
            fullBuf.resize(written);
            path = std::move(fullBuf);
        }
    }

    // Unify slashes to backslash and collapse duplicate separators (preserving UNC prefix).
    std::wstring normalized;
    normalized.reserve(path.size());
    const bool isUnc = path.size() >= 2 &&
                       (path[0] == L'\\' || path[0] == L'/') &&
                       (path[1] == L'\\' || path[1] == L'/');
    size_t idx = 0;
    if (isUnc) {
        normalized += L"\\\\";
        idx = 2;
        while (idx < path.size() && (path[idx] == L'\\' || path[idx] == L'/')) {
            ++idx;
        }
    }

    bool prevSlash = false;
    for (; idx < path.size(); ++idx) {
        wchar_t ch = path[idx];
        if (ch == L'/' || ch == L'\\') {
            if (!prevSlash) {
                normalized.push_back(L'\\');
                prevSlash = true;
            }
        } else {
            normalized.push_back(ch);
            prevSlash = false;
        }
    }

    // Strip trailing backslashes (except bare drive root like "D:\").
    while (normalized.size() > 1 && normalized.back() == L'\\') {
        if (normalized.size() == 3 && normalized[1] == L':') {
            break;
        }
        normalized.pop_back();
    }

    // Case-insensitive comparison via Win32 Unicode lowercasing.
    if (!normalized.empty()) {
        CharLowerBuffW(normalized.data(), static_cast<DWORD>(normalized.size()));
    }
    return normalized;
}

inline std::wstring GetCurrentExeDir() {
    std::wstring buf(MAX_PATH, L'\0');
    for (;;) {
        DWORD len = GetModuleFileNameW(nullptr, buf.data(), static_cast<DWORD>(buf.size()));
        if (len == 0) {
            return {};
        }
        if (len < buf.size() - 1) {
            buf.resize(len);
            break;
        }
        buf.resize(buf.size() * 2);
    }

    const size_t slashPos = buf.find_last_of(L"\\/");
    if (slashPos == std::wstring::npos) {
        return {};
    }
    return buf.substr(0, slashPos);
}

inline bool ContainsBlockedLauncherPath(const std::wstring& dir) {
    const std::wstring norm = NormalizePathForCompare(dir);
    return norm.find(L"hypergryph launcher") != std::wstring::npos;
}

struct ConfigResult {
    bool authorized = false;
    std::wstring exeDir;
    std::wstring matchedRule;
    std::wstring configPath;
    std::wstring customDllPath;
    std::vector<std::wstring> allowedDirs;
    std::string reason;
};

inline ConfigResult LoadAndVerifyConfig() {
    ConfigResult result{};
    result.exeDir = GetCurrentExeDir();
    if (result.exeDir.empty()) {
        result.reason = "Failed to query current executable directory via GetModuleFileNameW.";
        return result;
    }

    if (ContainsBlockedLauncherPath(result.exeDir)) {
        result.reason = "Refusing to run inside official Hypergryph Launcher directory.";
        return result;
    }

    result.configPath = result.exeDir;
    if (!result.configPath.empty() && result.configPath.back() != L'\\' && result.configPath.back() != L'/') {
        result.configPath.push_back(L'\\');
    }
    result.configPath += L"ef-overlay.txt";

    // Open using wide path (MSVC std::ifstream accepts const wchar_t*).
    std::ifstream file(result.configPath, std::ios::binary);
    if (!file.is_open()) {
        result.reason = "ef-overlay.txt not found next to executable: " + WideToUtf8(result.configPath);
        return result;
    }

    std::string content(
        (std::istreambuf_iterator<char>(file)),
        std::istreambuf_iterator<char>());

    // Strip UTF-8 BOM (EF BB BF) if present.
    if (content.size() >= 3 &&
        static_cast<unsigned char>(content[0]) == 0xEF &&
        static_cast<unsigned char>(content[1]) == 0xBB &&
        static_cast<unsigned char>(content[2]) == 0xBF) {
        content.erase(0, 3);
    }

    const std::wstring normExeDir = NormalizePathForCompare(result.exeDir);

    size_t pos = 0;
    while (pos <= content.size()) {
        size_t nextNl = content.find('\n', pos);
        std::string rawLine = (nextNl == std::string::npos)
                                  ? content.substr(pos)
                                  : content.substr(pos, nextNl - pos);
        if (!rawLine.empty() && rawLine.back() == '\r') {
            rawLine.pop_back();
        }

        std::string line = TrimAscii(rawLine);
        if (!line.empty() && line[0] != '#' && line[0] != ';') {
            // Check optional "dll=<path>" directive (case-insensitive key).
            bool isDllDirective = false;
            if (line.size() >= 4) {
                char k0 = static_cast<char>(std::tolower(static_cast<unsigned char>(line[0])));
                char k1 = static_cast<char>(std::tolower(static_cast<unsigned char>(line[1])));
                char k2 = static_cast<char>(std::tolower(static_cast<unsigned char>(line[2])));
                if (k0 == 'd' && k1 == 'l' && k2 == 'l') {
                    std::string rest = TrimAscii(std::string_view(line).substr(3));
                    if (!rest.empty() && rest[0] == '=') {
                        isDllDirective = true;
                        std::string val = TrimAscii(std::string_view(rest).substr(1));
                        if (val.size() >= 2 && val.front() == '"' && val.back() == '"') {
                            val = val.substr(1, val.size() - 2);
                        }
                        result.customDllPath = Utf8ToWide(val);
                    }
                }
            }

            if (!isDllDirective) {
                if (line.size() >= 2 && line.front() == '"' && line.back() == '"') {
                    line = line.substr(1, line.size() - 2);
                }
                std::wstring ruleWide = Utf8ToWide(line);
                if (!ruleWide.empty()) {
                    result.allowedDirs.push_back(ruleWide);
                    if (!result.authorized &&
                        !ContainsBlockedLauncherPath(ruleWide) &&
                        NormalizePathForCompare(ruleWide) == normExeDir) {
                        result.authorized = true;
                        result.matchedRule = ruleWide;
                    }
                }
            }
        }

        if (nextNl == std::string::npos) {
            break;
        }
        pos = nextNl + 1;
    }

    if (result.authorized) {
        result.reason = "Authorized via matching allowlist entry in ef-overlay.txt.";
    } else if (result.allowedDirs.empty()) {
        result.reason = "ef-overlay.txt contains no allowed client directory entries.";
    } else {
        result.reason = "Current executable directory (" + WideToUtf8(result.exeDir) +
                        ") did not match any entry in ef-overlay.txt.";
    }

    return result;
}

class ActiveConfigStore {
public:
    static ActiveConfigStore& Instance() {
        static ActiveConfigStore store;
        return store;
    }

    void Set(const ConfigResult& cfg) {
        std::lock_guard<std::mutex> lock(mutex_);
        config_ = cfg;
    }

    ConfigResult Get() const {
        std::lock_guard<std::mutex> lock(mutex_);
        return config_;
    }

private:
    mutable std::mutex mutex_;
    ConfigResult config_{};
};

} // namespace ef::core
