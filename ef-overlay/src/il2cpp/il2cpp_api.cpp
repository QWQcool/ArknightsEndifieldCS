#include "il2cpp/il2cpp_api.hpp"

#include "core/logger.hpp"

#include <atomic>
#include <string>

namespace ef::il2cpp {

namespace {

ApiTable g_api{};
std::atomic<bool> g_ready{false};

template <typename FnPtr>
bool ResolveExport(HMODULE mod, const char* symbolName, FnPtr& outFn) {
    FARPROC proc = GetProcAddress(mod, symbolName);
    if (!proc) {
        core::LogError("il2cpp", "Missing export in GameAssembly.dll: %s", symbolName);
        outFn = nullptr;
        return false;
    }
    outFn = reinterpret_cast<FnPtr>(proc);
    return true;
}

} // namespace

bool Init(HMODULE gameAssembly) {
    if (!gameAssembly) {
        core::LogError("il2cpp", "Init called with null GameAssembly module handle.");
        return false;
    }

    ApiTable resolved{};
    bool ok = true;
    ok &= ResolveExport(gameAssembly, "il2cpp_domain_get", resolved.domain_get);
    ok &= ResolveExport(gameAssembly, "il2cpp_thread_attach", resolved.thread_attach);
    ok &= ResolveExport(gameAssembly, "il2cpp_thread_detach", resolved.thread_detach);
    ok &= ResolveExport(gameAssembly, "il2cpp_domain_assembly_open", resolved.domain_assembly_open);
    ok &= ResolveExport(gameAssembly, "il2cpp_assembly_get_image", resolved.assembly_get_image);
    ok &= ResolveExport(gameAssembly, "il2cpp_class_from_name", resolved.class_from_name);
    ok &= ResolveExport(gameAssembly, "il2cpp_class_get_method_from_name", resolved.class_get_method_from_name);
    ok &= ResolveExport(gameAssembly, "il2cpp_class_get_parent", resolved.class_get_parent);
    ok &= ResolveExport(gameAssembly, "il2cpp_runtime_invoke", resolved.runtime_invoke);
    ok &= ResolveExport(gameAssembly, "il2cpp_object_unbox", resolved.object_unbox);

    if (!ok) {
        core::LogError("il2cpp", "One or more required il2cpp_* exports could not be resolved.");
        g_ready.store(false, std::memory_order_release);
        return false;
    }

    g_api = resolved;
    g_ready.store(true, std::memory_order_release);
    core::LogInfo(
        "il2cpp",
        "Resolved all 10 il2cpp_* exports from GameAssembly.dll (base=0x%p).",
        static_cast<void*>(gameAssembly));
    return true;
}

void Shutdown() {
    g_ready.store(false, std::memory_order_release);
    g_api = {};
}

bool IsReady() {
    return g_ready.load(std::memory_order_acquire);
}

const ApiTable& Api() {
    return g_api;
}

Il2CppDomain* GetDomain() {
    if (!IsReady() || !g_api.domain_get) {
        return nullptr;
    }
    return g_api.domain_get();
}

ScopedThreadAttach::ScopedThreadAttach() {
    if (!IsReady() || !g_api.thread_attach) {
        return;
    }
    Il2CppDomain* domain = GetDomain();
    if (!domain) {
        return;
    }
    thread_ = g_api.thread_attach(domain);
}

ScopedThreadAttach::~ScopedThreadAttach() {
    if (thread_ && IsReady() && g_api.thread_detach) {
        g_api.thread_detach(thread_);
        thread_ = nullptr;
    }
}

const MethodInfo* FindMethod(
    const char* assemblyName,
    const char* namespaceName,
    const char* className,
    const char* methodName,
    int paramCount) {
    if (!IsReady()) {
        core::LogWarn("il2cpp", "FindMethod skipped: IL2CPP API not initialized.");
        return nullptr;
    }
    if (!assemblyName || !className || !methodName) {
        core::LogWarn("il2cpp", "FindMethod skipped: null identifier argument.");
        return nullptr;
    }

    const char* ns = namespaceName ? namespaceName : "";
    Il2CppDomain* domain = GetDomain();
    if (!domain) {
        core::LogWarn(
            "il2cpp",
            "FindMethod [%s] %s.%s::%s(%d) failed: il2cpp_domain_get() returned null.",
            assemblyName, ns, className, methodName, paramCount);
        return nullptr;
    }

    const Il2CppAssembly* assembly = g_api.domain_assembly_open(domain, assemblyName);
    if (!assembly) {
        // Fallback: try without ".dll" suffix if the caller supplied one.
        std::string alt(assemblyName);
        constexpr const char* kDllExt = ".dll";
        if (alt.size() > 4 && alt.compare(alt.size() - 4, 4, kDllExt) == 0) {
            alt.resize(alt.size() - 4);
            assembly = g_api.domain_assembly_open(domain, alt.c_str());
        }
    }
    if (!assembly) {
        core::LogWarn(
            "il2cpp",
            "MISS assembly [%s] while looking up %s.%s::%s(%d).",
            assemblyName, ns, className, methodName, paramCount);
        return nullptr;
    }

    const Il2CppImage* image = g_api.assembly_get_image(assembly);
    if (!image) {
        core::LogWarn(
            "il2cpp",
            "MISS image for assembly [%s] (%s.%s::%s(%d)).",
            assemblyName, ns, className, methodName, paramCount);
        return nullptr;
    }

    Il2CppClass* klass = g_api.class_from_name(image, ns, className);
    if (!klass) {
        core::LogWarn(
            "il2cpp",
            "MISS class [%s] %s.%s while looking up %s(%d).",
            assemblyName, ns, className, methodName, paramCount);
        return nullptr;
    }

    // Walk class hierarchy via il2cpp_class_get_parent if inherited.
    const MethodInfo* method = nullptr;
    Il2CppClass* cursor = klass;
    int depth = 0;
    while (cursor && depth < 16) {
        method = g_api.class_get_method_from_name(cursor, methodName, paramCount);
        if (method) {
            break;
        }
        cursor = g_api.class_get_parent(cursor);
        ++depth;
    }

    if (!method || !method->methodPointer) {
        core::LogWarn(
            "il2cpp",
            "MISS method [%s] %s.%s::%s(%d) (method=%p).",
            assemblyName, ns, className, methodName, paramCount,
            static_cast<const void*>(method));
        return nullptr;
    }

    core::LogInfo(
        "il2cpp",
        "OK [%s] %s.%s::%s(%d) -> info=%p ptr=%p",
        assemblyName, ns, className, methodName, paramCount,
        static_cast<const void*>(method),
        method->methodPointer);
    return method;
}

Il2CppObject* RuntimeInvoke(
    const MethodInfo* method,
    void* instance,
    void** params,
    Il2CppObject** outException) {
    if (!IsReady() || !g_api.runtime_invoke || !method) {
        return nullptr;
    }
    Il2CppObject* localExc = nullptr;
    Il2CppObject** excPtr = outException ? outException : &localExc;
    return g_api.runtime_invoke(method, instance, params, excPtr);
}

void* ObjectUnbox(Il2CppObject* obj) {
    if (!IsReady() || !g_api.object_unbox || !obj) {
        return nullptr;
    }
    return g_api.object_unbox(obj);
}

} // namespace ef::il2cpp
