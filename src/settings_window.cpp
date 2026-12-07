#include "settings_window.h"

#include "resource.h"

#include <commctrl.h>
#include <commdlg.h>
#include <shellscalingapi.h>
#include <windowsx.h>

#include <algorithm>
#include <cmath>

namespace {

constexpr WCHAR kWindowClass[] = L"IslandX_Settings";
constexpr WCHAR kPageClass[] = L"IslandX_SettingsPage";

// Client size and spacing in DIPs.
constexpr int kClientW = 620;
constexpr int kClientH = 600;
constexpr int kMargin = 12;
constexpr int kRowH = 26;
constexpr int kRowGap = 8;
constexpr int kButtonW = 92;
constexpr int kButtonH = 28;
constexpr int kBottomBarH = kButtonH + 2 * kMargin;

enum : int {
    IDC_TAB = 100,
    IDC_RESET = 101,
    IDC_APPLY = 102,
    IDC_FIRST_FIELD = 1000,  // + index * 2 (+1 for a color button)
};

struct FieldUi {
    const Field* field;
    int page;
    HWND label = nullptr;
    HWND ctrl = nullptr;
    HWND spin = nullptr;
    HWND button = nullptr;
};

struct PageUi {
    HWND panel = nullptr;
    int contentH = 0;
    int scrollY = 0;
};

HINSTANCE g_inst;
HWND g_wnd;
HWND g_tab;
HWND g_tip;
HWND g_applyBtn;
HFONT g_font;
UINT g_dpi = 96;
std::vector<FieldUi> g_fields;
std::vector<PageUi> g_pages;
int g_currentPage;
bool g_populating;
bool g_dirty;
SettingsAppliedCallback g_onApplied;
COLORREF g_customColors[16];

int Scale(int v) {
    return MulDiv(v, (int)g_dpi, 96);
}

void SetDirty(bool dirty) {
    g_dirty = dirty;
    if (g_applyBtn) {
        EnableWindow(g_applyBtn, dirty);
    }
}

HWND MakeChild(HWND parent,
               PCWSTR cls,
               PCWSTR text,
               DWORD style,
               int x,
               int y,
               int w,
               int h,
               int id,
               DWORD exStyle = 0) {
    HWND hwnd = CreateWindowExW(
        exStyle, cls, text, WS_CHILD | WS_VISIBLE | style, x, y, w, h, parent,
        reinterpret_cast<HMENU>(static_cast<INT_PTR>(id)), g_inst, nullptr);
    if (hwnd) {
        SendMessageW(hwnd, WM_SETFONT, reinterpret_cast<WPARAM>(g_font),
                     FALSE);
    }
    return hwnd;
}

void AddTooltip(HWND tool, PCWSTR text) {
    if (!g_tip || !tool || !text || !*text) {
        return;
    }
    TOOLINFOW ti{sizeof(ti)};
    ti.uFlags = TTF_IDISHWND | TTF_SUBCLASS;
    ti.hwnd = g_wnd;
    ti.uId = reinterpret_cast<UINT_PTR>(tool);
    ti.lpszText = const_cast<PWSTR>(text);
    SendMessageW(g_tip, TTM_ADDTOOLW, 0, reinterpret_cast<LPARAM>(&ti));
}

std::wstring GetText(HWND hwnd) {
    int n = GetWindowTextLengthW(hwnd);
    std::wstring s(n + 1, L'\0');
    GetWindowTextW(hwnd, s.data(), n + 1);
    s.resize(n);
    return s;
}

////////////////////////////////////////////////////////////////////////////////
// Values <-> controls

void Populate(const ValueMap& values) {
    g_populating = true;
    for (auto& f : g_fields) {
        auto it = values.find(f.field->key);
        std::wstring v = it != values.end() ? it->second : L"";
        switch (f.field->type) {
            case FieldType::Bool:
                Button_SetCheck(f.ctrl, v == L"1" ? BST_CHECKED
                                                  : BST_UNCHECKED);
                break;
            case FieldType::Option: {
                int sel = 0;
                for (size_t i = 0; i < f.field->options.size(); i++) {
                    if (ToLower(f.field->options[i].value) == ToLower(v)) {
                        sel = (int)i;
                    }
                }
                ComboBox_SetCurSel(f.ctrl, sel);
                break;
            }
            default:
                SetWindowTextW(f.ctrl, v.c_str());
                break;
        }
    }
    g_populating = false;
}

ValueMap Collect() {
    ValueMap values;
    for (auto& f : g_fields) {
        const Field& d = *f.field;
        switch (d.type) {
            case FieldType::Bool:
                values[d.key] =
                    Button_GetCheck(f.ctrl) == BST_CHECKED ? L"1" : L"0";
                break;
            case FieldType::Int: {
                std::wstring t = Trim(GetText(f.ctrl));
                wchar_t* end = nullptr;
                long n = wcstol(t.c_str(), &end, 10);
                int v = (t.empty() || (end && *end)) ? d.def : (int)n;
                values[d.key] = std::to_wstring(std::clamp(v, d.lo, d.hi));
                break;
            }
            case FieldType::Option: {
                int sel = ComboBox_GetCurSel(f.ctrl);
                values[d.key] = sel >= 0 && sel < (int)d.options.size()
                                    ? d.options[sel].value
                                    : d.textDef;
                break;
            }
            default:
                values[d.key] = Trim(GetText(f.ctrl));
                break;
        }
    }
    return values;
}

bool ApplyChanges() {
    ValueMap values = Collect();
    std::wstring errors = ValidateValues(values);
    if (!errors.empty()) {
        MessageBoxW(g_wnd, (L"Please fix these settings:\n\n" + errors).c_str(),
                    L"IslandX Settings", MB_OK | MB_ICONWARNING);
        return false;
    }
    if (!SaveValues(values)) {
        MessageBoxW(g_wnd,
                    (L"IslandX couldn't save your settings to\n" +
                     SettingsFilePath() + L"\n\nSee islandx.log in that "
                                          L"folder for details.")
                        .c_str(),
                    L"IslandX Settings", MB_OK | MB_ICONERROR);
        return false;
    }
    Populate(values);  // Shows clamped numbers.
    SetDirty(false);
    if (g_onApplied) {
        g_onApplied(values);
    }
    return true;
}

////////////////////////////////////////////////////////////////////////////////
// Scrolling pages

void UpdateScrollBar(PageUi& page) {
    RECT rc;
    GetClientRect(page.panel, &rc);
    int viewH = rc.bottom - rc.top;
    page.scrollY = std::clamp(page.scrollY, 0,
                              std::max(0, page.contentH - viewH));
    SCROLLINFO si{sizeof(si)};
    si.fMask = SIF_RANGE | SIF_PAGE | SIF_POS | SIF_DISABLENOSCROLL;
    si.nMin = 0;
    si.nMax = std::max(0, page.contentH - 1);
    si.nPage = (UINT)viewH;
    si.nPos = page.scrollY;
    SetScrollInfo(page.panel, SB_VERT, &si, TRUE);
}

void ScrollPageTo(PageUi& page, int y) {
    RECT rc;
    GetClientRect(page.panel, &rc);
    int viewH = rc.bottom - rc.top;
    y = std::clamp(y, 0, std::max(0, page.contentH - viewH));
    int delta = page.scrollY - y;
    if (!delta) {
        return;
    }
    page.scrollY = y;
    ScrollWindowEx(page.panel, 0, delta, nullptr, nullptr, nullptr, nullptr,
                   SW_SCROLLCHILDREN | SW_INVALIDATE | SW_ERASE);
    SetScrollPos(page.panel, SB_VERT, y, TRUE);
}

PageUi* PageOfPanel(HWND panel) {
    for (auto& p : g_pages) {
        if (p.panel == panel) {
            return &p;
        }
    }
    return nullptr;
}

// Keeps the focused control visible when tabbing through a long page.
void EnsureFocusVisible() {
    HWND focus = GetFocus();
    if (!focus || g_currentPage >= (int)g_pages.size()) {
        return;
    }
    PageUi& page = g_pages[g_currentPage];
    if (!IsChild(page.panel, focus)) {
        return;
    }
    RECT fr, pr;
    GetWindowRect(focus, &fr);
    GetClientRect(page.panel, &pr);
    MapWindowPoints(nullptr, page.panel, reinterpret_cast<POINT*>(&fr), 2);
    int pad = Scale(kRowGap);
    if (fr.top < pad) {
        ScrollPageTo(page, page.scrollY + fr.top - pad);
    } else if (fr.bottom > pr.bottom - pad) {
        ScrollPageTo(page, page.scrollY + fr.bottom - pr.bottom + pad);
    }
}

LRESULT CALLBACK PageProc(HWND hwnd, UINT msg, WPARAM wp, LPARAM lp) {
    switch (msg) {
        case WM_VSCROLL: {
            PageUi* page = PageOfPanel(hwnd);
            if (!page) {
                break;
            }
            SCROLLINFO si{sizeof(si)};
            si.fMask = SIF_ALL;
            GetScrollInfo(hwnd, SB_VERT, &si);
            int y = page->scrollY;
            int line = Scale(kRowH + kRowGap);
            switch (LOWORD(wp)) {
                case SB_LINEUP:
                    y -= line;
                    break;
                case SB_LINEDOWN:
                    y += line;
                    break;
                case SB_PAGEUP:
                    y -= (int)si.nPage;
                    break;
                case SB_PAGEDOWN:
                    y += (int)si.nPage;
                    break;
                case SB_THUMBTRACK:
                case SB_THUMBPOSITION:
                    y = si.nTrackPos;
                    break;
                case SB_TOP:
                    y = 0;
                    break;
                case SB_BOTTOM:
                    y = page->contentH;
                    break;
            }
            ScrollPageTo(*page, y);
            return 0;
        }
        case WM_MOUSEWHEEL: {
            PageUi* page = PageOfPanel(hwnd);
            if (page) {
                int delta = GET_WHEEL_DELTA_WPARAM(wp);
                ScrollPageTo(*page, page->scrollY -
                                        MulDiv(delta, Scale(kRowH + kRowGap) * 3,
                                               WHEEL_DELTA));
            }
            return 0;
        }
        case WM_COMMAND:
        case WM_NOTIFY:
            return SendMessageW(g_wnd, msg, wp, lp);
        case WM_CTLCOLORSTATIC:
        case WM_CTLCOLORBTN: {
            HDC dc = reinterpret_cast<HDC>(wp);
            SetBkColor(dc, GetSysColor(COLOR_WINDOW));
            SetTextColor(dc, GetSysColor(COLOR_WINDOWTEXT));
            return reinterpret_cast<LRESULT>(GetSysColorBrush(COLOR_WINDOW));
        }
    }
    return DefWindowProcW(hwnd, msg, wp, lp);
}

////////////////////////////////////////////////////////////////////////////////
// Building the UI

void ShowPage(int index) {
    g_currentPage = index;
    for (size_t i = 0; i < g_pages.size(); i++) {
        ShowWindow(g_pages[i].panel, (int)i == index ? SW_SHOW : SW_HIDE);
    }
    TabCtrl_SetCurSel(g_tab, index);
}

void DestroyUi() {
    if (g_tip) {
        DestroyWindow(g_tip);
        g_tip = nullptr;
    }
    HWND child = GetWindow(g_wnd, GW_CHILD);
    while (child) {
        HWND next = GetWindow(child, GW_HWNDNEXT);
        DestroyWindow(child);
        child = next;
    }
    g_fields.clear();
    g_pages.clear();
    g_tab = nullptr;
    g_applyBtn = nullptr;
    if (g_font) {
        DeleteObject(g_font);
        g_font = nullptr;
    }
}

void BuildUi(const ValueMap& values) {
    DestroyUi();

    NONCLIENTMETRICSW ncm{sizeof(ncm)};
    SystemParametersInfoForDpi(SPI_GETNONCLIENTMETRICS, sizeof(ncm), &ncm, 0,
                               g_dpi);
    g_font = CreateFontIndirectW(&ncm.lfMessageFont);

    g_tip = CreateWindowExW(WS_EX_TOPMOST, TOOLTIPS_CLASSW, nullptr,
                            WS_POPUP | TTS_ALWAYSTIP | TTS_NOPREFIX,
                            CW_USEDEFAULT, CW_USEDEFAULT, CW_USEDEFAULT,
                            CW_USEDEFAULT, g_wnd, nullptr, g_inst, nullptr);
    if (g_tip) {
        SendMessageW(g_tip, TTM_SETMAXTIPWIDTH, 0, Scale(360));
        SendMessageW(g_tip, TTM_SETDELAYTIME, TTDT_AUTOPOP, 20000);
    }

    RECT client;
    GetClientRect(g_wnd, &client);
    int W = client.right, H = client.bottom;
    int m = Scale(kMargin);

    // Bottom bar.
    int by = H - m - Scale(kButtonH);
    int bw = Scale(kButtonW), bh = Scale(kButtonH);
    HWND reset = MakeChild(g_wnd, WC_BUTTONW, L"Reset to defaults",
                           WS_TABSTOP | BS_PUSHBUTTON, m, by, Scale(140), bh,
                           IDC_RESET);
    AddTooltip(reset,
               L"Fills in the default values. They are saved when you click "
               L"OK or Apply. \"Start with Windows\" keeps its current value.");
    int x = W - m - bw;
    g_applyBtn = MakeChild(g_wnd, WC_BUTTONW, L"&Apply",
                           WS_TABSTOP | BS_PUSHBUTTON, x, by, bw, bh,
                           IDC_APPLY);
    x -= bw + Scale(8);
    MakeChild(g_wnd, WC_BUTTONW, L"Cancel", WS_TABSTOP | BS_PUSHBUTTON, x, by,
              bw, bh, IDCANCEL);
    x -= bw + Scale(8);
    MakeChild(g_wnd, WC_BUTTONW, L"OK", WS_TABSTOP | BS_DEFPUSHBUTTON, x, by,
              bw, bh, IDOK);

    // Tabs. The pages sit on top of the tab control's display area.
    int tabH = H - Scale(kBottomBarH) - m;
    g_tab = MakeChild(g_wnd, WC_TABCONTROLW, L"",
                      WS_TABSTOP | WS_CLIPSIBLINGS, m, m, W - 2 * m, tabH,
                      IDC_TAB);
    const auto& schema = SettingsSchema();
    for (size_t i = 0; i < schema.size(); i++) {
        TCITEMW item{};
        item.mask = TCIF_TEXT;
        item.pszText = const_cast<PWSTR>(schema[i].title);
        TabCtrl_InsertItem(g_tab, (int)i, &item);
    }
    RECT disp{0, 0, W - 2 * m, tabH};
    TabCtrl_AdjustRect(g_tab, FALSE, &disp);
    OffsetRect(&disp, m, m);
    int panelW = disp.right - disp.left;
    int panelH = disp.bottom - disp.top;

    int fieldIndex = 0;
    for (size_t p = 0; p < schema.size(); p++) {
        PageUi page;
        page.panel = CreateWindowExW(
            WS_EX_CONTROLPARENT, kPageClass, L"",
            WS_CHILD | WS_VSCROLL | WS_CLIPCHILDREN, disp.left, disp.top,
            panelW, panelH, g_wnd, nullptr, g_inst, nullptr);
        SetWindowPos(page.panel, HWND_TOP, 0, 0, 0, 0,
                     SWP_NOMOVE | SWP_NOSIZE | SWP_NOACTIVATE);

        RECT pr;
        GetClientRect(page.panel, &pr);  // Excludes the scroll bar.
        int innerW = pr.right - Scale(2 * kMargin);
        int left = Scale(kMargin);
        int labelW = innerW * 50 / 100;
        int ctrlX = left + labelW + Scale(8);
        int ctrlW = left + innerW - ctrlX;
        int rowH = Scale(kRowH);
        int y = Scale(kMargin);

        for (auto& field : schema[p].fields) {
            FieldUi f;
            f.field = &field;
            f.page = (int)p;
            int id = IDC_FIRST_FIELD + fieldIndex * 2;
            switch (field.type) {
                case FieldType::Bool:
                    f.ctrl = MakeChild(page.panel, WC_BUTTONW, field.label,
                                       WS_TABSTOP | BS_AUTOCHECKBOX, left, y,
                                       innerW, rowH, id);
                    break;
                case FieldType::Int: {
                    f.label = MakeChild(page.panel, WC_STATICW, field.label,
                                        SS_LEFT | SS_CENTERIMAGE, left, y,
                                        labelW, rowH, -1);
                    int editW = std::min(ctrlW, Scale(110));
                    f.ctrl = MakeChild(page.panel, WC_EDITW, L"",
                                       WS_TABSTOP | ES_AUTOHSCROLL, ctrlX, y,
                                       editW, rowH, id, WS_EX_CLIENTEDGE);
                    f.spin = CreateWindowExW(
                        0, UPDOWN_CLASSW, nullptr,
                        WS_CHILD | WS_VISIBLE | UDS_SETBUDDYINT |
                            UDS_ALIGNRIGHT | UDS_ARROWKEYS | UDS_NOTHOUSANDS,
                        0, 0, 0, 0, page.panel, nullptr, g_inst, nullptr);
                    SendMessageW(f.spin, UDM_SETBUDDY,
                                 reinterpret_cast<WPARAM>(f.ctrl), 0);
                    SendMessageW(f.spin, UDM_SETRANGE32, field.lo, field.hi);
                    break;
                }
                case FieldType::Option: {
                    f.label = MakeChild(page.panel, WC_STATICW, field.label,
                                        SS_LEFT | SS_CENTERIMAGE, left, y,
                                        labelW, rowH, -1);
                    f.ctrl = MakeChild(page.panel, WC_COMBOBOXW, L"",
                                       WS_TABSTOP | WS_VSCROLL |
                                           CBS_DROPDOWNLIST,
                                       ctrlX, y, ctrlW, Scale(240), id);
                    for (auto& o : field.options) {
                        ComboBox_AddString(f.ctrl, o.label);
                    }
                    // Match the combo box's closed height to the rows.
                    SendMessageW(f.ctrl, CB_SETITEMHEIGHT, (WPARAM)-1,
                                 rowH - Scale(6));
                    break;
                }
                case FieldType::Text:
                case FieldType::Monitor:
                case FieldType::Color: {
                    f.label = MakeChild(page.panel, WC_STATICW, field.label,
                                        SS_LEFT | SS_CENTERIMAGE, left, y,
                                        labelW, rowH, -1);
                    int editW = field.type == FieldType::Color
                                    ? ctrlW - rowH - Scale(6)
                                    : ctrlW;
                    f.ctrl = MakeChild(page.panel, WC_EDITW, L"",
                                       WS_TABSTOP | ES_AUTOHSCROLL, ctrlX, y,
                                       editW, rowH, id, WS_EX_CLIENTEDGE);
                    if (field.type == FieldType::Color) {
                        f.button = MakeChild(
                            page.panel, WC_BUTTONW, L"\x2026",
                            WS_TABSTOP | BS_PUSHBUTTON,
                            ctrlX + editW + Scale(6), y, rowH, rowH, id + 1);
                        AddTooltip(f.button, L"Pick a color");
                    }
                    break;
                }
            }
            AddTooltip(f.label, field.help);
            AddTooltip(f.ctrl, field.help);
            g_fields.push_back(f);
            fieldIndex++;
            y += rowH + Scale(kRowGap);
        }
        page.contentH = y + Scale(kMargin - kRowGap);
        g_pages.push_back(page);
        UpdateScrollBar(g_pages.back());
    }

    Populate(values);
    ShowPage(std::min(g_currentPage, (int)g_pages.size() - 1));
    SetDirty(g_dirty);
}

void PickColor(FieldUi& f) {
    COLORREF initial = RGB(255, 255, 255);
    if (auto c = ParseColor(GetText(f.ctrl))) {
        initial = RGB((int)std::lround(c->r * 255), (int)std::lround(c->g * 255),
                      (int)std::lround(c->b * 255));
    }
    CHOOSECOLORW cc{sizeof(cc)};
    cc.hwndOwner = g_wnd;
    cc.rgbResult = initial;
    cc.lpCustColors = g_customColors;
    cc.Flags = CC_RGBINIT | CC_FULLOPEN | CC_ANYCOLOR;
    if (ChooseColorW(&cc)) {
        WCHAR buf[16];
        swprintf_s(buf, L"#%02X%02X%02X", GetRValue(cc.rgbResult),
                   GetGValue(cc.rgbResult), GetBValue(cc.rgbResult));
        SetWindowTextW(f.ctrl, buf);  // Marks the settings as changed.
    }
}

// Returns false if closing was cancelled.
bool ConfirmClose() {
    if (!g_dirty) {
        return true;
    }
    int r = MessageBoxW(g_wnd, L"Save your changes before closing?",
                        L"IslandX Settings",
                        MB_YESNOCANCEL | MB_ICONQUESTION);
    if (r == IDCANCEL) {
        return false;
    }
    return r == IDNO || ApplyChanges();
}

LRESULT CALLBACK WindowProc(HWND hwnd, UINT msg, WPARAM wp, LPARAM lp) {
    switch (msg) {
        case WM_NOTIFY: {
            auto* hdr = reinterpret_cast<NMHDR*>(lp);
            if (hdr->hwndFrom == g_tab && hdr->code == TCN_SELCHANGE) {
                ShowPage(TabCtrl_GetCurSel(g_tab));
            }
            return 0;
        }
        case WM_COMMAND: {
            int id = LOWORD(wp);
            int code = HIWORD(wp);
            switch (id) {
                case IDOK:
                    if (ApplyChanges()) {
                        DestroyWindow(hwnd);
                    }
                    return 0;
                case IDCANCEL:
                    // Esc or Cancel: discard changes.
                    DestroyWindow(hwnd);
                    return 0;
                case IDC_APPLY:
                    ApplyChanges();
                    return 0;
                case IDC_RESET: {
                    ValueMap defaults = DefaultValues();
                    ValueMap current = Collect();
                    // "Start with Windows" isn't an island setting.
                    defaults[L"app.startWithWindows"] =
                        current[L"app.startWithWindows"];
                    Populate(defaults);
                    SetDirty(true);
                    return 0;
                }
            }
            if (id >= IDC_FIRST_FIELD) {
                size_t index = (size_t)(id - IDC_FIRST_FIELD) / 2;
                bool isButton = (id - IDC_FIRST_FIELD) % 2 == 1;
                if (index < g_fields.size()) {
                    if (isButton && code == BN_CLICKED) {
                        PickColor(g_fields[index]);
                    } else if (!g_populating &&
                               (code == EN_CHANGE || code == BN_CLICKED ||
                                code == CBN_SELCHANGE)) {
                        SetDirty(true);
                    }
                }
            }
            return 0;
        }
        case WM_DPICHANGED: {
            ValueMap values = Collect();
            g_dpi = HIWORD(wp);
            auto* rc = reinterpret_cast<RECT*>(lp);
            SetWindowPos(hwnd, nullptr, rc->left, rc->top,
                         rc->right - rc->left, rc->bottom - rc->top,
                         SWP_NOZORDER | SWP_NOACTIVATE);
            BuildUi(values);
            return 0;
        }
        case WM_CTLCOLORSTATIC:
            return reinterpret_cast<LRESULT>(GetSysColorBrush(COLOR_BTNFACE));
        case WM_CLOSE:
            if (ConfirmClose()) {
                DestroyWindow(hwnd);
            }
            return 0;
        case WM_DESTROY:
            DestroyUi();
            g_wnd = nullptr;
            g_dirty = false;
            return 0;
    }
    return DefWindowProcW(hwnd, msg, wp, lp);
}

void RegisterClasses() {
    static bool done;
    if (done) {
        return;
    }
    done = true;
    WNDCLASSEXW wc{sizeof(wc)};
    wc.lpfnWndProc = WindowProc;
    wc.hInstance = g_inst;
    wc.hCursor = LoadCursor(nullptr, IDC_ARROW);
    wc.hbrBackground = GetSysColorBrush(COLOR_BTNFACE);
    wc.lpszClassName = kWindowClass;
    wc.hIcon = static_cast<HICON>(
        LoadImageW(g_inst, MAKEINTRESOURCEW(IDI_APP), IMAGE_ICON,
                   GetSystemMetrics(SM_CXICON), GetSystemMetrics(SM_CYICON),
                   LR_DEFAULTCOLOR));
    wc.hIconSm = static_cast<HICON>(
        LoadImageW(g_inst, MAKEINTRESOURCEW(IDI_APP), IMAGE_ICON,
                   GetSystemMetrics(SM_CXSMICON),
                   GetSystemMetrics(SM_CYSMICON), LR_DEFAULTCOLOR));
    RegisterClassExW(&wc);

    WNDCLASSEXW pc{sizeof(pc)};
    pc.lpfnWndProc = PageProc;
    pc.hInstance = g_inst;
    pc.hCursor = LoadCursor(nullptr, IDC_ARROW);
    pc.hbrBackground = GetSysColorBrush(COLOR_WINDOW);
    pc.lpszClassName = kPageClass;
    RegisterClassExW(&pc);
}

}  // namespace

void ShowSettingsWindow(HINSTANCE instance,
                        SettingsAppliedCallback onApplied) {
    g_onApplied = onApplied;
    if (g_wnd) {
        if (IsIconic(g_wnd)) {
            ShowWindow(g_wnd, SW_RESTORE);
        }
        SetForegroundWindow(g_wnd);
        return;
    }
    g_inst = instance;
    RegisterClasses();

    // Center on the monitor with the pointer.
    POINT pt;
    GetCursorPos(&pt);
    HMONITOR mon = MonitorFromPoint(pt, MONITOR_DEFAULTTOPRIMARY);
    MONITORINFO mi{sizeof(mi)};
    GetMonitorInfo(mon, &mi);
    UINT dpiX = 96, dpiY = 96;
    if (FAILED(GetDpiForMonitor(mon, MDT_EFFECTIVE_DPI, &dpiX, &dpiY))) {
        dpiX = GetDpiForSystem();
    }
    g_dpi = dpiX;

    DWORD style = WS_OVERLAPPED | WS_CAPTION | WS_SYSMENU | WS_MINIMIZEBOX |
                  WS_CLIPCHILDREN;
    DWORD exStyle = WS_EX_CONTROLPARENT;
    RECT rc{0, 0, Scale(kClientW), Scale(kClientH)};
    AdjustWindowRectExForDpi(&rc, style, FALSE, exStyle, g_dpi);
    int w = rc.right - rc.left, h = rc.bottom - rc.top;
    const RECT& work = mi.rcWork;
    int x = work.left + ((work.right - work.left) - w) / 2;
    int y = work.top + ((work.bottom - work.top) - h) / 2;

    g_wnd = CreateWindowExW(exStyle, kWindowClass, L"IslandX Settings", style,
                            x, y, w, h, nullptr, nullptr, g_inst, nullptr);
    if (!g_wnd) {
        Log(L"Creating the settings window failed: %u", GetLastError());
        return;
    }
    // The window may have landed on a monitor with another DPI.
    UINT actual = GetDpiForWindow(g_wnd);
    if (actual != g_dpi) {
        g_dpi = actual;
        RECT r2{0, 0, Scale(kClientW), Scale(kClientH)};
        AdjustWindowRectExForDpi(&r2, style, FALSE, exStyle, g_dpi);
        SetWindowPos(g_wnd, nullptr, 0, 0, r2.right - r2.left,
                     r2.bottom - r2.top,
                     SWP_NOMOVE | SWP_NOZORDER | SWP_NOACTIVATE);
    }
    g_currentPage = 0;
    g_dirty = false;
    BuildUi(LoadValues());
    ShowWindow(g_wnd, SW_SHOW);
    SetForegroundWindow(g_wnd);
}

bool IsSettingsWindowOpen() {
    return g_wnd != nullptr;
}

void CloseSettingsWindow() {
    if (g_wnd) {
        DestroyWindow(g_wnd);
    }
}

bool HandleSettingsDialogMessage(MSG& msg) {
    if (!g_wnd || (msg.hwnd != g_wnd && !IsChild(g_wnd, msg.hwnd))) {
        return false;
    }
    // The mouse wheel scrolls the page. It only changes a value (combo box,
    // number spinner) when that control has the keyboard focus, so scrolling
    // past a control never edits it by accident.
    if (msg.message == WM_MOUSEWHEEL && g_currentPage < (int)g_pages.size()) {
        HWND panel = g_pages[g_currentPage].panel;
        HWND focus = GetFocus();
        bool focusedTarget = focus && (msg.hwnd == focus ||
                                       GetParent(msg.hwnd) == focus ||
                                       GetWindow(msg.hwnd, GW_OWNER) == focus);
        if (msg.hwnd != panel && IsChild(panel, msg.hwnd) && !focusedTarget) {
            SendMessageW(panel, WM_MOUSEWHEEL, msg.wParam, msg.lParam);
            return true;
        }
    }
    // Ctrl+Tab and Ctrl+Shift+Tab switch pages.
    if (msg.message == WM_KEYDOWN && msg.wParam == VK_TAB &&
        (GetKeyState(VK_CONTROL) & 0x8000)) {
        int count = (int)g_pages.size();
        int step = (GetKeyState(VK_SHIFT) & 0x8000) ? count - 1 : 1;
        ShowPage((g_currentPage + step) % count);
        return true;
    }
    if (IsDialogMessageW(g_wnd, &msg)) {
        if (msg.message == WM_KEYDOWN && msg.wParam == VK_TAB) {
            EnsureFocusVisible();
        }
        return true;
    }
    return false;
}
