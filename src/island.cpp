#include "island.h"

#include "monitors.h"

#include <windowsx.h>
#include <d2d1_1.h>
#include <d2d1_1helper.h>
#include <d2d1effects.h>
#include <d3d11.h>
#include <dcomp.h>
#include <dwmapi.h>
#include <dwrite.h>
#include <dxgi1_3.h>
#include <shellapi.h>
#include <shellscalingapi.h>

#include <algorithm>
#include <cmath>
#include <optional>
#include <string>
#include <vector>

namespace {

////////////////////////////////////////////////////////////////////////////////
// Utilities

constexpr float kPi = 3.14159265358979f;

float Clamp01(float v) {
    return v < 0.f ? 0.f : (v > 1.f ? 1.f : v);
}

float SmoothStep(float v) {
    v = Clamp01(v);
    return v * v * (3.f - 2.f * v);
}

float EaseOutCubic(float v) {
    v = 1.f - Clamp01(v);
    return 1.f - v * v * v;
}

D2D1_COLOR_F WithAlpha(D2D1_COLOR_F c, float a) {
    c.a *= a;
    return c;
}

D2D1_COLOR_F Rgba(int r, int g, int b, float a = 1.f) {
    return D2D1_COLOR_F{r / 255.f, g / 255.f, b / 255.f, a};
}

////////////////////////////////////////////////////////////////////////////////
// Spring animation (frame rate independent)

struct Spring {
    float x = 0, v = 0, target = 0;
    float response = 0.42f;  // seconds per oscillation
    float damping = 0.8f;    // damping fraction (1 = critical)
    float epsilon = 0.3f;

    void Snap(float t) {
        x = target = t;
        v = 0;
    }

    // Returns true while still moving.
    bool Step(float dt) {
        if (x == target && v == 0) {
            return false;
        }
        float omega = 2.f * kPi / response;
        float a = -omega * omega * (x - target) - 2.f * damping * omega * v;
        v += a * dt;
        x += v * dt;
        if (std::fabs(x - target) < epsilon &&
            std::fabs(v) < epsilon * 10.f) {
            x = target;
            v = 0;
            return false;
        }
        return true;
    }
};

////////////////////////////////////////////////////////////////////////////////
// State

enum class Mode { Compact, Expanded, Activity };
enum class ActivityKind { Power, Battery };

struct Activity {
    ActivityKind kind = ActivityKind::Power;
    int priority = 1;
    std::wstring title;
    std::wstring value;
    int percent = -1;
    bool charging = false;
    bool chargingEffect = false;
    D2D1_COLOR_F accent{1, 1, 1, 1};
    DWORD durationMs = 0;
    ULONGLONG queuedAt = 0;
};

struct BatteryState {
    bool hasBattery = false;
    bool acOnline = false;
    bool charging = false;
    bool saver = false;
    int percent = -1;
    int secondsLeft = -1;
};

struct Palette {
    D2D1_COLOR_F bg, bg2;
    bool gradient;
    D2D1_COLOR_F fg, fg2, border, accent, glow;
    float shadowAlpha;
};

constexpr D2D1_COLOR_F kGreen{0.20f, 0.84f, 0.40f, 1.f};
constexpr D2D1_COLOR_F kRed{1.00f, 0.27f, 0.23f, 1.f};
constexpr D2D1_COLOR_F kAmber{1.00f, 0.74f, 0.10f, 1.f};

constexpr UINT_PTR TIMER_HOVER = 1;
constexpr UINT_PTR TIMER_COLLAPSE = 2;
constexpr UINT_PTR TIMER_ACTIVITY = 3;
constexpr UINT_PTR TIMER_CLOCK = 4;
constexpr UINT_PTR TIMER_FSCHECK = 5;
constexpr UINT_PTR TIMER_LAYOUT = 6;
constexpr UINT_PTR TIMER_IDLE = 7;
constexpr UINT_PTR TIMER_FSPOLL = 8;
constexpr int HOTKEY_TOGGLE = 0x4958;
constexpr int HOTKEY_VISIBILITY = 0x4959;
constexpr WCHAR kClassName[] = L"IslandX_Island";
constexpr WCHAR kInputClassName[] = L"IslandX_IslandInput";
constexpr float kChargingEffectSeconds = 1.8f;

// {A7AD8041-B45A-4CAE-87A3-EECBB468A9E1}
constexpr GUID kGuidBatteryPercentage = {
    0xa7ad8041,
    0xb45a,
    0x4cae,
    {0x87, 0xa3, 0xee, 0xcb, 0xb4, 0x68, 0xa9, 0xe1}};

// {C67EA361-1863-4E69-89DB-695D3E9A5B6B}
constexpr CLSID kClsidD2D1Shadow = {
    0xc67ea361,
    0x1863,
    0x4e69,
    {0x89, 0xdb, 0x69, 0x5d, 0x3e, 0x9a, 0x5b, 0x6b}};

Settings g_s;
HINSTANCE g_hinst;
HWND g_hwnd;   // Visual window: the whole canvas, click-through.
HWND g_input;  // Input window: invisible, exactly over the island.
void (*g_contextMenuHandler)(POINT);

// Device-independent resources.
ID2D1Factory1* g_d2d;
IDWriteFactory* g_dw;
IDWriteTextFormat* g_fmtTime;
IDWriteTextFormat* g_fmtDate;
IDWriteTextFormat* g_fmtPct;
IDWriteTextFormat* g_fmtSmall;
IDWriteTextFormat* g_fmtActTitle;
IDWriteTextFormat* g_fmtActValue;
IDWriteTextFormat* g_fmtCompact;
std::vector<IDWriteInlineObject*> g_trimSigns;

// Device resources (recreated after a GPU reset).
ID3D11Device* g_d3d;
ID2D1Device* g_d2dDevice;
ID2D1DeviceContext* g_dc;
IDXGISwapChain1* g_swap;
HANDLE g_frameWait;
bool g_frameReady;
IDCompositionDevice* g_dcomp;
IDCompositionTarget* g_dcTarget;
IDCompositionVisual* g_dcVisual;
ID2D1Bitmap1* g_targetBmp;
ID2D1Bitmap1* g_maskBmp;
ID2D1Effect* g_shadowFx;
ID2D1Effect* g_glowFx;
ID2D1SolidColorBrush* g_brush;
ID2D1LinearGradientBrush* g_gradBrush;
bool g_deviceFailed;
D2D1_RECT_F g_maskRect;
float g_maskRadius = -1;

int g_canvasW, g_canvasH;
POINT g_windowPos;
float g_pillCenterX;
RECT g_hitRect;
HMONITOR g_monitor;
float g_scale = 1.f;
Palette g_pal;
bool g_reducedMotion;

Mode g_mode = Mode::Compact;
Spring g_w, g_h, g_r, g_expA, g_actA, g_presence;
bool g_animating;
LARGE_INTEGER g_lastTick, g_qpcFreq;
LARGE_INTEGER g_effectStart;
bool g_effectActive;

bool g_hover;
bool g_trackingLeave;
bool g_pinned;
bool g_shown;
bool g_fsHidden;
bool g_userHidden;
bool g_toggleHotkey;
HWND g_prevForeground;

std::optional<Activity> g_current;
Activity g_drawnActivity;
std::vector<Activity> g_queue;

BatteryState g_battery;
int g_lowWarnLevel;
HPOWERNOTIFY g_powerNotify;

HWINEVENTHOOK g_fgHook;
bool g_fgExcluded;

////////////////////////////////////////////////////////////////////////////////
// Theme and palette

bool SystemUsesLightTheme() {
    DWORD value = 0, size = sizeof(value);
    if (RegGetValueW(
            HKEY_CURRENT_USER,
            L"Software\\Microsoft\\Windows\\CurrentVersion\\Themes\\Personalize",
            L"AppsUseLightTheme", RRF_RT_REG_DWORD, nullptr, &value,
            &size) != ERROR_SUCCESS) {
        return false;
    }
    return value != 0;
}

D2D1_COLOR_F SystemAccentColor() {
    DWORD value = 0, size = sizeof(value);
    if (RegGetValueW(HKEY_CURRENT_USER, L"Software\\Microsoft\\Windows\\DWM",
                     L"AccentColor", RRF_RT_REG_DWORD, nullptr, &value,
                     &size) == ERROR_SUCCESS) {
        // Stored as 0xAABBGGRR.
        return Rgba(value & 0xff, (value >> 8) & 0xff, (value >> 16) & 0xff);
    }
    return Rgba(0, 120, 212);
}

bool SystemAnimationsEnabled() {
    BOOL enabled = TRUE;
    SystemParametersInfoW(SPI_GETCLIENTAREAANIMATION, 0, &enabled, 0);
    return enabled != FALSE;
}

void UpdatePalette() {
    bool light = g_s.theme == ThemeSetting::Light ||
                 (g_s.theme == ThemeSetting::Auto && SystemUsesLightTheme());
    Palette p{};
    switch (g_s.style) {
        case Style::FloatingPill:
            p.bg = light ? Rgba(250, 250, 252, 0.80f) : Rgba(28, 28, 32, 0.80f);
            p.border = light ? Rgba(0, 0, 0, 0.10f) : Rgba(255, 255, 255, 0.16f);
            p.shadowAlpha = 0.45f;
            break;
        case Style::Windows11:
            p.bg = light ? Rgba(243, 243, 243, 0.97f) : Rgba(32, 32, 32, 0.97f);
            p.border = light ? Rgba(0, 0, 0, 0.07f) : Rgba(255, 255, 255, 0.09f);
            p.shadowAlpha = 0.38f;
            break;
        default:  // Dynamic Island and notch: solid, like the hardware.
            p.bg = light ? Rgba(250, 250, 250) : Rgba(0, 0, 0);
            p.border = light ? Rgba(0, 0, 0, 0.08f) : Rgba(255, 255, 255, 0.07f);
            p.shadowAlpha = 0.30f;
            break;
    }
    if (g_s.backgroundColor) {
        p.bg = *g_s.backgroundColor;
    }
    p.bg.a *= g_s.opacity / 100.f;
    p.gradient = g_s.gradientColor.has_value();
    if (p.gradient) {
        p.bg2 = *g_s.gradientColor;
        p.bg2.a *= g_s.opacity / 100.f;
    }
    p.fg = g_s.textColor ? *g_s.textColor
                         : (light ? Rgba(15, 15, 18) : Rgba(255, 255, 255));
    p.fg.a = 1.f;
    p.fg2 = WithAlpha(p.fg, 0.58f);
    if (g_s.borderColor) {
        p.border = *g_s.borderColor;
    }
    p.accent = g_s.accentColor ? *g_s.accentColor : SystemAccentColor();
    p.accent.a = 1.f;
    p.glow = g_s.glowColor ? *g_s.glowColor : p.accent;
    p.glow.a = 1.f;
    p.shadowAlpha *= g_s.shadowStrength / 60.f;
    g_pal = p;
    SafeRelease(g_gradBrush);  // Recreated with the new colors.
}

////////////////////////////////////////////////////////////////////////////////
// Battery

BatteryState ReadBattery() {
    BatteryState b;
    SYSTEM_POWER_STATUS sps{};
    if (!GetSystemPowerStatus(&sps)) {
        return b;
    }
    b.acOnline = sps.ACLineStatus == 1;
    b.hasBattery = sps.BatteryFlag != 128 && sps.BatteryFlag != 255;
    b.charging = b.hasBattery && (sps.BatteryFlag & 8) != 0;
    b.saver = sps.SystemStatusFlag != 0;
    b.percent = sps.BatteryLifePercent <= 100 ? sps.BatteryLifePercent : -1;
    b.secondsLeft = sps.BatteryLifeTime == (DWORD)-1 ? -1
                                                      : (int)sps.BatteryLifeTime;
    return b;
}

int LowBatteryLevel(const BatteryState& b) {
    if (!b.hasBattery || b.acOnline || b.percent < 0) {
        return 0;
    }
    return b.percent <= g_s.criticalThreshold ? 2
           : b.percent <= g_s.lowThreshold    ? 1
                                              : 0;
}

std::wstring BatteryStatusText(const BatteryState& b) {
    if (!b.hasBattery) {
        return L"AC power";
    }
    if (b.charging) {
        return L"Charging";
    }
    if (b.acOnline) {
        return b.percent >= 99 ? L"Fully charged" : L"Plugged in";
    }
    if (b.secondsLeft > 0) {
        int h = b.secondsLeft / 3600, m = (b.secondsLeft % 3600) / 60;
        WCHAR buf[64];
        if (h > 0) {
            swprintf_s(buf, L"%d h %d min left", h, m);
        } else {
            swprintf_s(buf, L"%d min left", m);
        }
        return buf;
    }
    return b.saver ? L"Battery saver" : L"On battery";
}

D2D1_COLOR_F BatteryFillColor(const BatteryState& b) {
    if (b.charging || (b.acOnline && b.hasBattery)) {
        return kGreen;
    }
    if (LowBatteryLevel(b) > 0) {
        return kRed;
    }
    if (b.saver) {
        return kAmber;
    }
    return g_pal.fg;
}

////////////////////////////////////////////////////////////////////////////////
// Text formats (device independent)

void ReleaseTextFormats() {
    for (auto*& sign : g_trimSigns) {
        SafeRelease(sign);
    }
    g_trimSigns.clear();
    for (IDWriteTextFormat** f : {&g_fmtTime, &g_fmtDate, &g_fmtPct,
                                  &g_fmtSmall, &g_fmtActTitle, &g_fmtActValue,
                                  &g_fmtCompact}) {
        SafeRelease(*f);
    }
}

IDWriteTextFormat* MakeFormat(bool display,
                              DWRITE_FONT_WEIGHT weight,
                              float sizeDip) {
    std::wstring family = g_s.font;
    if (family.empty()) {
        family = display ? L"Segoe UI Variable Display"
                         : L"Segoe UI Variable Text";
    }
    IDWriteTextFormat* f = nullptr;
    // DirectWrite falls back to a system font if the family doesn't exist.
    if (FAILED(g_dw->CreateTextFormat(family.c_str(), nullptr, weight,
                                      DWRITE_FONT_STYLE_NORMAL,
                                      DWRITE_FONT_STRETCH_NORMAL,
                                      sizeDip * g_scale, L"", &f))) {
        if (FAILED(g_dw->CreateTextFormat(
                L"Segoe UI", nullptr, weight, DWRITE_FONT_STYLE_NORMAL,
                DWRITE_FONT_STRETCH_NORMAL, sizeDip * g_scale, L"", &f))) {
            return nullptr;
        }
    }
    f->SetWordWrapping(DWRITE_WORD_WRAPPING_NO_WRAP);
    f->SetParagraphAlignment(DWRITE_PARAGRAPH_ALIGNMENT_CENTER);
    IDWriteInlineObject* sign = nullptr;
    if (SUCCEEDED(g_dw->CreateEllipsisTrimmingSign(f, &sign))) {
        DWRITE_TRIMMING trimming{DWRITE_TRIMMING_GRANULARITY_CHARACTER, 0, 0};
        f->SetTrimming(&trimming, sign);
        g_trimSigns.push_back(sign);
    }
    return f;
}

void CreateTextFormats() {
    ReleaseTextFormats();
    g_fmtTime = MakeFormat(true, DWRITE_FONT_WEIGHT_SEMI_BOLD, 36.f);
    g_fmtDate = MakeFormat(false, DWRITE_FONT_WEIGHT_NORMAL, 13.5f);
    g_fmtPct = MakeFormat(true, DWRITE_FONT_WEIGHT_SEMI_BOLD, 15.f);
    g_fmtSmall = MakeFormat(false, DWRITE_FONT_WEIGHT_NORMAL, 12.f);
    g_fmtActTitle = MakeFormat(false, DWRITE_FONT_WEIGHT_SEMI_BOLD, 13.f);
    g_fmtActValue = MakeFormat(true, DWRITE_FONT_WEIGHT_SEMI_BOLD, 13.f);
    g_fmtCompact = MakeFormat(true, DWRITE_FONT_WEIGHT_SEMI_BOLD, 13.f);
}

////////////////////////////////////////////////////////////////////////////////
// GPU renderer: D3D11 + Direct2D 1.1 + DirectComposition

void ReleaseSizeDependent() {
    if (g_dc) {
        g_dc->SetTarget(nullptr);
    }
    SafeRelease(g_targetBmp);
    SafeRelease(g_maskBmp);
    g_maskRadius = -1;
    if (g_shadowFx) {
        g_shadowFx->SetInput(0, nullptr);
    }
    if (g_glowFx) {
        g_glowFx->SetInput(0, nullptr);
    }
}

void DiscardDevice() {
    ReleaseSizeDependent();
    SafeRelease(g_shadowFx);
    SafeRelease(g_glowFx);
    SafeRelease(g_brush);
    SafeRelease(g_gradBrush);
    if (g_frameWait) {
        CloseHandle(g_frameWait);
        g_frameWait = nullptr;
    }
    g_frameReady = false;
    SafeRelease(g_dcVisual);
    SafeRelease(g_dcTarget);
    SafeRelease(g_dcomp);
    SafeRelease(g_swap);
    SafeRelease(g_dc);
    SafeRelease(g_d2dDevice);
    SafeRelease(g_d3d);
}

bool CreateSizeDependent() {
    IDXGISurface* surface = nullptr;
    if (FAILED(g_swap->GetBuffer(0, IID_PPV_ARGS(&surface)))) {
        return false;
    }
    D2D1_BITMAP_PROPERTIES1 props = D2D1::BitmapProperties1(
        D2D1_BITMAP_OPTIONS_TARGET | D2D1_BITMAP_OPTIONS_CANNOT_DRAW,
        D2D1::PixelFormat(DXGI_FORMAT_B8G8R8A8_UNORM,
                          D2D1_ALPHA_MODE_PREMULTIPLIED));
    HRESULT hr = g_dc->CreateBitmapFromDxgiSurface(surface, &props,
                                                   &g_targetBmp);
    SafeRelease(surface);
    if (FAILED(hr)) {
        return false;
    }

    // Offscreen mask of the island's shape, blurred into shadow and glow.
    D2D1_BITMAP_PROPERTIES1 maskProps = D2D1::BitmapProperties1(
        D2D1_BITMAP_OPTIONS_TARGET,
        D2D1::PixelFormat(DXGI_FORMAT_B8G8R8A8_UNORM,
                          D2D1_ALPHA_MODE_PREMULTIPLIED));
    if (SUCCEEDED(g_dc->CreateBitmap(
            D2D1::SizeU(g_canvasW, g_canvasH), nullptr, 0, &maskProps,
            &g_maskBmp))) {
        if (g_shadowFx) {
            g_shadowFx->SetInput(0, g_maskBmp);
        }
        if (g_glowFx) {
            g_glowFx->SetInput(0, g_maskBmp);
        }
    }
    g_maskRadius = -1;
    g_dc->SetTarget(g_targetBmp);
    return true;
}

bool CreateDevice(HWND hwnd) {
    const D3D_FEATURE_LEVEL levels[] = {
        D3D_FEATURE_LEVEL_11_1, D3D_FEATURE_LEVEL_11_0,
        D3D_FEATURE_LEVEL_10_1, D3D_FEATURE_LEVEL_10_0};
    HRESULT hr = D3D11CreateDevice(
        nullptr, D3D_DRIVER_TYPE_HARDWARE, nullptr,
        D3D11_CREATE_DEVICE_BGRA_SUPPORT, levels, ARRAYSIZE(levels),
        D3D11_SDK_VERSION, &g_d3d, nullptr, nullptr);
    if (FAILED(hr)) {
        Log(L"No hardware D3D11 device (0x%08X), using WARP", hr);
        hr = D3D11CreateDevice(nullptr, D3D_DRIVER_TYPE_WARP, nullptr,
                               D3D11_CREATE_DEVICE_BGRA_SUPPORT, levels,
                               ARRAYSIZE(levels), D3D11_SDK_VERSION, &g_d3d,
                               nullptr, nullptr);
        if (FAILED(hr)) {
            Log(L"D3D11CreateDevice failed: 0x%08X", hr);
            return false;
        }
    }

    IDXGIDevice1* dxgiDevice = nullptr;
    IDXGIAdapter* adapter = nullptr;
    IDXGIFactory2* factory = nullptr;
    bool ok = false;
    do {
        if (FAILED(g_d3d->QueryInterface(IID_PPV_ARGS(&dxgiDevice)))) {
            break;
        }
        dxgiDevice->SetMaximumFrameLatency(1);
        if (FAILED(g_d2d->CreateDevice(dxgiDevice, &g_d2dDevice)) ||
            FAILED(g_d2dDevice->CreateDeviceContext(
                D2D1_DEVICE_CONTEXT_OPTIONS_NONE, &g_dc))) {
            Log(L"Creating the Direct2D device failed");
            break;
        }
        if (FAILED(dxgiDevice->GetAdapter(&adapter)) ||
            FAILED(adapter->GetParent(IID_PPV_ARGS(&factory)))) {
            break;
        }

        DXGI_SWAP_CHAIN_DESC1 desc{};
        desc.Width = (UINT)g_canvasW;
        desc.Height = (UINT)g_canvasH;
        desc.Format = DXGI_FORMAT_B8G8R8A8_UNORM;
        desc.SampleDesc.Count = 1;
        desc.BufferUsage = DXGI_USAGE_RENDER_TARGET_OUTPUT;
        desc.BufferCount = 2;
        desc.Scaling = DXGI_SCALING_STRETCH;
        desc.SwapEffect = DXGI_SWAP_EFFECT_FLIP_SEQUENTIAL;
        desc.AlphaMode = DXGI_ALPHA_MODE_PREMULTIPLIED;
        desc.Flags = DXGI_SWAP_CHAIN_FLAG_FRAME_LATENCY_WAITABLE_OBJECT;
        if (FAILED(factory->CreateSwapChainForComposition(g_d3d, &desc,
                                                          nullptr, &g_swap))) {
            Log(L"CreateSwapChainForComposition failed");
            break;
        }
        IDXGISwapChain2* swap2 = nullptr;
        if (SUCCEEDED(g_swap->QueryInterface(IID_PPV_ARGS(&swap2)))) {
            swap2->SetMaximumFrameLatency(1);
            g_frameWait = swap2->GetFrameLatencyWaitableObject();
            SafeRelease(swap2);
        }

        if (FAILED(DCompositionCreateDevice(dxgiDevice,
                                            IID_PPV_ARGS(&g_dcomp))) ||
            FAILED(g_dcomp->CreateTargetForHwnd(hwnd, TRUE, &g_dcTarget)) ||
            FAILED(g_dcomp->CreateVisual(&g_dcVisual)) ||
            FAILED(g_dcVisual->SetContent(g_swap)) ||
            FAILED(g_dcTarget->SetRoot(g_dcVisual)) ||
            FAILED(g_dcomp->Commit())) {
            Log(L"DirectComposition setup failed");
            break;
        }

        if (FAILED(g_dc->CreateSolidColorBrush(D2D1::ColorF(1, 1, 1, 1),
                                               &g_brush))) {
            break;
        }
        if (FAILED(g_dc->CreateEffect(kClsidD2D1Shadow, &g_shadowFx)) ||
            FAILED(g_dc->CreateEffect(kClsidD2D1Shadow, &g_glowFx))) {
            // Not fatal: shadows and glow are simply not drawn.
            Log(L"Shadow effect unavailable");
            SafeRelease(g_shadowFx);
            SafeRelease(g_glowFx);
        }
        g_dc->SetTextAntialiasMode(D2D1_TEXT_ANTIALIAS_MODE_GRAYSCALE);
        if (!CreateSizeDependent()) {
            break;
        }
        ok = true;
    } while (false);

    SafeRelease(factory);
    SafeRelease(adapter);
    SafeRelease(dxgiDevice);
    if (!ok) {
        DiscardDevice();
    }
    return ok;
}

bool EnsureDevice() {
    HWND hwnd = g_hwnd;
    if (!hwnd || g_canvasW <= 0 || g_canvasH <= 0) {
        return false;
    }
    if (!g_swap) {
        if (g_deviceFailed) {
            return false;
        }
        if (!CreateDevice(hwnd)) {
            g_deviceFailed = true;  // Retried after the next layout change.
            return false;
        }
        return true;
    }
    DXGI_SWAP_CHAIN_DESC1 desc{};
    g_swap->GetDesc1(&desc);
    if ((int)desc.Width != g_canvasW || (int)desc.Height != g_canvasH) {
        ReleaseSizeDependent();
        if (FAILED(g_swap->ResizeBuffers(
                0, g_canvasW, g_canvasH, DXGI_FORMAT_UNKNOWN,
                DXGI_SWAP_CHAIN_FLAG_FRAME_LATENCY_WAITABLE_OBJECT)) ||
            !CreateSizeDependent()) {
            DiscardDevice();
            return false;
        }
    }
    return g_targetBmp != nullptr;
}

////////////////////////////////////////////////////////////////////////////////
// Monitor and layout

HMONITOR g_activeMonitor;  // For MonitorMode::ActiveWindow.

HMONITOR PickMonitor() {
    MONITORINFO mi{sizeof(mi)};
    if (g_s.monitorMode == MonitorMode::ActiveWindow && g_activeMonitor &&
        GetMonitorInfo(g_activeMonitor, &mi)) {
        return g_activeMonitor;
    }
    if (g_s.monitorMode == MonitorMode::Specific) {
        auto monitors = EnumerateMonitors();
        for (size_t i = 0; i < monitors.size(); i++) {
            if ((!g_s.monitorDevice.empty() &&
                 _wcsicmp(monitors[i].device.c_str(),
                          g_s.monitorDevice.c_str()) == 0) ||
                (g_s.monitorIndex == (int)i + 1)) {
                return monitors[i].handle;
            }
        }
    }
    return MonitorFromPoint(POINT{0, 0}, MONITOR_DEFAULTTOPRIMARY);
}

bool IsAttached() {
    return g_s.style == Style::Notch;
}

float PillTop() {
    return IsAttached() ? 0.f : g_s.offsetY * g_scale;
}

// Room around the island for its shadow and glow.
float CanvasMargin() {
    return (14.f + std::max(16.f, (float)g_s.glowSize)) * g_scale;
}

float CompactRadius(float h) {
    return g_s.style == Style::Windows11 ? std::min(8.f * g_scale, h / 2)
                                         : h / 2;
}

float ExpandedRadius() {
    if (g_s.cornerRadius > 0) {
        return g_s.cornerRadius * g_scale;
    }
    switch (g_s.style) {
        case Style::Notch:
            return 22.f * g_scale;
        case Style::FloatingPill:
            return 44.f * g_scale;
        case Style::Windows11:
            return 8.f * g_scale;
        default:
            return 34.f * g_scale;
    }
}

void ApplySpringTuning() {
    g_reducedMotion =
        g_s.motion == Motion::Reduced ||
        (g_s.motion == Motion::System && !SystemAnimationsEnabled());
    float sp = g_s.speed;
    float damping = 1.f - 0.45f * (g_s.bounce / 100.f);
    float geomResponse = 0.46f * sp;
    if (g_reducedMotion) {
        damping = 1.f;
        geomResponse = 0.2f * sp;
    }
    for (Spring* s : {&g_w, &g_h}) {
        s->response = geomResponse;
        s->damping = damping;
        // Stop within a third of a pixel: the last sub-pixel creep is
        // invisible but would cost extra frames.
        s->epsilon = 0.3f;
    }
    g_r.response = g_reducedMotion ? geomResponse : 0.40f * sp;
    g_r.damping = 1.f;
    g_r.epsilon = 0.3f;
    for (Spring* s : {&g_expA, &g_actA}) {
        s->response = (g_reducedMotion ? 0.2f : 0.30f) * sp;
        s->damping = 1.f;
        s->epsilon = 0.004f;
    }
    g_presence.response = 0.9f * sp;
    g_presence.damping = 1.f;
    g_presence.epsilon = 0.004f;
}

void UpdateTargets() {
    float s = g_scale;
    switch (g_mode) {
        case Mode::Expanded:
            g_w.target = g_s.expandedW * s;
            g_h.target = g_s.expandedH * s;
            g_r.target = ExpandedRadius();
            break;
        case Mode::Activity:
            g_w.target = g_s.activityW * s;
            g_h.target = g_s.activityH * s;
            g_r.target = CompactRadius(g_h.target);
            break;
        default:
            g_w.target = g_s.compactW * s;
            g_h.target = g_s.compactH * s;
            g_r.target = CompactRadius(g_h.target);
            break;
    }
    g_expA.target = g_mode == Mode::Expanded ? 1.f : 0.f;
    g_actA.target = g_mode == Mode::Activity ? 1.f : 0.f;
}

void SnapSprings() {
    for (Spring* s : {&g_w, &g_h, &g_r, &g_expA, &g_actA, &g_presence}) {
        s->Snap(s->target);
    }
}

void Render();

void StartAnimation() {
    if (!g_animating) {
        g_animating = true;
        QueryPerformanceCounter(&g_lastTick);
    }
}

void RequestRender() {
    if (!g_animating) {
        Render();
    }
}

void Layout(bool snap) {
    HWND hwnd = g_hwnd;
    HMONITOR mon = PickMonitor();
    MONITORINFO mi{sizeof(mi)};
    if (!GetMonitorInfo(mon, &mi)) {
        return;
    }
    UINT dpiX = 96, dpiY = 96;
    if (FAILED(GetDpiForMonitor(mon, MDT_EFFECTIVE_DPI, &dpiX, &dpiY))) {
        dpiX = 96;
    }
    float newScale = dpiX / 96.f;
    float ratio = newScale / g_scale;
    g_monitor = mon;
    g_scale = newScale;
    CreateTextFormats();

    float margin = CanvasMargin();
    int maxW = std::max({g_s.compactW, g_s.expandedW, g_s.activityW});
    int maxH = std::max({g_s.compactH, g_s.expandedH, g_s.activityH});
    g_canvasW = (int)std::ceil(maxW * g_scale + 2 * margin);
    g_canvasH = (int)std::ceil(PillTop() + maxH * g_scale + margin);

    // The anchor edge stays put while the island grows: the center for
    // "top center", the left edge for "top left", the right for "top right".
    const RECT& mr = mi.rcMonitor;
    float off = g_s.offsetX * g_scale;
    switch (g_s.anchor) {
        case Anchor::Left:
            g_windowPos.x = mr.left + (LONG)off - (LONG)margin;
            break;
        case Anchor::Right:
            g_windowPos.x = mr.right - (LONG)off + (LONG)margin - g_canvasW;
            break;
        default:
            g_windowPos.x =
                mr.left + ((mr.right - mr.left) - g_canvasW) / 2 + (LONG)off;
            break;
    }
    g_windowPos.y = mr.top;
    g_pillCenterX = g_canvasW / 2.f;

    if (hwnd) {
        SetWindowPos(hwnd, HWND_TOPMOST, g_windowPos.x, g_windowPos.y,
                     g_canvasW, g_canvasH, SWP_NOACTIVATE | SWP_NOREDRAW);
    }
    for (Spring* s : {&g_w, &g_h, &g_r}) {
        s->x *= ratio;
        s->v = 0;
    }
    g_deviceFailed = false;
    SetRectEmpty(&g_hitRect);
    ApplySpringTuning();
    UpdateTargets();
    if (snap) {
        SnapSprings();
    }
}

////////////////////////////////////////////////////////////////////////////////
// Drawing

D2D1_RECT_F CurrentPillRect() {
    float top = PillTop();
    float w = g_w.x, h = g_h.x;
    switch (g_s.anchor) {
        case Anchor::Left: {
            float l = CanvasMargin();
            return D2D1::RectF(l, top, l + w, top + h);
        }
        case Anchor::Right: {
            float r = g_canvasW - CanvasMargin();
            return D2D1::RectF(r - w, top, r, top + h);
        }
        default:
            return D2D1::RectF(g_pillCenterX - w / 2, top,
                               g_pillCenterX + w / 2, top + h);
    }
}

// Island styles: a rounded rectangle. Notch: square top corners attached to
// the screen edge, with small concave fillets.
ID2D1Geometry* BuildShape(D2D1_RECT_F rc, float r, bool closed) {
    float w = rc.right - rc.left, h = rc.bottom - rc.top;
    r = std::max(0.f, std::min({r, h / 2, w / 2}));
    if (!IsAttached()) {
        ID2D1RoundedRectangleGeometry* g = nullptr;
        if (FAILED(g_d2d->CreateRoundedRectangleGeometry(
                D2D1::RoundedRect(rc, r, r), &g))) {
            return nullptr;
        }
        return g;
    }

    ID2D1PathGeometry* path = nullptr;
    if (FAILED(g_d2d->CreatePathGeometry(&path))) {
        return nullptr;
    }
    ID2D1GeometrySink* sink = nullptr;
    if (FAILED(path->Open(&sink))) {
        SafeRelease(path);
        return nullptr;
    }
    float f = std::min(8.f * g_scale, h / 3);
    float L = rc.left, T = rc.top, R = rc.right, B = rc.bottom;
    sink->BeginFigure(D2D1::Point2F(L - f, T),
                      closed ? D2D1_FIGURE_BEGIN_FILLED
                             : D2D1_FIGURE_BEGIN_HOLLOW);
    sink->AddQuadraticBezier(D2D1::QuadraticBezierSegment(
        D2D1::Point2F(L, T), D2D1::Point2F(L, T + f)));
    sink->AddLine(D2D1::Point2F(L, B - r));
    sink->AddArc(D2D1::ArcSegment(D2D1::Point2F(L + r, B), D2D1::SizeF(r, r),
                                  0.f, D2D1_SWEEP_DIRECTION_COUNTER_CLOCKWISE,
                                  D2D1_ARC_SIZE_SMALL));
    sink->AddLine(D2D1::Point2F(R - r, B));
    sink->AddArc(D2D1::ArcSegment(D2D1::Point2F(R, B - r), D2D1::SizeF(r, r),
                                  0.f, D2D1_SWEEP_DIRECTION_COUNTER_CLOCKWISE,
                                  D2D1_ARC_SIZE_SMALL));
    sink->AddLine(D2D1::Point2F(R, T + f));
    sink->AddQuadraticBezier(D2D1::QuadraticBezierSegment(
        D2D1::Point2F(R, T), D2D1::Point2F(R + f, T)));
    sink->EndFigure(closed ? D2D1_FIGURE_END_CLOSED : D2D1_FIGURE_END_OPEN);
    sink->Close();
    SafeRelease(sink);
    return path;
}

ID2D1Brush* BackgroundBrush(D2D1_RECT_F pill) {
    if (!g_pal.gradient) {
        g_brush->SetColor(g_pal.bg);
        return g_brush;
    }
    if (!g_gradBrush) {
        D2D1_GRADIENT_STOP stops[] = {{0.f, g_pal.bg}, {1.f, g_pal.bg2}};
        ID2D1GradientStopCollection* coll = nullptr;
        if (FAILED(g_dc->CreateGradientStopCollection(stops, 2, &coll))) {
            g_brush->SetColor(g_pal.bg);
            return g_brush;
        }
        HRESULT hr = g_dc->CreateLinearGradientBrush(
            D2D1::LinearGradientBrushProperties(D2D1::Point2F(),
                                                D2D1::Point2F()),
            coll, &g_gradBrush);
        SafeRelease(coll);
        if (FAILED(hr)) {
            g_brush->SetColor(g_pal.bg);
            return g_brush;
        }
    }
    D2D1_POINT_2F a = D2D1::Point2F(pill.left, pill.top);
    D2D1_POINT_2F b;
    switch (g_s.gradientDir) {
        case GradientDir::Horizontal:
            b = D2D1::Point2F(pill.right, pill.top);
            break;
        case GradientDir::Diagonal:
            b = D2D1::Point2F(pill.right, pill.bottom);
            break;
        default:
            b = D2D1::Point2F(pill.left, pill.bottom);
            break;
    }
    g_gradBrush->SetStartPoint(a);
    g_gradBrush->SetEndPoint(b);
    return g_gradBrush;
}

void DrawTextIn(const std::wstring& text,
                IDWriteTextFormat* fmt,
                D2D1_RECT_F rc,
                D2D1_COLOR_F color,
                DWRITE_TEXT_ALIGNMENT align) {
    if (!fmt || text.empty()) {
        return;
    }
    fmt->SetTextAlignment(align);
    g_brush->SetColor(color);
    g_dc->DrawText(text.c_str(), (UINT32)text.size(), fmt, rc, g_brush,
                   D2D1_DRAW_TEXT_OPTIONS_NONE);
}

void DrawBatteryIcon(D2D1_RECT_F r,
                     float fill01,
                     bool charging,
                     D2D1_COLOR_F fill,
                     float alpha) {
    float s = g_scale;
    float capW = 2.2f * s;
    float h = r.bottom - r.top;
    D2D1_RECT_F body =
        D2D1::RectF(r.left, r.top, r.right - capW - 1.f * s, r.bottom);
    float sw = 1.1f * s;
    D2D1_RECT_F outline =
        D2D1::RectF(body.left + sw / 2, body.top + sw / 2, body.right - sw / 2,
                    body.bottom - sw / 2);
    g_brush->SetColor(WithAlpha(g_pal.fg, 0.45f * alpha));
    g_dc->DrawRoundedRectangle(D2D1::RoundedRect(outline, 3.f * s, 3.f * s),
                               g_brush, sw);
    float midY = (r.top + r.bottom) / 2;
    g_dc->FillRoundedRectangle(
        D2D1::RoundedRect(D2D1::RectF(body.right + 1.f * s, midY - h * 0.18f,
                                      r.right, midY + h * 0.18f),
                          1.f * s, 1.f * s),
        g_brush);

    float inset = 2.2f * s;
    D2D1_RECT_F inner = D2D1::RectF(body.left + inset, body.top + inset,
                                    body.right - inset, body.bottom - inset);
    float fillW = std::max(1.5f * s, (inner.right - inner.left) *
                                         Clamp01(fill01));
    g_brush->SetColor(WithAlpha(fill, alpha));
    g_dc->FillRoundedRectangle(
        D2D1::RoundedRect(D2D1::RectF(inner.left, inner.top,
                                      inner.left + fillW, inner.bottom),
                          1.5f * s, 1.5f * s),
        g_brush);

    if (!charging) {
        return;
    }
    float bw = body.right - body.left, bh = body.bottom - body.top;
    float bx = body.left, by = body.top;
    const float pts[][2] = {{0.58f, -0.10f}, {0.30f, 0.58f}, {0.49f, 0.58f},
                            {0.42f, 1.10f},  {0.72f, 0.40f}, {0.53f, 0.40f}};
    ID2D1PathGeometry* bolt = nullptr;
    if (FAILED(g_d2d->CreatePathGeometry(&bolt))) {
        return;
    }
    ID2D1GeometrySink* sink = nullptr;
    if (SUCCEEDED(bolt->Open(&sink))) {
        sink->BeginFigure(
            D2D1::Point2F(bx + pts[0][0] * bw, by + pts[0][1] * bh),
            D2D1_FIGURE_BEGIN_FILLED);
        for (int i = 1; i < 6; i++) {
            sink->AddLine(
                D2D1::Point2F(bx + pts[i][0] * bw, by + pts[i][1] * bh));
        }
        sink->EndFigure(D2D1_FIGURE_END_CLOSED);
        sink->Close();
        SafeRelease(sink);
        D2D1_COLOR_F bg = g_pal.bg;
        bg.a = 1.f;
        g_brush->SetColor(WithAlpha(bg, alpha));
        g_dc->DrawGeometry(bolt, g_brush, 1.6f * s);
        g_brush->SetColor(WithAlpha(g_pal.fg, alpha));
        g_dc->FillGeometry(bolt, g_brush);
    }
    SafeRelease(bolt);
}

std::wstring FormatTime(bool seconds, bool compact) {
    WCHAR buf[64] = {};
    PCWSTR fmt = nullptr;
    DWORD flags = 0;
    switch (g_s.clockFormat) {
        case ClockFormat::H12:
            fmt = compact   ? L"h:mm"
                  : seconds ? L"h:mm:ss tt"
                            : L"h:mm tt";
            break;
        case ClockFormat::H24:
            fmt = seconds && !compact ? L"HH:mm:ss" : L"HH:mm";
            break;
        default:
            flags = (seconds && !compact) ? 0 : TIME_NOSECONDS;
            if (compact) {
                flags |= TIME_NOTIMEMARKER;
            }
            break;
    }
    GetTimeFormatEx(LOCALE_NAME_USER_DEFAULT, flags, nullptr, fmt, buf,
                    ARRAYSIZE(buf));
    return buf;
}

std::wstring FormatDate() {
    WCHAR buf[128] = {};
    GetDateFormatEx(LOCALE_NAME_USER_DEFAULT, 0, nullptr, L"dddd, MMMM d", buf,
                    ARRAYSIZE(buf), nullptr);
    return buf;
}

std::wstring Greeting() {
    SYSTEMTIME st;
    GetLocalTime(&st);
    if (st.wHour >= 5 && st.wHour < 12) {
        return L"Good morning";
    }
    if (st.wHour >= 12 && st.wHour < 17) {
        return L"Good afternoon";
    }
    if (st.wHour >= 17 && st.wHour < 22) {
        return L"Good evening";
    }
    return L"Good night";
}

float EffectSeconds() {
    if (!g_effectActive) {
        return -1.f;
    }
    LARGE_INTEGER now;
    QueryPerformanceCounter(&now);
    float t = (float)(now.QuadPart - g_effectStart.QuadPart) /
              (float)g_qpcFreq.QuadPart;
    if (t >= kChargingEffectSeconds) {
        g_effectActive = false;
        return -1.f;
    }
    return t;
}

void DrawCompactContent(D2D1_RECT_F pill, float alpha) {
    if (alpha <= 0.004f) {
        return;
    }
    float s = g_scale;
    float h = pill.bottom - pill.top;
    float cy = (pill.top + pill.bottom) / 2;
    float pad = h / 2;

    if (g_s.clockCompact) {
        DrawTextIn(FormatTime(false, true), g_fmtCompact,
                   D2D1::RectF(pill.left + pad * 0.8f, cy - 10.f * s,
                               pill.right - pad, cy + 10.f * s),
                   WithAlpha(g_pal.fg, alpha), DWRITE_TEXT_ALIGNMENT_LEADING);
    }

    const BatteryState& b = g_battery;
    D2D1_COLOR_F status;
    if (b.hasBattery && b.charging) {
        status = kGreen;
    } else if (LowBatteryLevel(b) > 0) {
        status = kRed;
    } else {
        return;
    }
    if (g_s.batteryCompactPercent && b.percent >= 0) {
        DrawTextIn(std::to_wstring(b.percent) + L"%", g_fmtCompact,
                   D2D1::RectF(pill.left + pad, cy - 10.f * s,
                               pill.right - pad * 0.8f, cy + 10.f * s),
                   WithAlpha(status, alpha), DWRITE_TEXT_ALIGNMENT_TRAILING);
    } else if (g_s.batteryCompactIndicator) {
        float cx = pill.right - pad;
        float rad = 3.5f * s;
        g_brush->SetColor(WithAlpha(status, 0.25f * alpha));
        g_dc->FillEllipse(
            D2D1::Ellipse(D2D1::Point2F(cx, cy), rad * 1.9f, rad * 1.9f),
            g_brush);
        g_brush->SetColor(WithAlpha(status, alpha));
        g_dc->FillEllipse(D2D1::Ellipse(D2D1::Point2F(cx, cy), rad, rad),
                          g_brush);
    }
}

void DrawActivityContent(D2D1_RECT_F pill, float alpha) {
    if (alpha <= 0.004f) {
        return;
    }
    const Activity& act = g_drawnActivity;
    float s = g_scale;
    float AW = g_s.activityW * s;
    float cx = (pill.left + pill.right) / 2;
    float cy = (pill.top + pill.bottom) / 2;
    float lineH = 20.f * s;

    float zoom = g_reducedMotion ? 0.f : 0.08f * g_s.intensity / 50.f;
    if (zoom > 0.f) {
        float scale = 1.f - zoom * (1.f - alpha);
        g_dc->SetTransform(D2D1::Matrix3x2F::Scale(D2D1::SizeF(scale, scale),
                                                   D2D1::Point2F(cx, cy)));
    }

    float L = cx - AW / 2 + 15.f * s;
    float R = cx + AW / 2 - 16.f * s;
    float iconW = 23.f * s, iconH = 11.5f * s;
    float fill = act.percent < 0 ? 1.f : act.percent / 100.f;
    float t = act.chargingEffect ? EffectSeconds() : -1.f;
    if (t >= 0) {
        fill *= EaseOutCubic(t / 1.0f);  // Fills up over the first second.
    }
    DrawBatteryIcon(D2D1::RectF(L, cy - iconH / 2, L + iconW, cy + iconH / 2),
                    fill, act.charging, act.accent, alpha);

    float valueW = 52.f * s;
    DrawTextIn(act.title, g_fmtActTitle,
               D2D1::RectF(L + iconW + 10.f * s, cy - lineH / 2, R - valueW,
                           cy + lineH / 2),
               WithAlpha(g_pal.fg, alpha), DWRITE_TEXT_ALIGNMENT_LEADING);
    DrawTextIn(act.value, g_fmtActValue,
               D2D1::RectF(R - valueW, cy - lineH / 2, R, cy + lineH / 2),
               WithAlpha(act.accent, alpha), DWRITE_TEXT_ALIGNMENT_TRAILING);

    g_dc->SetTransform(D2D1::Matrix3x2F::Identity());
}

void DrawExpandedContent(D2D1_RECT_F pill, float alpha) {
    if (alpha <= 0.004f) {
        return;
    }
    float s = g_scale;
    float EW = g_s.expandedW * s, EH = g_s.expandedH * s;
    float cx = (pill.left + pill.right) / 2;
    float top = pill.top;

    // Content is laid out for the final size and revealed by the growing
    // shape, with an optional zoom from the top.
    float zoom = g_reducedMotion ? 0.f : 0.06f * g_s.intensity / 50.f;
    if (zoom > 0.f) {
        float scale = 1.f - zoom * (1.f - alpha);
        g_dc->SetTransform(D2D1::Matrix3x2F::Scale(D2D1::SizeF(scale, scale),
                                                   D2D1::Point2F(cx, top)));
    }

    float pad = 22.f * s;
    float L = cx - EW / 2 + pad, R = cx + EW / 2 - pad;
    float y0 = top + (IsAttached() ? 10.f : 12.f) * s;
    bool clock = g_s.clockEnabled;
    bool battery = g_s.batteryInPanel;
    const BatteryState& b = g_battery;

    if (clock) {
        float textR = battery ? R - 120.f * s : R;
        DrawTextIn(FormatTime(g_s.clockSeconds, false), g_fmtTime,
                   D2D1::RectF(L, y0, textR, y0 + 48.f * s),
                   WithAlpha(g_pal.fg, alpha), DWRITE_TEXT_ALIGNMENT_LEADING);
        if (g_s.clockDate) {
            DrawTextIn(FormatDate(), g_fmtDate,
                       D2D1::RectF(L + 1.f * s, y0 + 46.f * s, textR,
                                   y0 + 66.f * s),
                       WithAlpha(g_pal.fg2, alpha),
                       DWRITE_TEXT_ALIGNMENT_LEADING);
        }
    }

    if (battery) {
        // Right-aligned next to the clock, or left-aligned on its own.
        float iconW = 27.f * s, iconH = 13.5f * s;
        float iconY = y0 + 17.f * s;
        D2D1_RECT_F icon =
            clock ? D2D1::RectF(R - iconW, iconY, R, iconY + iconH)
                  : D2D1::RectF(L, iconY, L + iconW, iconY + iconH);
        DrawBatteryIcon(icon,
                        b.hasBattery && b.percent >= 0 ? b.percent / 100.f
                                                       : 1.f,
                        b.charging, BatteryFillColor(b), alpha);
        if (b.hasBattery && b.percent >= 0) {
            WCHAR pct[16];
            swprintf_s(pct, L"%d%%", b.percent);
            D2D1_RECT_F pr =
                clock ? D2D1::RectF(R - iconW - 80.f * s, iconY - 6.f * s,
                                    R - iconW - 7.f * s,
                                    iconY + iconH + 6.f * s)
                      : D2D1::RectF(L + iconW + 8.f * s, iconY - 6.f * s,
                                    L + iconW + 90.f * s,
                                    iconY + iconH + 6.f * s);
            DrawTextIn(pct, g_fmtPct, pr, WithAlpha(g_pal.fg, alpha),
                       clock ? DWRITE_TEXT_ALIGNMENT_TRAILING
                             : DWRITE_TEXT_ALIGNMENT_LEADING);
        }
        DrawTextIn(BatteryStatusText(b), g_fmtSmall,
                   clock ? D2D1::RectF(R - 160.f * s, y0 + 38.f * s, R,
                                       y0 + 56.f * s)
                         : D2D1::RectF(L, y0 + 38.f * s, R, y0 + 56.f * s),
                   WithAlpha(g_pal.fg2, alpha),
                   clock ? DWRITE_TEXT_ALIGNMENT_TRAILING
                         : DWRITE_TEXT_ALIGNMENT_LEADING);
    }

    if (!clock && !battery) {
        DrawTextIn(L"All panel modules are off. Turn them on in Settings.",
                   g_fmtSmall, D2D1::RectF(L, y0 + 18.f * s, R, y0 + 40.f * s),
                   WithAlpha(g_pal.fg2, alpha), DWRITE_TEXT_ALIGNMENT_CENTER);
    }

    // Footer.
    float footY = top + EH - 36.f * s;
    if (footY > y0 + 70.f * s) {
        g_brush->SetColor(WithAlpha(g_pal.fg, 0.10f * alpha));
        g_dc->FillRectangle(D2D1::RectF(L, footY, R, footY + 1.f * s),
                            g_brush);
        D2D1_RECT_F row = D2D1::RectF(L, footY + 6.f * s, R, footY + 28.f * s);
        if (clock && g_s.clockGreeting) {
            DrawTextIn(Greeting(), g_fmtSmall, row,
                       WithAlpha(g_pal.fg2, alpha),
                       DWRITE_TEXT_ALIGNMENT_LEADING);
        }
        if (g_toggleHotkey) {
            DrawTextIn(g_s.hotkey + L" to open or close", g_fmtSmall, row,
                       WithAlpha(g_pal.fg2, alpha * 0.8f),
                       DWRITE_TEXT_ALIGNMENT_TRAILING);
        }
    }

    g_dc->SetTransform(D2D1::Matrix3x2F::Identity());
}

// Redraws the offscreen shape mask only when the shape changed.
void UpdateMask(D2D1_RECT_F pill, float r) {
    if (!g_maskBmp) {
        return;
    }
    if (g_maskRadius == r && g_maskRect.left == pill.left &&
        g_maskRect.top == pill.top && g_maskRect.right == pill.right &&
        g_maskRect.bottom == pill.bottom) {
        return;
    }
    ID2D1Geometry* shape = BuildShape(pill, r, true);
    if (!shape) {
        return;
    }
    g_dc->SetTarget(g_maskBmp);
    g_dc->BeginDraw();
    g_dc->SetTransform(D2D1::Matrix3x2F::Identity());
    g_dc->Clear(D2D1::ColorF(0, 0, 0, 0));
    g_brush->SetColor(D2D1::ColorF(0, 0, 0, 1));
    g_dc->FillGeometry(shape, g_brush);
    HRESULT hr = g_dc->EndDraw();
    g_dc->SetTarget(g_targetBmp);
    SafeRelease(shape);
    if (SUCCEEDED(hr)) {
        g_maskRect = pill;
        g_maskRadius = r;
    }
}

void DrawEffect(ID2D1Effect* fx,
                float stdDev,
                D2D1_COLOR_F color,
                D2D1_POINT_2F offset) {
    if (!fx || !g_maskBmp || color.a <= 0.003f) {
        return;
    }
    fx->SetValue(D2D1_SHADOW_PROP_BLUR_STANDARD_DEVIATION, stdDev);
    fx->SetValue(D2D1_SHADOW_PROP_COLOR,
                 D2D1::Vector4F(color.r, color.g, color.b, color.a));
    ID2D1Image* out = nullptr;
    fx->GetOutput(&out);
    if (out) {
        g_dc->DrawImage(out, &offset);
        SafeRelease(out);
    }
}

// The visual window is click-through. Input goes to a separate invisible
// window that follows the island's current size. (A window region on the
// visual window would also clip the shadow and glow.)
void UpdateInputWindow(D2D1_RECT_F pill) {
    RECT rc{(LONG)std::floor(pill.left) - 1,
            IsAttached() ? 0 : (LONG)std::floor(pill.top) - 1,
            (LONG)std::ceil(pill.right) + 1,
            (LONG)std::ceil(pill.bottom) + 1};
    if (EqualRect(&rc, &g_hitRect) || !g_input) {
        return;
    }
    g_hitRect = rc;
    SetWindowPos(g_input, nullptr, g_windowPos.x + rc.left,
                 g_windowPos.y + rc.top, rc.right - rc.left,
                 rc.bottom - rc.top,
                 SWP_NOZORDER | SWP_NOACTIVATE | SWP_NOREDRAW);
}

void Render() {
    HWND hwnd = g_hwnd;
    if (!hwnd || !g_shown || !EnsureDevice()) {
        return;
    }
    if (g_frameWait && !g_frameReady) {
        WaitForSingleObjectEx(g_frameWait, 100, FALSE);
    }
    g_frameReady = false;

    D2D1_RECT_F pill = CurrentPillRect();
    float r = std::max(0.f, std::min({g_r.x, (pill.bottom - pill.top) / 2,
                                      (pill.right - pill.left) / 2}));
    float s = g_scale;
    UpdateInputWindow(pill);
    UpdateMask(pill, r);

    g_dc->BeginDraw();
    g_dc->SetTransform(D2D1::Matrix3x2F::Identity());
    g_dc->Clear(D2D1::ColorF(0, 0, 0, 0));

    float presence = Clamp01(g_presence.x);
    bool fadeLayer = presence < 0.999f;
    if (fadeLayer) {
        g_dc->PushLayer(
            D2D1::LayerParameters1(D2D1::InfiniteRect(), nullptr,
                                   D2D1_ANTIALIAS_MODE_PER_PRIMITIVE,
                                   D2D1::IdentityMatrix(), presence),
            nullptr);
    }

    // Shadow, glow and the charging pulse.
    float effectT = g_drawnActivity.chargingEffect && g_mode == Mode::Activity
                        ? EffectSeconds()
                        : -1.f;
    if (g_s.shadow) {
        DrawEffect(g_shadowFx, 7.f * s * (0.6f + g_s.shadowStrength / 125.f),
                   D2D1::ColorF(0, 0, 0, std::min(1.f, g_pal.shadowAlpha)),
                   D2D1::Point2F(0, 3.f * s));
    }
    if (g_s.glow) {
        DrawEffect(g_glowFx, g_s.glowSize * s / 2.f,
                   WithAlpha(g_pal.glow, 0.75f), D2D1::Point2F(0, 0));
    } else if (effectT >= 0) {
        // A soft green pulse while the battery fills up.
        float pulse = std::sin(Clamp01(effectT / kChargingEffectSeconds) * kPi);
        DrawEffect(g_glowFx, 9.f * s, WithAlpha(kGreen, std::min(1.f, 0.8f * pulse * g_s.intensity / 50.f)),
                   D2D1::Point2F(0, 0));
    }

    ID2D1Geometry* shape = BuildShape(pill, r, true);
    if (shape) {
        g_dc->FillGeometry(shape, BackgroundBrush(pill));
    }
    if (g_s.borderWidth > 0 && g_pal.border.a > 0.f) {
        float sw = g_s.borderWidth * s;
        D2D1_RECT_F rc =
            D2D1::RectF(pill.left + sw / 2, pill.top + sw / 2,
                        pill.right - sw / 2, pill.bottom - sw / 2);
        if (IsAttached()) {
            rc.top = pill.top;
        }
        ID2D1Geometry* stroke = BuildShape(rc, std::max(0.f, r - sw / 2),
                                           false);
        if (stroke) {
            g_brush->SetColor(g_pal.border);
            g_dc->DrawGeometry(stroke, g_brush, sw);
            SafeRelease(stroke);
        }
    }

    // Content is clipped to the island's exact shape. It becomes visible as
    // the shape grows, so it never spills outside a half-open island.
    float baseH = std::max(g_s.compactH, g_s.activityH) * s;
    float EH = g_s.expandedH * s;
    float expGate =
        EH > baseH ? SmoothStep((g_h.x - baseH) / (EH - baseH) * 1.25f - 0.25f)
                   : 1.f;
    float CW = g_s.compactW * s, AW = g_s.activityW * s;
    float actGate = AW > CW ? SmoothStep((g_w.x - CW) / (AW - CW)) : 1.f;
    float expA = Clamp01(g_expA.x) * expGate;
    float actA = Clamp01(g_actA.x) * actGate;
    float compactA = 1.f - std::max(Clamp01(g_expA.x), Clamp01(g_actA.x));

    if (shape) {
        g_dc->PushLayer(D2D1::LayerParameters1(D2D1::InfiniteRect(), shape),
                        nullptr);
    }
    DrawCompactContent(pill, compactA);
    DrawActivityContent(pill, actA);
    DrawExpandedContent(pill, expA);
    if (shape) {
        g_dc->PopLayer();
        SafeRelease(shape);
    }
    if (fadeLayer) {
        g_dc->PopLayer();
    }

    HRESULT hr = g_dc->EndDraw();
    if (hr == (HRESULT)D2DERR_RECREATE_TARGET) {
        Log(L"Direct2D target lost, recreating the device");
        DiscardDevice();
        return;
    }
    hr = g_swap->Present(1, 0);
    if (hr == DXGI_ERROR_DEVICE_REMOVED || hr == DXGI_ERROR_DEVICE_RESET) {
        Log(L"GPU device lost (0x%08X), recreating", hr);
        DiscardDevice();
    }
}

////////////////////////////////////////////////////////////////////////////////
// Clock timer: per second while seconds are shown, otherwise per minute, and
// only when a clock is visible.

void ArmClockTimer() {
    HWND hwnd = g_hwnd;
    bool panelClock = g_mode == Mode::Expanded && g_s.clockEnabled;
    bool compactClock = g_s.clockCompact;
    if (!g_shown || (!panelClock && !compactClock)) {
        KillTimer(hwnd, TIMER_CLOCK);
        return;
    }
    SYSTEMTIME st;
    GetLocalTime(&st);
    UINT ms = (panelClock && g_s.clockSeconds)
                  ? 1000 - st.wMilliseconds + 15
                  : (60 - st.wSecond) * 1000 - st.wMilliseconds + 30;
    SetTimer(hwnd, TIMER_CLOCK, ms, nullptr);
}

////////////////////////////////////////////////////////////////////////////////
// Auto-hide (fade out when idle)

void ResetIdle() {
    HWND hwnd = g_hwnd;
    KillTimer(hwnd, TIMER_IDLE);
    if (g_presence.target != 1.f) {
        g_presence.target = 1.f;
        StartAnimation();
    }
    if (g_s.autoHide && g_shown && g_mode == Mode::Compact && !g_hover) {
        SetTimer(hwnd, TIMER_IDLE, g_s.autoHideDelay * 1000, nullptr);
    }
}

////////////////////////////////////////////////////////////////////////////////
// Mode, activity queue and visibility

void SetMode(Mode mode) {
    if (g_mode != mode) {
        g_mode = mode;
        UpdateTargets();
        StartAnimation();
    }
    ArmClockTimer();
    ResetIdle();
}

void StartActivity(Activity act) {
    HWND hwnd = g_hwnd;
    bool alreadyShowing = g_mode == Mode::Activity;
    g_current = act;
    g_drawnActivity = act;
    SetTimer(hwnd, TIMER_ACTIVITY, act.durationMs, nullptr);
    if (act.chargingEffect) {
        QueryPerformanceCounter(&g_effectStart);
        g_effectActive = true;
        StartAnimation();
    }
    if (alreadyShowing) {
        // Cross-fade into the new activity.
        g_actA.x = std::min(g_actA.x, 0.35f);
        StartAnimation();
    }
    SetMode(Mode::Activity);
}

void NextActivity() {
    if (g_mode == Mode::Expanded) {
        return;
    }
    ULONGLONG now = GetTickCount64();
    std::erase_if(g_queue, [now](const Activity& a) {
        return now - a.queuedAt > 15000;
    });
    if (g_queue.empty()) {
        SetMode(Mode::Compact);
        return;
    }
    auto best = std::max_element(
        g_queue.begin(), g_queue.end(),
        [](const Activity& a, const Activity& b) {
            return a.priority < b.priority;
        });
    Activity act = *best;
    g_queue.erase(best);
    StartActivity(act);
}

void PushActivity(Activity act) {
    if (!g_shown) {
        return;  // Hidden (disabled, fullscreen, excluded app): drop it.
    }
    act.durationMs = act.durationMs ? act.durationMs : g_s.activityDuration;
    act.queuedAt = GetTickCount64();

    if (g_current && g_current->kind == act.kind &&
        g_mode == Mode::Activity) {
        // Same kind already on screen: update in place, restart timeout.
        g_current = act;
        g_drawnActivity = act;
        SetTimer(g_hwnd, TIMER_ACTIVITY, act.durationMs, nullptr);
        if (act.chargingEffect) {
            QueryPerformanceCounter(&g_effectStart);
            g_effectActive = true;
            StartAnimation();
        }
        RequestRender();
        return;
    }
    std::erase_if(g_queue, [&](const Activity& a) {
        return a.kind == act.kind;
    });

    if (g_mode == Mode::Expanded) {
        g_queue.push_back(act);  // Shown when the panel closes.
        return;
    }
    if (!g_current) {
        StartActivity(act);
        return;
    }
    if (act.priority > g_current->priority) {
        g_queue.push_back(*g_current);  // Preempted: resumes later.
        StartActivity(act);
    } else {
        g_queue.push_back(act);
    }
}

void Expand(bool pinned) {
    HWND hwnd = g_hwnd;
    KillTimer(hwnd, TIMER_HOVER);
    KillTimer(hwnd, TIMER_COLLAPSE);
    g_pinned = pinned;
    if (g_current) {
        // Pause the running activity; it resumes after the panel closes.
        KillTimer(hwnd, TIMER_ACTIVITY);
        Activity act = *g_current;
        act.queuedAt = GetTickCount64();
        act.chargingEffect = false;
        g_queue.insert(g_queue.begin(), act);
        g_current.reset();
    }
    if (pinned && GetForegroundWindow() != g_input) {
        // Being the foreground window lets us close on a click outside.
        // This works after a click on the island, a hotkey or the tray.
        HWND prev = GetForegroundWindow();
        if (SetForegroundWindow(g_input)) {
            g_prevForeground = prev;
        } else {
            g_pinned = false;  // Fall back to closing when the pointer leaves.
        }
    }
    SetMode(Mode::Expanded);
}

void Collapse() {
    HWND hwnd = g_hwnd;
    KillTimer(hwnd, TIMER_COLLAPSE);
    bool wasPinned = g_pinned;
    g_pinned = false;
    if (g_mode != Mode::Expanded) {
        return;
    }
    g_mode = Mode::Compact;
    UpdateTargets();
    StartAnimation();
    if (wasPinned && GetForegroundWindow() == g_input) {
        // Give the keyboard back to the window that had it.
        HWND prev = g_prevForeground;
        if (prev && IsWindow(prev) && IsWindowVisible(prev)) {
            SetForegroundWindow(prev);
        }
    }
    g_prevForeground = nullptr;
    NextActivity();
    ArmClockTimer();
}

void ResetState() {
    HWND hwnd = g_hwnd;
    for (UINT_PTR t : {TIMER_HOVER, TIMER_COLLAPSE, TIMER_ACTIVITY,
                       TIMER_CLOCK, TIMER_IDLE}) {
        KillTimer(hwnd, t);
    }
    g_current.reset();
    g_queue.clear();
    g_hover = false;
    g_pinned = false;
    g_effectActive = false;
    g_mode = Mode::Compact;
    g_presence.target = 1.f;
    UpdateTargets();
    SnapSprings();
    g_animating = false;
}

void UpdateVisibility() {
    HWND hwnd = g_hwnd;
    bool shouldShow = g_s.enabled && !g_fsHidden && !g_userHidden;
    if (shouldShow && !g_shown) {
        g_shown = true;
        SetRectEmpty(&g_hitRect);
        Render();
        ShowWindow(hwnd, SW_SHOWNOACTIVATE);
        SetWindowPos(hwnd, HWND_TOPMOST, 0, 0, 0, 0,
                     SWP_NOMOVE | SWP_NOSIZE | SWP_NOACTIVATE);
        ShowWindow(g_input, SW_SHOWNOACTIVATE);
        ArmClockTimer();
        ResetIdle();
    } else if (!shouldShow && g_shown) {
        g_shown = false;
        ResetState();
        ShowWindow(g_input, SW_HIDE);
        ShowWindow(hwnd, SW_HIDE);
    }
}

////////////////////////////////////////////////////////////////////////////////
// Fullscreen and excluded app detection. Event driven (foreground changes),
// plus a cheap coalesced check every 2 seconds that catches a window turning
// fullscreen after it was activated.

std::wstring ProcessNameOfWindow(HWND hwnd) {
    DWORD pid = 0;
    GetWindowThreadProcessId(hwnd, &pid);
    if (!pid) {
        return L"";
    }
    HANDLE proc = OpenProcess(PROCESS_QUERY_LIMITED_INFORMATION, FALSE, pid);
    if (!proc) {
        return L"";
    }
    WCHAR path[MAX_PATH];
    DWORD size = ARRAYSIZE(path);
    std::wstring name;
    if (QueryFullProcessImageNameW(proc, 0, path, &size)) {
        name = path;
        size_t slash = name.find_last_of(L"\\/");
        if (slash != std::wstring::npos) {
            name = name.substr(slash + 1);
        }
    }
    CloseHandle(proc);
    return ToLower(name);
}

bool IsShellWindow(HWND hwnd) {
    WCHAR cls[64] = {};
    GetClassNameW(hwnd, cls, ARRAYSIZE(cls));
    return wcscmp(cls, L"Progman") == 0 || wcscmp(cls, L"WorkerW") == 0 ||
           wcscmp(cls, L"Shell_TrayWnd") == 0 ||
           wcscmp(cls, L"Shell_SecondaryTrayWnd") == 0;
}

bool IsFullscreenActive() {
    QUERY_USER_NOTIFICATION_STATE state;
    if (SUCCEEDED(SHQueryUserNotificationState(&state)) &&
        (state == QUNS_RUNNING_D3D_FULL_SCREEN ||
         state == QUNS_PRESENTATION_MODE)) {
        return true;
    }
    HWND fg = GetForegroundWindow();
    if (!fg || fg == g_hwnd || fg == g_input) {
        return false;
    }
    fg = GetAncestor(fg, GA_ROOT);
    if (!fg || IsShellWindow(fg) || !IsWindowVisible(fg)) {
        return false;
    }
    DWORD pid = 0;
    GetWindowThreadProcessId(fg, &pid);
    if (pid == GetCurrentProcessId()) {
        return false;  // Our own settings window.
    }
    if (MonitorFromWindow(fg, MONITOR_DEFAULTTONULL) != g_monitor) {
        return false;
    }
    MONITORINFO mi{sizeof(mi)};
    RECT wr;
    if (!GetMonitorInfo(g_monitor, &mi) || !GetWindowRect(fg, &wr)) {
        return false;
    }
    bool covers = wr.left <= mi.rcMonitor.left && wr.top <= mi.rcMonitor.top &&
                  wr.right >= mi.rcMonitor.right &&
                  wr.bottom >= mi.rcMonitor.bottom;
    if (!covers) {
        return false;
    }
    // A maximized window with a title bar (e.g. with an auto-hide taskbar) is
    // not fullscreen.
    LONG style = GetWindowLongW(fg, GWL_STYLE);
    return (style & WS_CAPTION) != WS_CAPTION;
}

void CheckFullscreen() {
    bool hide = (g_s.hideInFullscreen && IsFullscreenActive()) || g_fgExcluded;
    if (hide != g_fsHidden) {
        g_fsHidden = hide;
        UpdateVisibility();
    }
}

void OnForegroundChanged(HWND fg) {
    g_fgExcluded = false;
    if (fg && fg != g_hwnd && fg != g_input && !g_s.excludedApps.empty()) {
        std::wstring name = ProcessNameOfWindow(fg);
        g_fgExcluded =
            !name.empty() &&
            std::find(g_s.excludedApps.begin(), g_s.excludedApps.end(),
                      name) != g_s.excludedApps.end();
    }
    if (g_s.monitorMode == MonitorMode::ActiveWindow && fg && fg != g_hwnd &&
        fg != g_input && !IsShellWindow(GetAncestor(fg, GA_ROOT))) {
        DWORD pid = 0;
        GetWindowThreadProcessId(fg, &pid);
        HMONITOR mon = MonitorFromWindow(fg, MONITOR_DEFAULTTONULL);
        if (pid != GetCurrentProcessId() && mon && mon != g_monitor) {
            g_activeMonitor = mon;
            Layout(true);
            RequestRender();
        }
    }
    CheckFullscreen();
    // Re-check shortly after, for apps that go fullscreen on launch.
    SetTimer(g_hwnd, TIMER_FSCHECK, 700, nullptr);
}

void CALLBACK WinEventProc(HWINEVENTHOOK, DWORD event, HWND hwnd, LONG, LONG,
                           DWORD, DWORD) {
    if (g_hwnd && event == EVENT_SYSTEM_FOREGROUND) {
        OnForegroundChanged(hwnd);
    }
}

void ArmFullscreenPoll() {
    HWND hwnd = g_hwnd;
    if (g_s.enabled && g_s.hideInFullscreen) {
        // Coalescable with a generous tolerance, so Windows can batch it
        // with other wakeups.
        SetCoalescableTimer(hwnd, TIMER_FSPOLL, 2000, nullptr, 1000);
    } else {
        KillTimer(hwnd, TIMER_FSPOLL);
    }
}

////////////////////////////////////////////////////////////////////////////////
// Power events

void OnPowerChanged(bool fromStatusChange) {
    BatteryState prev = g_battery;
    g_battery = ReadBattery();
    const BatteryState& b = g_battery;

    if (g_s.batteryActivities && b.hasBattery) {
        if (fromStatusChange && prev.acOnline != b.acOnline) {
            Activity act;
            act.kind = ActivityKind::Power;
            act.priority = 2;
            act.title = b.acOnline ? L"Charging" : L"On battery";
            act.percent = b.percent;
            act.charging = b.acOnline;
            act.chargingEffect = b.acOnline && g_s.chargingAnimation;
            act.accent = b.acOnline                 ? kGreen
                         : LowBatteryLevel(b) > 0   ? kRed
                                                    : g_pal.fg;
            if (b.percent >= 0) {
                act.value = std::to_wstring(b.percent) + L"%";
            }
            PushActivity(act);
        }
        int level = LowBatteryLevel(b);
        if (level > g_lowWarnLevel) {
            Activity act;
            act.kind = ActivityKind::Battery;
            act.priority = level == 2 ? 4 : 3;
            act.title = level == 2 ? L"Battery critically low" : L"Low battery";
            act.percent = b.percent;
            act.accent = kRed;
            act.value = std::to_wstring(b.percent) + L"%";
            act.durationMs = 5000;
            PushActivity(act);
        }
        g_lowWarnLevel = level;
    }
    RequestRender();
}

////////////////////////////////////////////////////////////////////////////////
// Hotkeys

bool RegisterHotkeyText(HWND hwnd, int id, const std::wstring& text) {
    UINT mods, vk;
    if (text.empty()) {
        return false;
    }
    if (!ParseHotkey(text, mods, vk)) {
        Log(L"Invalid shortcut: %ls", text.c_str());
        return false;
    }
    if (!RegisterHotKey(hwnd, id, mods | MOD_NOREPEAT, vk)) {
        Log(L"Shortcut %ls is in use by another app", text.c_str());
        return false;
    }
    return true;
}

void RegisterHotkeys() {
    HWND hwnd = g_hwnd;
    UnregisterHotKey(hwnd, HOTKEY_TOGGLE);
    UnregisterHotKey(hwnd, HOTKEY_VISIBILITY);
    g_toggleHotkey = RegisterHotkeyText(hwnd, HOTKEY_TOGGLE, g_s.hotkey);
    RegisterHotkeyText(hwnd, HOTKEY_VISIBILITY, g_s.visibilityHotkey);
}

////////////////////////////////////////////////////////////////////////////////
// Window procedure

bool PointInPill(POINT pt) {
    D2D1_RECT_F rc = CurrentPillRect();
    float slack = 2.f * g_scale;
    return pt.x >= rc.left - slack && pt.x <= rc.right + slack &&
           pt.y >= rc.top - slack && pt.y <= rc.bottom + slack;
}

bool HoverEnabled() {
    return g_s.trigger != ExpandTrigger::Click;
}

bool ClickEnabled() {
    return g_s.trigger != ExpandTrigger::Hover;
}

void OnHoverLeave(HWND hwnd) {
    if (!g_hover) {
        return;
    }
    g_hover = false;
    KillTimer(hwnd, TIMER_HOVER);
    if (g_mode == Mode::Expanded && !g_pinned) {
        SetTimer(hwnd, TIMER_COLLAPSE, std::max(1, g_s.collapseDelay),
                 nullptr);
    }
    ResetIdle();
}

// Converts a point in the input window to canvas (visual window) coordinates.
POINT ToCanvas(HWND input, LPARAM lp) {
    POINT pt{GET_X_LPARAM(lp), GET_Y_LPARAM(lp)};
    ClientToScreen(input, &pt);
    ScreenToClient(g_hwnd, &pt);
    return pt;
}

// Mouse, focus and keyboard. Timers live on the visual window.
LRESULT CALLBACK InputProc(HWND hwnd, UINT msg, WPARAM wp, LPARAM lp) {
    HWND main = g_hwnd;
    switch (msg) {
        case WM_MOUSEACTIVATE: {
            // Activate only when a click opens the panel, so hovering and
            // other clicks never steal focus.
            POINT pt;
            GetCursorPos(&pt);
            ScreenToClient(main, &pt);
            bool opens = (GetKeyState(VK_LBUTTON) & 0x8000) && ClickEnabled() &&
                         PointInPill(pt) &&
                         (g_mode != Mode::Expanded || !g_pinned);
            return opens ? MA_ACTIVATE : MA_NOACTIVATE;
        }

        case WM_MOUSEMOVE: {
            bool inside = PointInPill(ToCanvas(hwnd, lp));
            if (inside && !g_hover) {
                g_hover = true;
                KillTimer(main, TIMER_COLLAPSE);
                KillTimer(main, TIMER_IDLE);
                if (g_presence.target != 1.f) {
                    g_presence.target = 1.f;
                    StartAnimation();
                }
                if (g_mode != Mode::Expanded && HoverEnabled()) {
                    SetTimer(main, TIMER_HOVER, std::max(1, g_s.hoverDelay),
                             nullptr);
                }
            } else if (!inside && g_hover) {
                OnHoverLeave(main);
            }
            if (!g_trackingLeave) {
                TRACKMOUSEEVENT tme{sizeof(tme), TME_LEAVE, hwnd, 0};
                g_trackingLeave = TrackMouseEvent(&tme) != FALSE;
            }
            return 0;
        }

        case WM_MOUSELEAVE:
            g_trackingLeave = false;
            OnHoverLeave(main);
            return 0;

        case WM_LBUTTONUP: {
            if (!PointInPill(ToCanvas(hwnd, lp)) || !ClickEnabled()) {
                return 0;
            }
            if (g_mode != Mode::Expanded || !g_pinned) {
                // Opens the island, or turns a hover preview into an open
                // panel.
                Expand(true);
            } else {
                Collapse();
            }
            return 0;
        }

        case WM_RBUTTONUP: {
            if (g_contextMenuHandler && PointInPill(ToCanvas(hwnd, lp))) {
                POINT pt{GET_X_LPARAM(lp), GET_Y_LPARAM(lp)};
                ClientToScreen(hwnd, &pt);
                g_contextMenuHandler(pt);
            }
            return 0;
        }

        case WM_ACTIVATE:
            if (LOWORD(wp) == WA_INACTIVE) {
                // Click outside: close the open panel.
                if (g_pinned && g_mode == Mode::Expanded) {
                    g_prevForeground = nullptr;
                    Collapse();
                }
            }
            return 0;

        case WM_KEYDOWN:
            if (wp == VK_ESCAPE && g_mode == Mode::Expanded) {
                Collapse();
            }
            return 0;

        case WM_CLOSE:
            return 0;  // Destroyed with the visual window.
    }
    return DefWindowProcW(hwnd, msg, wp, lp);
}

LRESULT CALLBACK WndProc(HWND hwnd, UINT msg, WPARAM wp, LPARAM lp) {
    switch (msg) {
        case WM_HOTKEY:
            if (wp == HOTKEY_TOGGLE) {
                island::ToggleExpanded();
            } else if (wp == HOTKEY_VISIBILITY) {
                island::SetUserHidden(!g_userHidden);
            }
            return 0;

        case WM_TIMER:
            switch (wp) {
                case TIMER_HOVER:
                    KillTimer(hwnd, TIMER_HOVER);
                    if (g_hover && g_mode != Mode::Expanded) {
                        Expand(false);
                    }
                    break;
                case TIMER_COLLAPSE:
                    KillTimer(hwnd, TIMER_COLLAPSE);
                    if (!g_hover && !g_pinned) {
                        Collapse();
                    }
                    break;
                case TIMER_ACTIVITY:
                    KillTimer(hwnd, TIMER_ACTIVITY);
                    g_current.reset();
                    NextActivity();
                    break;
                case TIMER_CLOCK:
                    RequestRender();
                    ArmClockTimer();
                    break;
                case TIMER_IDLE:
                    KillTimer(hwnd, TIMER_IDLE);
                    if (g_s.autoHide && g_mode == Mode::Compact && !g_hover) {
                        g_presence.target = g_s.autoHideOpacity / 100.f;
                        StartAnimation();
                    }
                    break;
                case TIMER_FSCHECK:
                    KillTimer(hwnd, TIMER_FSCHECK);
                    CheckFullscreen();
                    break;
                case TIMER_FSPOLL:
                    CheckFullscreen();
                    break;
                case TIMER_LAYOUT:
                    KillTimer(hwnd, TIMER_LAYOUT);
                    Layout(true);
                    CheckFullscreen();
                    RequestRender();
                    break;
            }
            return 0;

        case WM_POWERBROADCAST:
            if (wp == PBT_APMPOWERSTATUSCHANGE) {
                OnPowerChanged(true);
            } else if (wp == PBT_POWERSETTINGCHANGE) {
                OnPowerChanged(false);
            } else if (wp == PBT_APMRESUMEAUTOMATIC) {
                SetTimer(hwnd, TIMER_LAYOUT, 500, nullptr);
            }
            return TRUE;

        case WM_DISPLAYCHANGE:
            // Debounce: several of these arrive when monitors change.
            SetTimer(hwnd, TIMER_LAYOUT, 300, nullptr);
            return 0;

        case WM_DPICHANGED:
            // We position and size the window ourselves.
            SetTimer(hwnd, TIMER_LAYOUT, 50, nullptr);
            return 0;

        case WM_SETTINGCHANGE:
            if (lp && wcscmp(reinterpret_cast<PCWSTR>(lp),
                             L"ImmersiveColorSet") == 0) {
                UpdatePalette();
                RequestRender();
            } else if (wp == SPI_SETCLIENTAREAANIMATION) {
                ApplySpringTuning();
            } else if (wp == SPI_SETWORKAREA) {
                SetTimer(hwnd, TIMER_LAYOUT, 300, nullptr);
            }
            return 0;

        case WM_DWMCOLORIZATIONCOLORCHANGED:
            UpdatePalette();
            RequestRender();
            return 0;

        case WM_CLOSE:
            // Closed only by island::Destroy.
            return 0;
    }
    return DefWindowProcW(hwnd, msg, wp, lp);
}

////////////////////////////////////////////////////////////////////////////////
// Animation tick

void AnimationTick() {
    LARGE_INTEGER now;
    QueryPerformanceCounter(&now);
    float dt = (float)(now.QuadPart - g_lastTick.QuadPart) /
               (float)g_qpcFreq.QuadPart;
    g_lastTick = now;
    dt = std::min(dt, 1.f / 30.f);

    bool moving = false;
    // Fixed substeps keep the springs stable at any refresh rate.
    const float maxStep = 1.f / 240.f;
    while (dt > 0) {
        float step = std::min(dt, maxStep);
        dt -= step;
        bool any = false;
        for (Spring* s : {&g_w, &g_h, &g_r, &g_expA, &g_actA, &g_presence}) {
            any |= s->Step(step);
        }
        moving = any;
    }
    if (EffectSeconds() >= 0) {
        moving = true;
    }
    Render();
    if (!moving) {
        g_animating = false;
    }
}

}  // namespace

////////////////////////////////////////////////////////////////////////////////
// Public interface

namespace island {

bool Create(HINSTANCE instance) {
    g_hinst = instance;
    QueryPerformanceFrequency(&g_qpcFreq);

    D2D1_FACTORY_OPTIONS opts{};
    if (FAILED(D2D1CreateFactory(D2D1_FACTORY_TYPE_SINGLE_THREADED,
                                 __uuidof(ID2D1Factory1), &opts,
                                 reinterpret_cast<void**>(&g_d2d)))) {
        Log(L"D2D1CreateFactory failed");
        return false;
    }
    if (FAILED(DWriteCreateFactory(DWRITE_FACTORY_TYPE_SHARED,
                                   __uuidof(IDWriteFactory),
                                   reinterpret_cast<IUnknown**>(&g_dw)))) {
        Log(L"DWriteCreateFactory failed");
        return false;
    }

    WNDCLASSEXW wc{sizeof(wc)};
    wc.lpfnWndProc = WndProc;
    wc.hInstance = instance;
    wc.hCursor = LoadCursor(nullptr, IDC_ARROW);
    wc.lpszClassName = kClassName;
    RegisterClassExW(&wc);
    wc.lpfnWndProc = InputProc;
    wc.lpszClassName = kInputClassName;
    RegisterClassExW(&wc);

    // Visual window: no redirection bitmap, so DirectComposition presents
    // the GPU swap chain directly. Layered + transparent makes the whole
    // canvas (shadow and glow included) click-through.
    g_hwnd = CreateWindowExW(
        WS_EX_NOREDIRECTIONBITMAP | WS_EX_LAYERED | WS_EX_TRANSPARENT |
            WS_EX_TOPMOST | WS_EX_TOOLWINDOW | WS_EX_NOACTIVATE,
        kClassName, L"IslandX", WS_POPUP, 0, 0, 1, 1, nullptr, nullptr,
        instance, nullptr);
    if (!g_hwnd) {
        Log(L"CreateWindowEx failed: %u", GetLastError());
        return false;
    }
    SetLayeredWindowAttributes(g_hwnd, 0, 255, LWA_ALPHA);

    // Input window: owned by the visual window, so it always stays above
    // it. It has no content of its own, so it is invisible.
    g_input = CreateWindowExW(
        WS_EX_NOREDIRECTIONBITMAP | WS_EX_TOPMOST | WS_EX_TOOLWINDOW,
        kInputClassName, L"IslandX", WS_POPUP, 0, 0, 1, 1, g_hwnd, nullptr,
        instance, nullptr);
    if (!g_input) {
        Log(L"Creating the input window failed: %u", GetLastError());
        return false;
    }

    BOOL on = TRUE;
    DwmSetWindowAttribute(g_hwnd, DWMWA_EXCLUDED_FROM_PEEK, &on, sizeof(on));
    DwmSetWindowAttribute(g_hwnd, DWMWA_TRANSITIONS_FORCEDISABLED, &on,
                          sizeof(on));

    g_powerNotify = RegisterPowerSettingNotification(
        g_hwnd, &kGuidBatteryPercentage, DEVICE_NOTIFY_WINDOW_HANDLE);
    g_battery = ReadBattery();

    g_fgHook = SetWinEventHook(
        EVENT_SYSTEM_FOREGROUND, EVENT_SYSTEM_FOREGROUND, nullptr,
        WinEventProc, 0, 0, WINEVENT_OUTOFCONTEXT | WINEVENT_SKIPOWNPROCESS);
    return true;
}

void Destroy() {
    if (g_fgHook) {
        UnhookWinEvent(g_fgHook);
        g_fgHook = nullptr;
    }
    if (g_powerNotify) {
        UnregisterPowerSettingNotification(g_powerNotify);
        g_powerNotify = nullptr;
    }
    if (g_hwnd) {
        UnregisterHotKey(g_hwnd, HOTKEY_TOGGLE);
        UnregisterHotKey(g_hwnd, HOTKEY_VISIBILITY);
    }
    DiscardDevice();
    ReleaseTextFormats();
    SafeRelease(g_dw);
    SafeRelease(g_d2d);
    if (g_hwnd) {
        DestroyWindow(g_hwnd);  // Also destroys the owned input window.
        g_hwnd = nullptr;
        g_input = nullptr;
    }
    UnregisterClassW(kClassName, g_hinst);
    UnregisterClassW(kInputClassName, g_hinst);
}

void Apply(const Settings& settings) {
    if (!g_hwnd) {
        return;
    }
    g_s = settings;
    UpdatePalette();
    ResetState();
    Layout(true);
    g_lowWarnLevel = LowBatteryLevel(g_battery);
    RegisterHotkeys();
    OnForegroundChanged(GetForegroundWindow());
    ArmFullscreenPoll();
    UpdateVisibility();
    ArmClockTimer();
    ResetIdle();
    Render();
}

bool IsExpanded() {
    return g_mode == Mode::Expanded;
}

void ToggleExpanded() {
    if (g_userHidden) {
        SetUserHidden(false);
    }
    if (!g_shown) {
        return;
    }
    if (g_mode == Mode::Expanded) {
        Collapse();
    } else {
        Expand(true);
    }
}

bool IsUserHidden() {
    return g_userHidden;
}

void SetUserHidden(bool hidden) {
    g_userHidden = hidden;
    UpdateVisibility();
}

void SetContextMenuHandler(void (*handler)(POINT)) {
    g_contextMenuHandler = handler;
}

int RunMessageLoop(const HANDLE* handles,
                   DWORD handleCount,
                   void (*onSignaled)(DWORD),
                   bool (*preTranslate)(MSG&)) {
    std::vector<HANDLE> waits(handles, handles + handleCount);
    // Set ISLANDX_TRACE=1 to log what wakes the loop, every 2 seconds.
    const bool trace = GetEnvironmentVariableW(L"ISLANDX_TRACE", nullptr, 0) > 0;
    ULONGLONG traceAt = GetTickCount64();
    int wakes = 0, ticks = 0, handleWakes = 0;
    std::vector<std::pair<UINT, int>> msgCounts;
    for (;;) {
        if (trace && GetTickCount64() - traceAt >= 2000) {
            if (wakes) {
                std::wstring detail;
                for (auto& [m, n] : msgCounts) {
                    WCHAR buf[32];
                    swprintf_s(buf, L" %04X:%d", m, n);
                    detail += buf;
                }
                Log(L"trace: %d wakes, %d frames, %d handle wakes, msgs%ls",
                    wakes, ticks, handleWakes, detail.c_str());
            }
            traceAt = GetTickCount64();
            wakes = ticks = handleWakes = 0;
            msgCounts.clear();
        }
        bool animating = g_animating && g_shown;
        bool waitFrame = animating && g_frameWait && !g_frameReady;
        waits.resize(handleCount);
        if (waitFrame) {
            waits.push_back(g_frameWait);
        }
        // Idle: sleep until a message or a handle. Animating: until the
        // swap chain can take the next frame (or right away if it can).
        DWORD timeout = !animating ? INFINITE : (waitFrame ? 100 : 0);
        DWORD r = MsgWaitForMultipleObjectsEx(
            (DWORD)waits.size(), waits.empty() ? nullptr : waits.data(),
            timeout, QS_ALLINPUT, MWMO_INPUTAVAILABLE);
        wakes++;
        if (r >= WAIT_OBJECT_0 && r < WAIT_OBJECT_0 + handleCount) {
            handleWakes++;
            if (onSignaled) {
                onSignaled(r - WAIT_OBJECT_0);
            }
        } else if (waitFrame && r == WAIT_OBJECT_0 + handleCount) {
            g_frameReady = true;
        }

        MSG msg;
        while (PeekMessageW(&msg, nullptr, 0, 0, PM_REMOVE)) {
            if (msg.message == WM_QUIT) {
                return (int)msg.wParam;
            }
            if (trace) {
                auto it = std::find_if(
                    msgCounts.begin(), msgCounts.end(),
                    [&](const auto& e) { return e.first == msg.message; });
                if (it == msgCounts.end()) {
                    msgCounts.push_back({msg.message, 1});
                } else {
                    it->second++;
                }
            }
            if (preTranslate && preTranslate(msg)) {
                continue;
            }
            TranslateMessage(&msg);
            DispatchMessageW(&msg);
        }

        if (g_animating && g_shown &&
            (g_frameReady || !g_frameWait || r == WAIT_TIMEOUT)) {
            AnimationTick();
            ticks++;
            if (!g_frameWait) {
                DwmFlush();
            }
        } else if (!g_shown) {
            g_animating = false;
        }
    }
}

}  // namespace island
