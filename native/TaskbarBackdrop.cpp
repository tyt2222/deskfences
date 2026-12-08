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

#include <algorithm>
#include <memory>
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

enum Surface : DWORD { Taskbar = 1, Start = 2, TrayOverflow = 4, Notifications = 8, Search = 16 };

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

// ---- Elements being changed, one list per XAML thread -------------------------------------------

// One property of one element, replaced while the effect is on.
struct Change
{
    wux::DependencyProperty property{nullptr};
    wf::IInspectable original{nullptr};
    wf::IInspectable value{nullptr};
    int64_t watch = 0;
};

enum class Kind { Background, Hidden };

struct Target
{
    winrt::weak_ref<wux::FrameworkElement> element;
    Surface surface;
    Kind kind;
    wux::DependencyProperty fill{nullptr};     // Background: what paints the area
    wux::DependencyProperty outline{nullptr};  // Background: the thin line around it, if any
    std::vector<Change> changes;
    Request applied{};
};

struct ThreadState
{
    std::vector<std::shared_ptr<Target>> targets;
    wux::DispatcherTimer timer{nullptr};
};

static ThreadState& State()
{
    // Never destroyed: XAML objects must not be released while a thread is shutting down.
    thread_local ThreadState* state = new ThreadState();
    return *state;
}

static wux::FrameworkElement Parent(wux::DependencyObject const& element)
{
    auto parent = wuxm::VisualTreeHelper::GetParent(element);
    return parent ? parent.try_as<wux::FrameworkElement>() : nullptr;
}

// Several elements share these names, so their surroundings tell them apart.
static bool IsTheRightOne(Target const& target, wux::FrameworkElement const& element)
{
    if (target.surface != Taskbar)
        return true;

    // The hover previews have a background with the same name, which is left alone.
    wux::DependencyObject current = element;
    for (int depth = 0; depth < 4; depth++)
    {
        current = wuxm::VisualTreeHelper::GetParent(current);
        if (!current)
            return false;

        if (winrt::get_class_name(current) == L"Taskbar.TaskbarBackground")
        {
            auto background = current.try_as<wux::FrameworkElement>();
            return background && background.Name() != L"HoverFlyoutBackgroundControl";
        }
    }
    return false;
}

static void Restore(Target& target, wux::FrameworkElement const& element)
{
    for (auto& change : target.changes)
    {
        element.UnregisterPropertyChangedCallback(change.property, change.watch);
        if (change.original == wux::DependencyProperty::UnsetValue())
            element.ClearValue(change.property);
        else
            element.SetValue(change.property, change.original);
    }
    target.changes.clear();
}

// Numbers come back boxed in a new object each time, so they are compared by content.
static bool Same(wf::IInspectable const& a, wf::IInspectable const& b)
{
    if (a == b)
        return true;

    auto x = a.try_as<wf::IReference<double>>();
    auto y = b.try_as<wf::IReference<double>>();
    return x && y && x.Value() == y.Value();
}

// Sets a property and puts it back the moment Windows changes it, before it reaches the screen.
static void Override(Target& target, wux::FrameworkElement const& element, wux::DependencyProperty const& property,
                     wf::IInspectable const& value)
{
    for (auto& change : target.changes)
    {
        if (change.property == property)
        {
            change.value = value;
            element.SetValue(property, value);
            return;
        }
    }

    Change change{property, element.ReadLocalValue(property), value};
    element.SetValue(property, value);

    auto index = target.changes.size();
    std::weak_ptr<Target> weak;
    for (auto& candidate : State().targets)
        if (candidate.get() == &target)
            weak = candidate;

    change.watch = element.RegisterPropertyChangedCallback(
        property, [weak, index](wux::DependencyObject const& sender, wux::DependencyProperty const& changed) {
            // Putting a value back calls this again, which must stop right there.
            thread_local bool busy = false;
            if (busy)
                return;

            try
            {
                auto owner = weak.lock();
                if (!owner || index >= owner->changes.size())
                    return;

                auto& current = owner->changes[index];
                auto now = sender.ReadLocalValue(changed);
                if (current.value && !Same(now, current.value))
                {
                    current.original = now;
                    busy = true;
                    sender.SetValue(changed, current.value);
                }
            }
            catch (...)
            {
            }
            busy = false;
        });
    target.changes.push_back(std::move(change));
}

static wuxm::Brush Transparent()
{
    return wuxm::SolidColorBrush(winrt::Windows::UI::Color{0, 0, 0, 0});
}

static void Apply(Target& target, wux::FrameworkElement const& element, Request const& request)
{
    // Already done: the property watchers keep it that way.
    if (!target.changes.empty() && (target.kind == Kind::Hidden || target.applied.Looks(request)))
        return;

    switch (target.kind)
    {
    case Kind::Hidden:
        Override(target, element, wux::UIElement::OpacityProperty(), winrt::box_value(0.0));
        break;

    case Kind::Background:
    {
        wuxm::Brush brush{nullptr};
        if (request.effect == Effect::Blur)
        {
            auto compositor = wux::Hosting::ElementCompositionPreview::GetElementVisual(element).Compositor();
            brush = winrt::make<BlurBrush>(compositor, float(request.blur), ToColor(request.color));
        }
        else
        {
            brush = request.effect == Effect::Clear ? Transparent() : wuxm::SolidColorBrush(ToColor(request.color));
        }

        if (target.outline)
            Override(target, element, target.outline, Transparent());
        Override(target, element, target.fill, brush);
        target.applied = request;
        break;
    }
    }
}

static void Update(Target& target, wux::FrameworkElement const& element, Request const& request)
{
    bool wanted = (request.surfaces & target.surface) && request.effect != Effect::None;
    if (!wanted)
        Restore(target, element);
    else if (IsTheRightOne(target, element))
        Apply(target, element, request);
}

static void Refresh()
{
    auto request = ReadRequest();
    auto& targets = State().targets;
    for (size_t i = 0; i < targets.size();)
    {
        auto target = targets[i];
        auto element = target->element.get();
        if (!element)
        {
            targets.erase(targets.begin() + i);
            continue;
        }

        try
        {
            Update(*target, element, request);
        }
        catch (...)
        {
            // Nothing may escape into the host process.
        }
        i++;
    }
}

static bool InProcess(const wchar_t* executable)
{
    wchar_t path[MAX_PATH]{};
    GetModuleFileNameW(nullptr, path, MAX_PATH);
    std::wstring_view name(path);
    name.remove_prefix(name.find_last_of(L'\\') + 1);
    return _wcsnicmp(name.data(), executable, wcslen(executable)) == 0;
}

// The elements that make up each background.
static void Track(std::wstring_view name, wf::IInspectable const& object)
{
    auto element = object.try_as<wux::FrameworkElement>();
    if (!element)
        return;

    bool isBorder = bool(object.try_as<wuxc::Border>());
    bool isGrid = bool(object.try_as<wuxc::Grid>());
    static const bool inSearch = InProcess(L"SearchHost");

    auto target = std::make_shared<Target>();
    target->element = winrt::make_weak(element);
    auto background = [&](Surface surface, wux::DependencyProperty fill) {
        target->surface = surface;
        target->kind = Kind::Background;
        target->fill = fill;
        if (isBorder)
            target->outline = wuxc::Border::BorderBrushProperty();
        else if (isGrid)
            target->outline = wuxc::Grid::BorderBrushProperty();
    };
    auto hidden = [&](Surface surface) {
        target->surface = surface;
        target->kind = Kind::Hidden;
    };

    if (name == L"BackgroundFill" && object.try_as<wuxs::Rectangle>())
        background(Taskbar, wuxs::Shape::FillProperty());
    else if (name == L"BackgroundStroke" && object.try_as<wuxs::Rectangle>())
        hidden(Taskbar);
    else if (name == L"AcrylicBorder" && isBorder)
        background(Start, wuxc::Border::BackgroundProperty());
    else if (name == L"AcrylicOverlay" && isBorder)
        hidden(Start);
    else if (name == L"OverflowFlyoutBackgroundBorder" && isBorder)
        background(TrayOverflow, wuxc::Border::BackgroundProperty());
    else if ((name == L"NotificationCenterGrid" || name == L"CalendarCenterGrid" ||
              name == L"ControlCenterRegion" || name == L"MediaTransportControlsRegion") && isGrid)
        background(Notifications, wuxc::Panel::BackgroundProperty());
    else if (name == L"AppBorder" && isBorder && inSearch)
        background(Search, wuxc::Border::BackgroundProperty());
    else if (inSearch && isBorder &&
             (name == L"AccentAppBorder" || name == L"LayerBorder" || name == L"AccentLayerBorder" ||
              name == L"TaskbarSearchBackground" || name == L"dropshadow"))
        hidden(Search);
    else
        return;

    auto& state = State();
    state.targets.push_back(target);

    if (!state.timer)
    {
        state.timer = wux::DispatcherTimer();
        // Changes made by Windows are undone at once; this only follows the settings.
        state.timer.Interval(std::chrono::milliseconds(500));
        state.timer.Tick([](auto&&, auto&&) {
            try { Refresh(); } catch (...) {}
        });
        state.timer.Start();
    }

    // Right away, so the original look is not seen first.
    try { Update(*target, element, ReadRequest()); } catch (...) {}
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
            static constexpr std::wstring_view known[] = {
                L"BackgroundFill", L"BackgroundStroke", L"AcrylicBorder", L"AcrylicOverlay",
                L"OverflowFlyoutBackgroundBorder", L"NotificationCenterGrid", L"CalendarCenterGrid",
                L"ControlCenterRegion", L"MediaTransportControlsRegion", L"AppBorder", L"AccentAppBorder",
                L"LayerBorder", L"AccentLayerBorder", L"TaskbarSearchBackground", L"dropshadow"};
            if (std::find(std::begin(known), std::end(known), name) == std::end(known))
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
