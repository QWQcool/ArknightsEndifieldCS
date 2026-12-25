#pragma once

#ifndef WIN32_LEAN_AND_MEAN
#define WIN32_LEAN_AND_MEAN
#endif
#ifndef NOMINMAX
#define NOMINMAX
#endif
#include <Windows.h>

#include <cstdint>

namespace ef::il2cpp {

// Opaque IL2CPP runtime types
struct Il2CppDomain;
struct Il2CppThread;
struct Il2CppAssembly;
struct Il2CppImage;
struct Il2CppClass;
struct Il2CppObject;

// Unity 2021.3 IL2CPP MethodInfo layout: methodPointer is always at offset 0
// (verified verbatim against client/src/Il2cpp.zig).
struct MethodInfo {
    void* methodPointer;
};

// Dynamic C export table resolved from GameAssembly.dll
struct ApiTable {
    using DomainGetFn = Il2CppDomain*(__cdecl*)();
    using ThreadAttachFn = Il2CppThread*(__cdecl*)(Il2CppDomain* domain);
    using ThreadDetachFn = void(__cdecl*)(Il2CppThread* thread);
    using DomainAssemblyOpenFn = const Il2CppAssembly*(__cdecl*)(const Il2CppDomain* domain, const char* name);
    using AssemblyGetImageFn = const Il2CppImage*(__cdecl*)(const Il2CppAssembly* assembly);
    using ClassFromNameFn = Il2CppClass*(__cdecl*)(const Il2CppImage* image, const char* namespaze, const char* name);
    using ClassGetMethodFromNameFn = const MethodInfo*(__cdecl*)(Il2CppClass* klass, const char* name, int argsCount);
    using ClassGetParentFn = Il2CppClass*(__cdecl*)(Il2CppClass* klass);
    using RuntimeInvokeFn = Il2CppObject*(__cdecl*)(const MethodInfo* method, void* obj, void** params, Il2CppObject** exc);
    using ObjectUnboxFn = void*(__cdecl*)(Il2CppObject* obj);

    DomainGetFn domain_get = nullptr;
    ThreadAttachFn thread_attach = nullptr;
    ThreadDetachFn thread_detach = nullptr;
    DomainAssemblyOpenFn domain_assembly_open = nullptr;
    AssemblyGetImageFn assembly_get_image = nullptr;
    ClassFromNameFn class_from_name = nullptr;
    ClassGetMethodFromNameFn class_get_method_from_name = nullptr;
    ClassGetParentFn class_get_parent = nullptr;
    RuntimeInvokeFn runtime_invoke = nullptr;
    ObjectUnboxFn object_unbox = nullptr;
};

// Resolve all required il2cpp_* exports from GameAssembly.dll.
// Returns true if every required export was resolved.
bool Init(HMODULE gameAssembly);
void Shutdown();
bool IsReady();

const ApiTable& Api();
Il2CppDomain* GetDomain();

// RAII guard to attach a non-Unity thread (e.g. worker thread) to the IL2CPP domain
// for metadata lookup / invocation, and cleanly detach on scope exit.
class ScopedThreadAttach {
public:
    ScopedThreadAttach();
    ~ScopedThreadAttach();

    ScopedThreadAttach(const ScopedThreadAttach&) = delete;
    ScopedThreadAttach& operator=(const ScopedThreadAttach&) = delete;

    bool IsAttached() const { return thread_ != nullptr; }

private:
    Il2CppThread* thread_ = nullptr;
};

// Look up an IL2CPP method by assembly, namespace, class name, method name, and parameter count.
// Walks parent classes via il2cpp_class_get_parent if not declared directly on the target class.
// Never panics; logs every resolution attempt and result.
const MethodInfo* FindMethod(
    const char* assemblyName,
    const char* namespaceName,
    const char* className,
    const char* methodName,
    int paramCount);

// Convenience wrappers around il2cpp_runtime_invoke / il2cpp_object_unbox.
Il2CppObject* RuntimeInvoke(
    const MethodInfo* method,
    void* instance,
    void** params,
    Il2CppObject** outException = nullptr);

void* ObjectUnbox(Il2CppObject* obj);

} // namespace ef::il2cpp
