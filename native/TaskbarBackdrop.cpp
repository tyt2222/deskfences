// Loaded into Explorer through the XAML diagnostics API. It repaints only the taskbar background,
// as asked by DeskFences through a shared memory block, and undoes it when that block disappears.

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
namespace wuxm = winrt::Windows::UI::Xaml::Media;
namespace wuxs = winrt::Windows::UI::Xaml::Shapes;
namespace abiEffects = ABI::Windows::Graphics::Effects;

// {7C0B3C7A-5B0E-4C3E-9C55-2E0D5B6A9F41}, also known to DeskFences.
static constexpr CLSID CLSID_TaskbarBackdrop =
    {0x7c0b3c7a, 0x5b0e, 0x4c3e, {0x9c, 0x55, 0x2e, 0x0d, 0x5b, 0x6a, 0x9f, 0x41}};

static constexpr wchar_t RequestName[] = L"Local\\DeskFences.TaskbarRequest";

enum class Effect : DWORD { None = 0, Clear = 1, Tint = 2, Blur = 3 };

struct Request
{
    Effect effect;
    DWORD color;  // ARGB
    DWORD blur;   // standard deviation, in pixels

    bool operator==(const Request& o) const { return effect == o.effect && color == o.color && blur == o.blur; }
};

static Request ReadRequest()
{
    Request request{};
    if (HANDLE mapping = OpenFileMappingW(FILE_MAP_READ, FALSE, RequestName))
    {
        if (auto view = MapViewOfFile(mapping, FILE_MAP_READ, 0, 0, sizeof(Request)))
        {
            request = *static_cast<const Request*>(view);
            UnmapViewOfFile(view);
        }
        CloseHandle(mapping);
    }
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

// ---- Taskbar elements, one list per XAML thread -------------------------------------------------

struct Target
{
    winrt::weak_ref<wuxs::Rectangle> element;
    bool isStroke;
    bool painted = false;
    wf::IInspectable originalFill{nullptr};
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
static bool IsTaskbarBackground(wuxs::Rectangle const& rectangle)
{
    wux::DependencyObject current = rectangle;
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

static void Restore(Target& target, wuxs::Rectangle const& element)
{
    if (!target.painted)
        return;

    if (target.isStroke)
        element.Opacity(target.originalOpacity);
    else if (target.originalFill == wux::DependencyProperty::UnsetValue())
        element.ClearValue(wuxs::Shape::FillProperty());
    else
        element.SetValue(wuxs::Shape::FillProperty(), target.originalFill);

    target.painted = false;
    target.brush = nullptr;
}

static void Paint(Target& target, wuxs::Rectangle const& element, Request const& request)
{
    if (target.isStroke)
    {
        if (!target.painted)
            target.originalOpacity = element.Opacity();
        element.Opacity(0);
        target.painted = true;
        return;
    }

    // Windows may paint over us, for instance when the theme changes.
    if (target.painted && target.applied == request && element.Fill() == target.brush)
        return;

    if (!target.painted || element.Fill() != target.brush)
        target.originalFill = element.ReadLocalValue(wuxs::Shape::FillProperty());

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

    element.Fill(target.brush);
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
            if (request.effect == Effect::None)
                Restore(*it, element);
            else if (IsTaskbarBackground(element))
                Paint(*it, element, request);
        }
        catch (...)
        {
            // Nothing may escape into Explorer.
        }
        ++it;
    }
}

static void Track(wuxs::Rectangle const& element, bool isStroke)
{
    auto& state = State();
    state.targets.push_back(Target{winrt::make_weak(element), isStroke});

    if (!state.timer)
    {
        state.timer = wux::DispatcherTimer();
        state.timer.Interval(std::chrono::milliseconds(250));
        state.timer.Tick([](auto&&, auto&&) {
            try { Refresh(); } catch (...) {}
        });
        state.timer.Start();
    }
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
            if (mutation != Add || !element.Name || !element.Type ||
                std::wstring_view(element.Type) != L"Windows.UI.Xaml.Shapes.Rectangle")
                return S_OK;

            std::wstring_view name(element.Name);
            if (name != L"BackgroundFill" && name != L"BackgroundStroke")
                return S_OK;

            wf::IInspectable object;
            winrt::check_hresult(m_diagnostics->GetIInspectableFromHandle(
                element.Handle, reinterpret_cast<::IInspectable**>(winrt::put_abi(object))));

            if (auto rectangle = object.try_as<wuxs::Rectangle>())
                Track(rectangle, name == L"BackgroundStroke");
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

            // Tells DeskFences that this Explorer already has the component.
            wchar_t marker[64];
            wsprintfW(marker, L"Local\\DeskFences.Taskbar.v1.%u", GetCurrentProcessId());
            CreateMutexW(nullptr, FALSE, marker);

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

// Timers and brushes live in Explorer, so the code stays loaded until Explorer closes.
__control_entrypoint(DllExport) STDAPI DllCanUnloadNow()
{
    return S_FALSE;
}
