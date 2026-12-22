// Loaded into explorer.exe by hype.tool. Shows a globe in place of the taskbar's network icon.
//
// XAML diagnostics are used only to find the network/volume/battery button, then detached.
// After that the icon is followed with ordinary XAML events. The DLL stays loaded in Explorer,
// idle while the toggle is off, and is controlled through named events.

#include <windows.h>
#undef GetCurrentTime
#include <delayimp.h>
#include <ocidl.h>
#include <xamlom.h>

#include <mutex>
#include <vector>

#include <winrt/Windows.Foundation.h>
#include <winrt/Windows.UI.Core.h>
#include <winrt/Windows.UI.Xaml.h>
#include <winrt/Windows.UI.Xaml.Controls.h>
#include <winrt/Windows.UI.Xaml.Media.h>

using namespace winrt::Windows::UI::Core;
using namespace winrt::Windows::UI::Xaml;
using namespace winrt::Windows::UI::Xaml::Controls;
using namespace winrt::Windows::UI::Xaml::Media;

// {6E0A3C52-8D0B-4B57-9F43-2B6C1D7A5E10}; also in GlobeIconManager.cs
static constexpr GUID ClsidGlobe = {0x6e0a3c52, 0x8d0b, 0x4b57, {0x9f, 0x43, 0x2b, 0x6c, 0x1d, 0x7a, 0x5e, 0x10}};
static constexpr wchar_t Globe[] = L"\uE774";

static HANDLE g_active;  // set while the globe is showing
static HANDLE g_found;

// ---- Icon handling; everything here runs on the taskbar's UI thread ----

struct Icon {
    winrt::weak_ref<FrameworkElement> button;
    winrt::weak_ref<TextBlock> text;
    winrt::hstring original;
    CoreDispatcher dispatcher{nullptr};
    bool hooked = false;
    bool enabled = false;
    bool writing = false;
};

static std::mutex g_lock;
static std::vector<std::shared_ptr<Icon>> g_icons;

template <typename Match>
static FrameworkElement Find(DependencyObject const& root, Match const& match) {
    const int count = VisualTreeHelper::GetChildrenCount(root);
    for (int i = 0; i < count; i++) {
        auto child = VisualTreeHelper::GetChild(root, i);
        auto element = child.try_as<FrameworkElement>();
        if (element && match(element))
            return element;
        if (auto found = Find(child, match))
            return found;
    }
    return nullptr;
}

// The network icon is the first one in the button; volume and battery follow it.
static TextBlock FindNetworkText(FrameworkElement const& button) {
    auto panel = Find(button, [](auto const& e) { return !!e.template try_as<StackPanel>(); });
    if (!panel || VisualTreeHelper::GetChildrenCount(panel) == 0)
        return nullptr;

    auto base = Find(VisualTreeHelper::GetChild(panel, 0), [](auto const& e) { return e.Name() == L"Base"; });
    if (!base)
        return nullptr;

    auto text = Find(base, [](auto const& e) { return e.Name() == L"InnerTextBlock"; });
    return text ? text.try_as<TextBlock>() : nullptr;
}

static void Write(Icon& icon, TextBlock const& text, winrt::hstring const& value) {
    icon.writing = true;
    text.Text(value);
    icon.writing = false;
}

static void Refresh(std::shared_ptr<Icon> const& icon) {
    auto button = icon->button.get();
    if (!button)
        return;

    auto text = FindNetworkText(button);
    if (!text)
        return;

    if (text != icon->text.get()) {
        icon->text = text;
        icon->original = text.Text();
        std::weak_ptr<Icon> weak = icon;

        // Windows rewrites the text when the connection changes; remember it and keep the globe.
        text.RegisterPropertyChangedCallback(TextBlock::TextProperty(), [weak](DependencyObject const& sender, auto&&) {
            try {
                auto icon = weak.lock();
                auto text = sender.try_as<TextBlock>();
                if (!icon || !text || icon->writing || text != icon->text.get())
                    return;
                icon->original = text.Text();
                if (icon->enabled)
                    Write(*icon, text, Globe);
            } catch (...) {
            }
        });
    }

    if (icon->enabled && text.Text() != Globe) {
        Write(*icon, text, Globe);
        SetEvent(g_active);
    }
}

static void SetEnabled(std::shared_ptr<Icon> const& icon, bool enabled) {
    auto button = icon->button.get();
    if (!button)
        return;

    if (!icon->hooked) {
        icon->hooked = true;
        std::weak_ptr<Icon> weak = icon;
        // The icon element can be recreated, for example after a scaling change.
        button.LayoutUpdated([weak](auto&&, auto&&) {
            try {
                if (auto icon = weak.lock(); icon && icon->enabled)
                    Refresh(icon);
            } catch (...) {
            }
        });
    }

    icon->enabled = enabled;
    if (enabled) {
        Refresh(icon);
    } else if (auto text = icon->text.get()) {
        Write(*icon, text, icon->original);
    }
}

static void SetAll(bool enabled) {
    std::vector<std::shared_ptr<Icon>> icons;
    {
        std::lock_guard guard(g_lock);
        icons = g_icons;
    }

    for (auto const& icon : icons) {
        try {
            icon->dispatcher.RunAsync(CoreDispatcherPriority::Normal, [icon, enabled] {
                try {
                    SetEnabled(icon, enabled);
                } catch (...) {
                }
                if (!enabled)
                    ResetEvent(g_active);
            });
        } catch (...) {
        }
    }
}

// ---- Finding the button ----

struct Watcher : winrt::implements<Watcher, IVisualTreeServiceCallback2, winrt::non_agile> {
    winrt::com_ptr<IXamlDiagnostics> diagnostics;

    explicit Watcher(winrt::com_ptr<IXamlDiagnostics> const& value) : diagnostics(value) {}

    HRESULT STDMETHODCALLTYPE OnVisualTreeChange(ParentChildRelation, VisualElement element, VisualMutationType type) noexcept override {
        try {
            if (type != Add || !element.Name || wcscmp(element.Name, L"ControlCenterButton") != 0)
                return S_OK;

            winrt::Windows::Foundation::IInspectable object;
            winrt::check_hresult(diagnostics->GetIInspectableFromHandle(
                element.Handle, reinterpret_cast<::IInspectable**>(winrt::put_abi(object))));
            if (auto button = object.try_as<FrameworkElement>()) {
                auto icon = std::make_shared<Icon>();
                icon->button = button;
                icon->dispatcher = button.Dispatcher();
                std::lock_guard guard(g_lock);
                g_icons.push_back(icon);
                SetEvent(g_found);
            }
        } catch (...) {
        }
        return S_OK;
    }

    HRESULT STDMETHODCALLTYPE OnElementStateChanged(InstanceHandle, VisualElementState, LPCWSTR) noexcept override {
        return S_OK;
    }
};

// ---- Keeping composition diagnostics off ----
//
// While attached, XAML diagnostics also track composition visuals, without locking, which can
// corrupt Explorer's heap. XAML skips that when HKLM\Software\Microsoft\XAML\Debug has
// DisableCompositionDiag=1. It is read once, on the attaching thread, so that read is answered
// here rather than by changing the machine-wide registry.

static thread_local bool t_attaching;
static decltype(&RegOpenKeyExW) g_open = RegOpenKeyExW;
static decltype(&RegQueryValueExW) g_query = RegQueryValueExW;

static LSTATUS WINAPI OpenHook(HKEY key, LPCWSTR path, DWORD options, REGSAM access, PHKEY result) {
    auto status = g_open(key, path, options, access, result);
    if (status != ERROR_SUCCESS && t_attaching && key == HKEY_LOCAL_MACHINE && path &&
        _wcsicmp(path, L"Software\\Microsoft\\XAML\\Debug") == 0)
        return g_open(key, L"Software\\Microsoft", options, access, result);
    return status;
}

static LSTATUS WINAPI QueryHook(HKEY key, LPCWSTR name, LPDWORD reserved, LPDWORD type, LPBYTE data, LPDWORD size) {
    if (!t_attaching || !name || _wcsicmp(name, L"DisableCompositionDiag") != 0)
        return g_query(key, name, reserved, type, data, size);

    if (type)
        *type = REG_DWORD;
    const bool fits = size && *size >= sizeof(DWORD);
    if (size)
        *size = sizeof(DWORD);
    if (data) {
        if (!fits)
            return ERROR_MORE_DATA;
        *reinterpret_cast<DWORD*>(data) = 1;
    }
    return ERROR_SUCCESS;
}

static int PatchThunks(BYTE* base, DWORD names, DWORD addresses, const char* name, void* value) {
    int patched = 0;
    auto n = reinterpret_cast<IMAGE_THUNK_DATA*>(base + names);
    auto a = reinterpret_cast<IMAGE_THUNK_DATA*>(base + addresses);
    for (; n->u1.AddressOfData; n++, a++) {
        if (IMAGE_SNAP_BY_ORDINAL(n->u1.Ordinal))
            continue;
        auto import = reinterpret_cast<IMAGE_IMPORT_BY_NAME*>(base + n->u1.AddressOfData);
        if (strcmp(import->Name, name) != 0)
            continue;
        DWORD protect;
        if (VirtualProtect(&a->u1.Function, sizeof(void*), PAGE_READWRITE, &protect)) {
            InterlockedExchangePointer(reinterpret_cast<void**>(&a->u1.Function), value);
            VirtualProtect(&a->u1.Function, sizeof(void*), protect, &protect);
            patched++;
        }
    }
    return patched;
}

static int PatchImport(HMODULE module, const char* name, void* value) {
    auto base = reinterpret_cast<BYTE*>(module);
    auto nt = reinterpret_cast<IMAGE_NT_HEADERS*>(base + reinterpret_cast<IMAGE_DOS_HEADER*>(base)->e_lfanew);
    int patched = 0;

    auto const& imports = nt->OptionalHeader.DataDirectory[IMAGE_DIRECTORY_ENTRY_IMPORT];
    if (imports.VirtualAddress)
        for (auto d = reinterpret_cast<IMAGE_IMPORT_DESCRIPTOR*>(base + imports.VirtualAddress); d->Name; d++)
            if (d->OriginalFirstThunk)
                patched += PatchThunks(base, d->OriginalFirstThunk, d->FirstThunk, name, value);

    auto const& delayed = nt->OptionalHeader.DataDirectory[IMAGE_DIRECTORY_ENTRY_DELAY_IMPORT];
    if (delayed.VirtualAddress)
        for (auto d = reinterpret_cast<IMAGE_DELAYLOAD_DESCRIPTOR*>(base + delayed.VirtualAddress); d->DllNameRVA; d++)
            patched += PatchThunks(base, d->ImportNameTableRVA, d->ImportAddressTableRVA, name, value);

    return patched;
}

static bool Attach(IVisualTreeService3* service, Watcher* watcher) {
    auto xaml = GetModuleHandleW(L"Windows.UI.Xaml.dll");
    if (!xaml)
        return false;

    // Don't attach at all unless the workaround is in place.
    const bool safe = PatchImport(xaml, "RegOpenKeyExW", OpenHook) > 0 &&
                      PatchImport(xaml, "RegQueryValueExW", QueryHook) > 0;
    HRESULT hr = E_FAIL;
    if (safe) {
        t_attaching = true;
        hr = service->AdviseVisualTreeChange(watcher);
        t_attaching = false;
    }
    PatchImport(xaml, "RegOpenKeyExW", g_open);
    PatchImport(xaml, "RegQueryValueExW", g_query);
    return SUCCEEDED(hr);
}

static DWORD WINAPI Run(void* parameter) {
    winrt::com_ptr<IXamlDiagnostics> diagnostics;
    diagnostics.attach(static_cast<IXamlDiagnostics*>(parameter));

    try {
        winrt::init_apartment();
        g_found = CreateEventW(nullptr, TRUE, FALSE, nullptr);

        bool found = false;
        {
            auto service = diagnostics.as<IVisualTreeService3>();
            auto watcher = winrt::make_self<Watcher>(diagnostics);
            if (Attach(service.get(), watcher.get())) {
                found = WaitForSingleObject(g_found, 5000) == WAIT_OBJECT_0;
                service->UnadviseVisualTreeChange(watcher.get());
            }
        }
        diagnostics = nullptr;
        if (!found)
            return 1;

        g_active = CreateEventW(nullptr, TRUE, FALSE, L"Local\\hype.tool.GlobeIcon.Active");
        HANDLE events[] = {
            CreateEventW(nullptr, FALSE, FALSE, L"Local\\hype.tool.GlobeIcon.On"),
            CreateEventW(nullptr, FALSE, FALSE, L"Local\\hype.tool.GlobeIcon.Off"),
        };
        if (!g_active || !events[0] || !events[1])
            return 1;

        SetAll(true);
        for (;;) {
            const DWORD signaled = WaitForMultipleObjects(2, events, FALSE, INFINITE);
            if (signaled > WAIT_OBJECT_0 + 1)
                return 1;
            SetAll(signaled == WAIT_OBJECT_0);
        }
    } catch (...) {
        return 1;
    }
}

// ---- COM entry points used by XAML diagnostics ----

struct Tap : winrt::implements<Tap, IObjectWithSite, winrt::non_agile> {
    winrt::com_ptr<IUnknown> site;

    HRESULT STDMETHODCALLTYPE SetSite(IUnknown* value) noexcept override {
        site.copy_from(value);
        if (!value)
            return S_OK;

        IXamlDiagnostics* diagnostics = nullptr;
        HRESULT hr = value->QueryInterface(&diagnostics);
        if (FAILED(hr))
            return hr;

        // Attaching from this thread can deadlock with the UI thread.
        if (HANDLE thread = CreateThread(nullptr, 0, Run, diagnostics, 0, nullptr))
            CloseHandle(thread);
        else
            diagnostics->Release();
        return S_OK;
    }

    HRESULT STDMETHODCALLTYPE GetSite(REFIID riid, void** result) noexcept override {
        *result = nullptr;
        return site ? site->QueryInterface(riid, result) : E_FAIL;
    }
};

struct Factory : winrt::implements<Factory, IClassFactory, winrt::non_agile> {
    HRESULT STDMETHODCALLTYPE CreateInstance(IUnknown* outer, REFIID riid, void** result) noexcept override {
        *result = nullptr;
        if (outer)
            return CLASS_E_NOAGGREGATION;
        try {
            return winrt::make<Tap>()->QueryInterface(riid, result);
        } catch (...) {
            return winrt::to_hresult();
        }
    }

    HRESULT STDMETHODCALLTYPE LockServer(BOOL) noexcept override { return S_OK; }
};

STDAPI DllGetClassObject(REFCLSID clsid, REFIID riid, void** result) {
    *result = nullptr;
    if (clsid != ClsidGlobe)
        return CLASS_E_CLASSNOTAVAILABLE;
    try {
        return winrt::make<Factory>()->QueryInterface(riid, result);
    } catch (...) {
        return winrt::to_hresult();
    }
}

// Event handlers in Explorer point into this DLL, so it must never be unloaded.
STDAPI DllCanUnloadNow() { return S_FALSE; }

BOOL WINAPI DllMain(HINSTANCE instance, DWORD reason, void*) {
    if (reason == DLL_PROCESS_ATTACH)
        DisableThreadLibraryCalls(instance);
    return TRUE;
}
