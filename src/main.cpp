// IslandX - a Dynamic Island for Windows.
//
// main.cpp owns the application: single instance, tray icon and menu,
// settings (file + settings window, reloaded live when the file changes) and
// the message loop. The island itself lives in island.cpp.

#include "common.h"

#include <commctrl.h>
#include <shellapi.h>
#include <windowsx.h>

#include <string>

#include "island.h"
#include "resource.h"
#include "settings.h"
#include "settings_window.h"

namespace {

constexpr WCHAR kAppClass[] = L"IslandX_App";
constexpr WCHAR kMutexName[] = L"Local\\IslandX.SingleInstance";
constexpr UINT WM_APP_TRAY = WM_APP + 10;
constexpr UINT WM_APP_SHOW_SETTINGS = WM_APP + 11;
constexpr UINT kTrayId = 1;
constexpr UINT_PTR TIMER_RELOAD = 1;

enum : UINT {
    IDM_TOGGLE = 100,
    IDM_HIDE,
    IDM_SETTINGS,
    IDM_AUTOSTART,
    IDM_OPEN_FOLDER,
    IDM_EXIT,
};

HINSTANCE g_inst;
HWND g_app;
UINT g_taskbarCreated;
HICON g_trayIcon;
Settings g_settings;
std::wstring g_lastFileText;
HANDLE g_watch = INVALID_HANDLE_VALUE;

std::wstring ReadSettingsFileText() {
    HANDLE f = CreateFileW(SettingsFilePath().c_str(), GENERIC_READ,
                           FILE_SHARE_READ | FILE_SHARE_WRITE |
                               FILE_SHARE_DELETE,
                           nullptr, OPEN_EXISTING, 0, nullptr);
    if (f == INVALID_HANDLE_VALUE) {
        return L"";
    }
    std::string bytes;
    char buf[8192];
    DWORD read = 0;
    while (ReadFile(f, buf, sizeof(buf), &read, nullptr) && read) {
        bytes.append(buf, read);
    }
    CloseHandle(f);
    return std::wstring(bytes.begin(), bytes.end());
}

void ApplyValues(const ValueMap& values) {
    g_settings = ParseSettings(values);
    island::Apply(g_settings);
    g_lastFileText = ReadSettingsFileText();
}

void OnSettingsSaved(const ValueMap& values) {
    Log(L"Settings saved");
    ApplyValues(values);
}

// Called (debounced) when something in the settings folder changed.
void ReloadIfFileChanged() {
    std::wstring text = ReadSettingsFileText();
    if (text == g_lastFileText) {
        return;  // Our own save, the log file, or no real change.
    }
    Log(L"Settings file changed, reloading");
    ApplyValues(LoadValues());
}

////////////////////////////////////////////////////////////////////////////////
// Tray icon

void AddTrayIcon() {
    NOTIFYICONDATAW nid{sizeof(nid)};
    nid.hWnd = g_app;
    nid.uID = kTrayId;
    nid.uFlags = NIF_ICON | NIF_MESSAGE | NIF_TIP | NIF_SHOWTIP;
    nid.uCallbackMessage = WM_APP_TRAY;
    nid.hIcon = g_trayIcon;
    wcscpy_s(nid.szTip, L"IslandX");
    if (!Shell_NotifyIconW(NIM_ADD, &nid)) {
        // Already there (e.g. after Explorer restarted quickly).
        Shell_NotifyIconW(NIM_MODIFY, &nid);
    }
    nid.uVersion = NOTIFYICON_VERSION_4;
    Shell_NotifyIconW(NIM_SETVERSION, &nid);
}

void ShowTrayBalloon(PCWSTR title, PCWSTR text) {
    NOTIFYICONDATAW nid{sizeof(nid)};
    nid.hWnd = g_app;
    nid.uID = kTrayId;
    nid.uFlags = NIF_INFO;
    nid.dwInfoFlags = NIIF_INFO;
    wcscpy_s(nid.szInfoTitle, title);
    wcscpy_s(nid.szInfo, text);
    Shell_NotifyIconW(NIM_MODIFY, &nid);
}

void RemoveTrayIcon() {
    NOTIFYICONDATAW nid{sizeof(nid)};
    nid.hWnd = g_app;
    nid.uID = kTrayId;
    Shell_NotifyIconW(NIM_DELETE, &nid);
}

void OpenSettings() {
    ShowSettingsWindow(g_inst, OnSettingsSaved);
}

void ShowMenu(POINT pt) {
    HMENU menu = CreatePopupMenu();
    if (!menu) {
        return;
    }
    std::wstring toggle =
        island::IsExpanded() ? L"Close island" : L"Open island";
    if (!g_settings.hotkey.empty()) {
        toggle += L"\t" + g_settings.hotkey;
    }
    std::wstring hide =
        island::IsUserHidden() ? L"Show island" : L"Hide island";
    if (!g_settings.visibilityHotkey.empty()) {
        hide += L"\t" + g_settings.visibilityHotkey;
    }
    UINT toggleFlags = MF_STRING;
    if (!g_settings.enabled) {
        toggleFlags |= MF_GRAYED;
    }
    AppendMenuW(menu, toggleFlags, IDM_TOGGLE, toggle.c_str());
    AppendMenuW(menu, toggleFlags, IDM_HIDE, hide.c_str());
    AppendMenuW(menu, MF_SEPARATOR, 0, nullptr);
    AppendMenuW(menu, MF_STRING, IDM_SETTINGS, L"Settings...");
    AppendMenuW(menu,
                MF_STRING | (IsAutostartEnabled() ? MF_CHECKED : MF_UNCHECKED),
                IDM_AUTOSTART, L"Start with Windows");
    AppendMenuW(menu, MF_STRING, IDM_OPEN_FOLDER, L"Open settings folder");
    AppendMenuW(menu, MF_SEPARATOR, 0, nullptr);
    AppendMenuW(menu, MF_STRING, IDM_EXIT, L"Exit IslandX");
    SetMenuDefaultItem(menu, IDM_SETTINGS, FALSE);

    // Required so the menu closes when the user clicks elsewhere.
    SetForegroundWindow(g_app);
    UINT flags = TPM_RIGHTBUTTON | TPM_RETURNCMD | TPM_NONOTIFY;
    flags |= GetSystemMetrics(SM_MENUDROPALIGNMENT) ? TPM_RIGHTALIGN
                                                    : TPM_LEFTALIGN;
    UINT cmd = TrackPopupMenuEx(menu, flags, pt.x, pt.y, g_app, nullptr);
    PostMessageW(g_app, WM_NULL, 0, 0);
    DestroyMenu(menu);
    if (cmd) {
        PostMessageW(g_app, WM_COMMAND, cmd, 0);
    }
}

void OnContextMenuFromIsland(POINT pt) {
    ShowMenu(pt);
}

LRESULT CALLBACK AppWndProc(HWND hwnd, UINT msg, WPARAM wp, LPARAM lp) {
    if (msg == g_taskbarCreated && g_taskbarCreated) {
        AddTrayIcon();  // Explorer restarted.
        return 0;
    }
    switch (msg) {
        case WM_APP_TRAY:
            switch (LOWORD(lp)) {
                case NIN_SELECT:
                case NIN_KEYSELECT:
                    if (g_settings.enabled) {
                        island::ToggleExpanded();
                    } else {
                        OpenSettings();
                    }
                    break;
                case WM_CONTEXTMENU: {
                    POINT pt{GET_X_LPARAM(wp), GET_Y_LPARAM(wp)};
                    ShowMenu(pt);
                    break;
                }
            }
            return 0;

        case WM_APP_SHOW_SETTINGS:
            OpenSettings();
            return 0;

        case WM_COMMAND:
            switch (LOWORD(wp)) {
                case IDM_TOGGLE:
                    island::ToggleExpanded();
                    break;
                case IDM_HIDE:
                    island::SetUserHidden(!island::IsUserHidden());
                    break;
                case IDM_SETTINGS:
                    OpenSettings();
                    break;
                case IDM_AUTOSTART: {
                    bool enable = !IsAutostartEnabled();
                    if (!SetAutostart(enable)) {
                        MessageBoxW(nullptr,
                                    L"IslandX couldn't change the startup "
                                    L"setting.",
                                    L"IslandX", MB_OK | MB_ICONERROR);
                    }
                    break;
                }
                case IDM_OPEN_FOLDER:
                    ShellExecuteW(nullptr, L"open", AppDataDir().c_str(),
                                  nullptr, nullptr, SW_SHOWNORMAL);
                    break;
                case IDM_EXIT:
                    CloseSettingsWindow();
                    DestroyWindow(hwnd);
                    break;
            }
            return 0;

        case WM_TIMER:
            if (wp == TIMER_RELOAD) {
                KillTimer(hwnd, TIMER_RELOAD);
                ReloadIfFileChanged();
            }
            return 0;

        case WM_ENDSESSION:
            if (wp) {
                Log(L"Windows is shutting down");
            }
            return 0;

        case WM_DESTROY:
            RemoveTrayIcon();
            PostQuitMessage(0);
            return 0;
    }
    return DefWindowProcW(hwnd, msg, wp, lp);
}

void OnHandleSignaled(DWORD) {
    // The settings folder changed. Re-arm, then reload after a short pause
    // so editors that save in several steps are read once, complete.
    FindNextChangeNotification(g_watch);
    SetTimer(g_app, TIMER_RELOAD, 300, nullptr);
}

bool PreTranslate(MSG& msg) {
    return HandleSettingsDialogMessage(msg);
}

bool HasArg(PCWSTR cmdLine, PCWSTR arg) {
    int argc = 0;
    LPWSTR* argv = CommandLineToArgvW(cmdLine, &argc);
    bool found = false;
    for (int i = 1; argv && i < argc; i++) {
        if (_wcsicmp(argv[i], arg) == 0) {
            found = true;
        }
    }
    LocalFree(argv);
    return found;
}

}  // namespace

int WINAPI wWinMain(HINSTANCE instance, HINSTANCE, PWSTR, int) {
    g_inst = instance;
    // The manifest declares Per-Monitor V2; this covers a missing manifest.
    SetProcessDpiAwarenessContext(DPI_AWARENESS_CONTEXT_PER_MONITOR_AWARE_V2);

    PCWSTR cmdLine = GetCommandLineW();
    bool wantSettings = HasArg(cmdLine, L"--settings");

    // Single instance: a second start opens the running instance's settings.
    HANDLE mutex = CreateMutexW(nullptr, TRUE, kMutexName);
    if (mutex && GetLastError() == ERROR_ALREADY_EXISTS) {
        if (HWND other = FindWindowW(kAppClass, nullptr)) {
            DWORD pid = 0;
            GetWindowThreadProcessId(other, &pid);
            AllowSetForegroundWindow(pid);
            PostMessageW(other, WM_APP_SHOW_SETTINGS, 0, 0);
        }
        CloseHandle(mutex);
        return 0;
    }

    HRESULT coHr = CoInitializeEx(nullptr, COINIT_APARTMENTTHREADED);
    INITCOMMONCONTROLSEX icc{sizeof(icc), ICC_STANDARD_CLASSES |
                                              ICC_TAB_CLASSES |
                                              ICC_UPDOWN_CLASS |
                                              ICC_BAR_CLASSES};
    InitCommonControlsEx(&icc);
    LogInit();
    Log(L"IslandX starting: %ls", ExePath().c_str());

    bool fileExists = false;
    ValueMap values = LoadValues(&fileExists);
    if (!fileExists) {
        SaveValues(values);  // Creates a documented settings file.
    }

    WNDCLASSEXW wc{sizeof(wc)};
    wc.lpfnWndProc = AppWndProc;
    wc.hInstance = instance;
    wc.lpszClassName = kAppClass;
    RegisterClassExW(&wc);
    // A hidden top-level window (not message-only) so it receives the
    // TaskbarCreated broadcast.
    g_app = CreateWindowExW(WS_EX_TOOLWINDOW, kAppClass, L"IslandX", WS_POPUP,
                            0, 0, 0, 0, nullptr, nullptr, instance, nullptr);
    if (!g_app) {
        Log(L"Creating the app window failed: %u", GetLastError());
        return 1;
    }
    g_taskbarCreated = RegisterWindowMessageW(L"TaskbarCreated");
    ChangeWindowMessageFilterEx(g_app, g_taskbarCreated, MSGFLT_ALLOW,
                                nullptr);

    LoadIconMetric(instance, MAKEINTRESOURCEW(IDI_APP), LIM_SMALL,
                   &g_trayIcon);
    AddTrayIcon();

    if (!island::Create(instance)) {
        MessageBoxW(nullptr,
                    L"IslandX couldn't create its window. See islandx.log in "
                    L"%LOCALAPPDATA%\\IslandX for details.",
                    L"IslandX", MB_OK | MB_ICONERROR);
        DestroyWindow(g_app);
        return 1;
    }
    island::SetContextMenuHandler(OnContextMenuFromIsland);
    ApplyValues(values);

    g_watch = FindFirstChangeNotificationW(
        AppDataDir().c_str(), FALSE,
        FILE_NOTIFY_CHANGE_LAST_WRITE | FILE_NOTIFY_CHANGE_FILE_NAME);
    if (g_watch == INVALID_HANDLE_VALUE) {
        Log(L"Watching the settings folder failed: %u", GetLastError());
    }

    if (!fileExists) {
        ShowTrayBalloon(L"IslandX is running",
                        L"Hover over the island at the top of the screen, or "
                        L"right-click this icon for settings.");
    }
    if (wantSettings) {
        OpenSettings();
    }

    HANDLE handles[1] = {g_watch};
    DWORD handleCount = g_watch != INVALID_HANDLE_VALUE ? 1 : 0;
    int code = island::RunMessageLoop(handles, handleCount, OnHandleSignaled,
                                      PreTranslate);

    Log(L"IslandX exiting");
    if (g_watch != INVALID_HANDLE_VALUE) {
        FindCloseChangeNotification(g_watch);
    }
    island::Destroy();
    if (g_app && IsWindow(g_app)) {
        DestroyWindow(g_app);
    }
    if (g_trayIcon) {
        DestroyIcon(g_trayIcon);
    }
    if (SUCCEEDED(coHr)) {
        CoUninitialize();
    }
    if (mutex) {
        ReleaseMutex(mutex);
        CloseHandle(mutex);
    }
    return code;
}
