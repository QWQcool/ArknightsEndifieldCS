#pragma once

#ifndef WIN32_LEAN_AND_MEAN
#define WIN32_LEAN_AND_MEAN
#endif
#ifndef NOMINMAX
#define NOMINMAX
#endif
#include <Windows.h>

#include <chrono>
#include <cstdarg>
#include <cstdio>
#include <ctime>
#include <deque>
#include <mutex>
#include <string>
#include <vector>

namespace ef::core {

enum class LogLevel {
    Info,
    Warn,
    Error,
};

struct LogEntry {
    LogLevel level = LogLevel::Info;
    std::string text;
};

class Logger {
public:
    static constexpr size_t kMaxRingEntries = 128;

    static Logger& Instance() {
        static Logger instance;
        return instance;
    }

    void Init(const std::wstring& exeDir, bool enableFileLog = true) {
        std::lock_guard<std::mutex> lock(mutex_);
        fileLoggingEnabled_ = enableFileLog;
        if (enableFileLog && !exeDir.empty()) {
            logFilePath_ = exeDir;
            if (!logFilePath_.empty() && logFilePath_.back() != L'\\' && logFilePath_.back() != L'/') {
                logFilePath_.push_back(L'\\');
            }
            logFilePath_ += L"ef-overlay.log";
        } else {
            logFilePath_.clear();
        }
    }

    void Log(LogLevel level, const char* tag, const char* fmt, ...) {
        char messageBuf[1024]{};
        va_list args;
        va_start(args, fmt);
        std::vsnprintf(messageBuf, sizeof(messageBuf), fmt, args);
        va_end(args);

        const auto now = std::chrono::system_clock::now();
        const auto ms = std::chrono::duration_cast<std::chrono::milliseconds>(
                            now.time_since_epoch()) %
                        1000;
        const std::time_t tt = std::chrono::system_clock::to_time_t(now);
        std::tm localTm{};
        localtime_s(&localTm, &tt);

        const char* levelStr = "INFO";
        switch (level) {
            case LogLevel::Info:  levelStr = "INFO"; break;
            case LogLevel::Warn:  levelStr = "WARN"; break;
            case LogLevel::Error: levelStr = "ERR "; break;
        }

        char lineBuf[1280]{};
        std::snprintf(
            lineBuf,
            sizeof(lineBuf),
            "[%02d:%02d:%02d.%03lld][%s][%s] %s",
            localTm.tm_hour,
            localTm.tm_min,
            localTm.tm_sec,
            static_cast<long long>(ms.count()),
            levelStr,
            tag ? tag : "core",
            messageBuf);

        std::string line(lineBuf);
        std::string debugLine = line + "\r\n";

        OutputDebugStringA(debugLine.c_str());

        std::lock_guard<std::mutex> lock(mutex_);
        if (ring_.size() >= kMaxRingEntries) {
            ring_.pop_front();
        }
        ring_.push_back(LogEntry{level, line});

        if (fileLoggingEnabled_ && !logFilePath_.empty()) {
            AppendToFileUnlocked(debugLine);
        }
    }

    std::vector<LogEntry> Snapshot() const {
        std::lock_guard<std::mutex> lock(mutex_);
        return std::vector<LogEntry>(ring_.begin(), ring_.end());
    }

    void ClearRing() {
        std::lock_guard<std::mutex> lock(mutex_);
        ring_.clear();
    }

    std::wstring GetLogFilePath() const {
        std::lock_guard<std::mutex> lock(mutex_);
        return logFilePath_;
    }

private:
    Logger() = default;

    void AppendToFileUnlocked(const std::string& bytes) const {
        HANDLE hFile = CreateFileW(
            logFilePath_.c_str(),
            FILE_APPEND_DATA,
            FILE_SHARE_READ | FILE_SHARE_WRITE,
            nullptr,
            OPEN_ALWAYS,
            FILE_ATTRIBUTE_NORMAL,
            nullptr);
        if (hFile == INVALID_HANDLE_VALUE) {
            return;
        }
        DWORD written = 0;
        WriteFile(hFile, bytes.data(), static_cast<DWORD>(bytes.size()), &written, nullptr);
        CloseHandle(hFile);
    }

    mutable std::mutex mutex_;
    std::deque<LogEntry> ring_;
    std::wstring logFilePath_;
    bool fileLoggingEnabled_ = false;
};

template <typename... Args>
inline void LogInfo(const char* tag, const char* fmt, Args... args) {
    Logger::Instance().Log(LogLevel::Info, tag, fmt, args...);
}

template <typename... Args>
inline void LogWarn(const char* tag, const char* fmt, Args... args) {
    Logger::Instance().Log(LogLevel::Warn, tag, fmt, args...);
}

template <typename... Args>
inline void LogError(const char* tag, const char* fmt, Args... args) {
    Logger::Instance().Log(LogLevel::Error, tag, fmt, args...);
}

} // namespace ef::core
