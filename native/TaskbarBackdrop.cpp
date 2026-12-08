// Loaded through the XAML diagnostics API into the processes that draw the taskbar, the Start menu and
// the notification panel. It repaints only their backgrounds, as asked by DeskFences through a small
// file next to this one, and undoes it when DeskFences stops refreshing that file.

#include <windows.h>
#include <unknwn.h>
#include <ocidl.h>
#include <xamlom.h>
#include <d2d1_1.h>
#include <d2d1effects.h>

#include <winrt/Windows.Foundation.h>
#include <winrt/Windows.Foundation.Collections.h>
#include <winrt/Windows.Graphics.Effects.h>
#include <winrt/Windows.UI.h>
#include <winrt/Windows.UI.Composition.h>
#include <winrt/Windows.UI.Xaml.Controls.h>
#include <winrt/Windows.UI.Xaml.h>
#include <winrt/Windows.UI.Xaml.Hosting.h>
#include <winrt/Windows.UI.Xaml.Media.h>
#include <winrt/Windows.UI.Xaml.Shapes.h>

#include <windows.graphics.effects.h>
#include <windows.graphics.effects.interop.h>

#include <string>
#include <string_view>
#include <vector>

namespace wf = winrt::Windows::Foundation;
namespace wge = winrt::Windows::Graphics::Effects;
namespace wuc = winrt::Windows::UI::Composition;
namespace wux = winrt::Windows::UI::Xaml;
namespace wuxc = winrt::Windows::UI::Xaml::Controls;
namespace wuxm = winrt::Windows::UI::Xaml::Media;
namespace wuxs = winrt::Windows::UI::Xaml::Shapes;
namespace abiEffects = ABI::Windows::Graphics::Effects;

// {7C0B3C7A-5B0E-4C3E-9C55-2E0D5B6A9F41}, also known to DeskFences.
static constexpr CLSID CLSID_TaskbarBackdrop =
    {0x7c0b3c7a, 0x5b0e, 0x4c3e, {0x9c, 0x55, 0x2e, 0x0d, 0x5b, 0x6a, 0x9f, 0x41}};

extern "C" IMAGE_DOS_HEADER __ImageBase;

enum class Effect : DWORD { None = 0, Clear = 1, Tint = 2, Blur = 3 };

enum Surface : DWORD { Taskbar = 1, Start = 2, TrayOverflow = 4, Notifications = 8 };

// Layout shared with DeskFences (Services/TaskbarEffects.cs).
struct Request
{
    Effect effect;
    DWORD color;     // ARGB
    DWORD blur;      // standard deviation, in pixels
    DWORD surfaces;
    ULONGLONG tick;  // GetTickCount64 of the last refresh
    wchar_t component[64];

    bool Looks(const Request& o) const { return effect == o.effect && color == o.color && blur == o.blur; }
};

static Request ReadRequest()
{
    wchar_t module[MAX_PATH]{};
    GetModuleFileNameW(reinterpret_cast<HMODULE>(&__ImageBase), module, MAX_PATH);
    std::wstring path(module);
    auto slash = path.find_last_of(L'\\');
    std::wstring file = path.substr(slash + 1);
    path.resize(slash + 1);
    path += L"request.bin";

    Request request{};
    HANDLE handle = CreateFileW(path.c_str(), GENERIC_READ, FILE_SHARE_READ | FILE_SHARE_WRITE | FILE_SHARE_DELETE,
                                nullptr, OPEN_EXISTING, 0, nullptr);
    if (handle == INVALID_HANDLE_VALUE)
        return {};

    DWORD read = 0;
    bool complete = ReadFile(handle, &request, sizeof(request), &read, nullptr) && read == sizeof(request);
    CloseHandle(handle);

    // Another version of the component may be loaded too; only the one being asked acts.
    request.component[63] = 0;
    if (!complete || GetTickCount64() - request.tick > 4000 || _wcsicmp(request.component, file.c_str()) != 0)
        return {};

    return request;
}

static winrt::Windows::UI::Color ToColor(DWORD argb)
{
    return {BYTE(argb >> 24), BYTE(argb >> 16), BYTE(argb >> 8), BYTE(argb)};
}

// ---- Composition effect description ------------------------------------------------------------

struct D2DEffect : winrt::implements<D2DEffect, wge::IGraphicsEffect, wge::IGraphicsEffectSource,
                                     abiEffects::IGraphicsEffectD2D1Interop>
{
    D2DEffect(GUID id, std::vector<wf::IInspectable> properties, std::vector<wge::IGraphicsEffectSource> sources)
        : m_id(id), m_properties(std::move(properties)), m_sources(std::move(sources)) {}

    winrt::hstring Name() const { return m_name; }
    void Name(winrt::hstring const& value) { m_name = value; }

    HRESULT __stdcall GetEffectId(GUID* id) noexcept override
    {
        *id = m_id;
        return S_OK;
    }

    HRESULT __stdcall GetNamedPropertyMapping(LPCWSTR, UINT*, abiEffects::GRAPHICS_EFFECT_PROPERTY_MAPPING*)
        noexcept override
    {
        return E_NOTIMPL;
    }

    HRESULT __stdcall GetPropertyCount(UINT* count) noexcept override
    {
        *count = UINT(m_properties.size());
        return S_OK;
    }

    HRESULT __stdcall GetProperty(UINT index, ABI::Windows::Foundation::IPropertyValue** value) noexcept override
    {
        if (index >= m_properties.size())
            return E_BOUNDS;

        return reinterpret_cast<::IUnknown*>(winrt::get_abi(m_properties[index]))
            ->QueryInterface(__uuidof(*value), reinterpret_cast<void**>(value));
    }

    HRESULT __stdcall GetSource(UINT index, abiEffects::IGraphicsEffectSource** source) noexcept override
    {
        if (index >= m_sources.size())
            return E_BOUNDS;

        return reinterpret_cast<::IUnknown*>(winrt::get_abi(m_sources[index]))
            ->QueryInterface(__uuidof(*source), reinterpret_cast<void**>(source));
    }

    HRESULT __stdcall GetSourceCount(UINT* count) noexcept override
    {
        *count = UINT(m_sources.size());
        return S_OK;
    }

private:
    GUID m_id;
    std::vector<wf::IInspectable> m_properties;
    std::vector<wge::IGraphicsEffectSource> m_sources;
    winrt::hstring m_name;
};

// What is behind the taskbar, blurred, with a colour on top.
struct BlurBrush : wuxm::XamlCompositionBrushBaseT<BlurBrush>
{
    BlurBrush(wuc::Compositor compositor, float blur, winrt::Windows::UI::Color tint)
        : m_compositor(compositor), m_blur(blur), m_tint(tint) {}

    void OnConnected()
    {
        if (CompositionBrush())
            return;

        auto blur = winrt::make<D2DEffect>(
            CLSID_D2D1GaussianBlur,
            std::vector<wf::IInspectable>{
                wf::PropertyValue::CreateSingle(m_blur),
                wf::PropertyValue::CreateUInt32(D2D1_GAUSSIANBLUR_OPTIMIZATION_BALANCED),
                wf::PropertyValue::CreateUInt32(D2D1_BORDER_MODE_HARD)},
            std::vector<wge::IGraphicsEffectSource>{wuc::CompositionEffectSourceParameter(L"backdrop")});

        auto flood = winrt::make<D2DEffect>(
            CLSID_D2D1Flood,
            std::vector<wf::IInspectable>{wf::PropertyValue::CreateSingleArray(
                {m_tint.R / 255.f, m_tint.G / 255.f, m_tint.B / 255.f, m_tint.A / 255.f})},
            std::vector<wge::IGraphicsEffectSource>{});

        auto composite = winrt::make<D2DEffect>(
            CLSID_D2D1Composite,
            std::vector<wf::IInspectable>{wf::PropertyValue::CreateUInt32(D2D1_COMPOSITE_MODE_SOURCE_OVER)},
            std::vector<wge::IGraphicsEffectSource>{blur, flood});

        auto brush = m_compositor.CreateEffectFactory(composite).CreateBrush();
        brush.SetSourceParameter(L"backdrop", m_compositor.CreateBackdropBrush());
        CompositionBrush(brush);
    }

    void OnDisconnected()
    {
        if (auto brush = CompositionBrush())
        {
            brush.Close();
            CompositionBrush(nullptr);
        }
    }

private:
    wuc::Compositor m_compositor;
    float m_blur;
    winrt::Windows::UI::Color m_tint;
};

// ---- Background elements, one list per XAML thread ----------------------------------------------

struct Target
{
    winrt::weak_ref<wux::FrameworkElement> element;
    wux::DependencyProperty property{nullptr};  // null for elements that are just hidden
    Surface surface;
    bool painted = false;
    wf::IInspectable originalValue{nullptr};
    double originalOpacity = 1;
    wuxm::Brush brush{nullptr};
    Request applied{};
};

struct ThreadState
{
    std::vector<Target> targets;
    wux::DispatcherTimer timer{nullptr};
};

static ThreadState& State()
{
    // Never destroyed: XAML objects must not be released while a thread is shutting down.
    thread_local ThreadState* state = new ThreadState();
    return *state;
}

// The hover previews have a background with the same name, which is left alone.
static bool IsTaskbarBackground(wux::DependencyObject current)
{
    for (int depth = 0; depth < 4; depth++)
    {
        current = wuxm::VisualTreeHelper::GetParent(current);
        if (!current)
            return false;

        if (winrt::get_class_name(current) == L"Taskbar.TaskbarBackground")
        {
            auto element = current.try_as<wux::FrameworkElement>();
            return element && element.Name() != L"HoverFlyoutBackgroundControl";
        }
    }
    return false;
}

static void Restore(Target& target, wux::FrameworkElement const& element)
{
    if (!target.painted)
        return;

    if (!target.property)
        element.Opacity(target.originalOpacity);
    else if (target.originalValue == wux::DependencyProperty::UnsetValue())
        element.ClearValue(target.property);
    else
        element.SetValue(target.property, target.originalValue);

    target.painted = false;
    target.brush = nullptr;
}

static void Paint(Target& target, wux::FrameworkElement const& element, Request const& request)
{
    if (!target.property)
    {
        if (!target.painted)
            target.originalOpacity = element.Opacity();
        element.Opacity(0);
        target.painted = true;
        return;
    }

    // Windows may paint over us, for instance when the theme changes.
    bool ours = target.painted && element.GetValue(target.property) == target.brush;
    if (ours && target.applied.Looks(request))
        return;

    if (!ours)
        target.originalValue = element.ReadLocalValue(target.property);

    if (request.effect == Effect::Blur)
    {
        auto compositor = wux::Hosting::ElementCompositionPreview::GetElementVisual(element).Compositor();
        target.brush = winrt::make<BlurBrush>(compositor, float(request.blur), ToColor(request.color));
    }
    else
    {
        auto color = request.effect == Effect::Clear ? winrt::Windows::UI::Color{0, 0, 0, 0} : ToColor(request.color);
        target.brush = wuxm::SolidColorBrush(color);
    }

    element.SetValue(target.property, target.brush);
    target.applied = request;
    target.painted = true;
}

static void Refresh()
{
    auto request = ReadRequest();
    auto& targets = State().targets;
    for (auto it = targets.begin(); it != targets.end();)
    {
        auto element = it->element.get();
        if (!element)
        {
            it = targets.erase(it);
            continue;
        }

        try
        {
            if (request.effect == Effect::None || !(request.surfaces & it->surface))
                Restore(*it, element);
            else if (it->surface != Taskbar || IsTaskbarBackground(element))
                Paint(*it, element, request);
        }
        catch (...)
        {
            // Nothing may escape into the host process.
        }
        ++it;
    }
}

// The elements that make up each background.
static void Track(std::wstring_view name, wf::IInspectable const& object)
{
    auto element = object.try_as<wux::FrameworkElement>();
    if (!element)
        return;

    wux::DependencyProperty property{nullptr};
    Surface surface;
    if (name == L"BackgroundFill" && object.try_as<wuxs::Rectangle>())
    {
        property = wuxs::Shape::FillProperty();
        surface = Taskbar;
    }
    else if (name == L"BackgroundStroke" && object.try_as<wuxs::Rectangle>())
        surface = Taskbar;
    else if (name == L"AcrylicBorder" && object.try_as<wuxc::Border>())
    {
        property = wuxc::Border::BackgroundProperty();
        surface = Start;
    }
    else if (name == L"AcrylicOverlay" && object.try_as<wuxc::Border>())
        surface = Start;
    else if (name == L"OverflowFlyoutBackgroundBorder" && object.try_as<wuxc::Border>())
    {
        property = wuxc::Border::BackgroundProperty();
        surface = TrayOverflow;
    }
    else if ((name == L"NotificationCenterGrid" || name == L"CalendarCenterGrid") && object.try_as<wuxc::Panel>())
    {
        property = wuxc::Panel::BackgroundProperty();
        surface = Notifications;
    }
    else
        return;

    auto& state = State();
    state.targets.push_back(Target{winrt::make_weak(element), property, surface});

    if (!state.timer)
    {
        state.timer = wux::DispatcherTimer();
        state.timer.Interval(std::chrono::milliseconds(250));
        state.timer.Tick([](auto&&, auto&&) {
            try { Refresh(); } catch (...) {}
        });
        state.timer.Start();
    }
    Refresh();
}

// ---- XAML diagnostics ---------------------------------------------------------------------------

// The second version of the callback also answers for the first one.
template <>
inline bool winrt::is_guid_of<IVisualTreeServiceCallback2>(winrt::guid const& id) noexcept
{
    return winrt::is_guid_of<IVisualTreeServiceCallback2, IVisualTreeServiceCallback>(id);
}

struct Watcher : winrt::implements<Watcher, IVisualTreeServiceCallback2, winrt::non_agile>
{
    explicit Watcher(winrt::com_ptr<IXamlDiagnostics> diagnostics) : m_diagnostics(std::move(diagnostics)) {}

    HRESULT __stdcall OnVisualTreeChange(ParentChildRelation, VisualElement element, VisualMutationType mutation)
        noexcept override
    {
        try
        {
            if (mutation != Add || !element.Name || !*element.Name)
                return S_OK;

            std::wstring_view name(element.Name);
            if (name != L"BackgroundFill" && name != L"BackgroundStroke" && name != L"AcrylicBorder" &&
                name != L"AcrylicOverlay" && name != L"OverflowFlyoutBackgroundBorder" &&
                name != L"NotificationCenterGrid" && name != L"CalendarCenterGrid")
                return S_OK;

            wf::IInspectable object;
            winrt::check_hresult(m_diagnostics->GetIInspectableFromHandle(
                element.Handle, reinterpret_cast<::IInspectable**>(winrt::put_abi(object))));
            Track(name, object);
        }
        catch (...)
        {
        }
        return S_OK;
    }

    HRESULT __stdcall OnElementStateChanged(InstanceHandle, VisualElementState, LPCWSTR) noexcept override
    {
        return S_OK;
    }

private:
    winrt::com_ptr<IXamlDiagnostics> m_diagnostics;
};

struct Tap : winrt::implements<Tap, IObjectWithSite, winrt::non_agile>
{
    HRESULT __stdcall SetSite(::IUnknown* site) noexcept override
    {
        try
        {
            m_site.copy_from(site);
            if (!site)
                return S_OK;

            auto diagnostics = m_site.as<IXamlDiagnostics>();
            auto service = m_site.as<IVisualTreeService3>();
            auto watcher = winrt::make_self<Watcher>(diagnostics);

            // Subscribing from this thread can hang Explorer, so a separate one does it.
            struct Subscription
            {
                winrt::com_ptr<IVisualTreeService3> service;
                winrt::com_ptr<Watcher> watcher;
            };
            auto subscription = new Subscription{service, watcher};
            HANDLE thread = CreateThread(nullptr, 0, [](void* parameter) -> DWORD {
                auto data = static_cast<Subscription*>(parameter);
                data->service->AdviseVisualTreeChange(data->watcher.get());
                delete data;
                return 0;
            }, subscription, 0, nullptr);

            if (thread)
                CloseHandle(thread);
            else
                delete subscription;
            return S_OK;
        }
        catch (...)
        {
            return winrt::to_hresult();
        }
    }

    HRESULT __stdcall GetSite(REFIID iid, void** result) noexcept override
    {
        return m_site ? m_site->QueryInterface(iid, result) : E_FAIL;
    }

private:
    winrt::com_ptr<::IUnknown> m_site;
};

struct Factory : winrt::implements<Factory, IClassFactory, winrt::non_agile>
{
    HRESULT __stdcall CreateInstance(::IUnknown* outer, REFIID iid, void** result) noexcept override
    {
        if (outer)
            return CLASS_E_NOAGGREGATION;

        try
        {
            return winrt::make<Tap>().as(iid, result), S_OK;
        }
        catch (...)
        {
            return winrt::to_hresult();
        }
    }

    HRESULT __stdcall LockServer(BOOL) noexcept override { return S_OK; }
};

_Use_decl_annotations_ STDAPI DllGetClassObject(REFCLSID clsid, REFIID iid, void** result)
{
    if (clsid != CLSID_TaskbarBackdrop)
        return CLASS_E_CLASSNOTAVAILABLE;

    try
    {
        return winrt::make<Factory>().as(iid, result), S_OK;
    }
    catch (...)
    {
        return winrt::to_hresult();
    }
}

// Timers and brushes live in the host process, so the code stays loaded until it closes.
__control_entrypoint(DllExport) STDAPI DllCanUnloadNow()
{
    return S_FALSE;
}
