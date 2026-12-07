#include "monitors.h"

#include <map>

namespace {

// Maps GDI device names (\\.\DISPLAY1) to monitor names, using the Display
// Configuration API (the names Windows shows in Display settings).
std::map<std::wstring, std::wstring> FriendlyNames() {
    std::map<std::wstring, std::wstring> names;
    UINT32 pathCount = 0, modeCount = 0;
    if (GetDisplayConfigBufferSizes(QDC_ONLY_ACTIVE_PATHS, &pathCount,
                                    &modeCount) != ERROR_SUCCESS) {
        return names;
    }
    std::vector<DISPLAYCONFIG_PATH_INFO> paths(pathCount);
    std::vector<DISPLAYCONFIG_MODE_INFO> modes(modeCount);
    if (QueryDisplayConfig(QDC_ONLY_ACTIVE_PATHS, &pathCount, paths.data(),
                           &modeCount, modes.data(),
                           nullptr) != ERROR_SUCCESS) {
        return names;
    }
    paths.resize(pathCount);
    for (const auto& path : paths) {
        DISPLAYCONFIG_SOURCE_DEVICE_NAME source{};
        source.header.type = DISPLAYCONFIG_DEVICE_INFO_GET_SOURCE_NAME;
        source.header.size = sizeof(source);
        source.header.adapterId = path.sourceInfo.adapterId;
        source.header.id = path.sourceInfo.id;
        if (DisplayConfigGetDeviceInfo(&source.header) != ERROR_SUCCESS) {
            continue;
        }
        DISPLAYCONFIG_TARGET_DEVICE_NAME target{};
        target.header.type = DISPLAYCONFIG_DEVICE_INFO_GET_TARGET_NAME;
        target.header.size = sizeof(target);
        target.header.adapterId = path.targetInfo.adapterId;
        target.header.id = path.targetInfo.id;
        std::wstring name;
        if (DisplayConfigGetDeviceInfo(&target.header) == ERROR_SUCCESS) {
            name = target.monitorFriendlyDeviceName;
        }
        auto tech = path.targetInfo.outputTechnology;
        bool internal =
            tech == DISPLAYCONFIG_OUTPUT_TECHNOLOGY_INTERNAL ||
            tech == DISPLAYCONFIG_OUTPUT_TECHNOLOGY_DISPLAYPORT_EMBEDDED ||
            tech == DISPLAYCONFIG_OUTPUT_TECHNOLOGY_UDI_EMBEDDED;
        if (internal) {
            name = L"Built-in display";
        }
        if (!name.empty()) {
            names[ToLower(source.viewGdiDeviceName)] = name;
        }
    }
    return names;
}

BOOL CALLBACK EnumProc(HMONITOR mon, HDC, LPRECT, LPARAM lp) {
    auto* list = reinterpret_cast<std::vector<MonitorEntry>*>(lp);
    MONITORINFOEXW mi{};
    mi.cbSize = sizeof(mi);
    if (!GetMonitorInfoW(mon, &mi)) {
        return TRUE;
    }
    MonitorEntry e;
    e.handle = mon;
    e.device = mi.szDevice;
    e.rect = mi.rcMonitor;
    e.primary = (mi.dwFlags & MONITORINFOF_PRIMARY) != 0;
    DEVMODEW dm{};
    dm.dmSize = sizeof(dm);
    if (EnumDisplaySettingsW(mi.szDevice, ENUM_CURRENT_SETTINGS, &dm)) {
        e.refreshHz = (int)dm.dmDisplayFrequency;
    }
    list->push_back(e);
    return TRUE;
}

}  // namespace

std::vector<MonitorEntry> EnumerateMonitors() {
    std::vector<MonitorEntry> list;
    EnumDisplayMonitors(nullptr, nullptr, EnumProc,
                        reinterpret_cast<LPARAM>(&list));
    auto names = FriendlyNames();
    for (size_t i = 0; i < list.size(); i++) {
        auto it = names.find(ToLower(list[i].device));
        list[i].name = it != names.end()
                           ? it->second
                           : L"Display " + std::to_wstring(i + 1);
    }
    return list;
}

std::wstring DescribeMonitor(const MonitorEntry& m) {
    WCHAR buf[256];
    swprintf_s(buf, L"%ls - %d x %d", m.name.c_str(),
               (int)(m.rect.right - m.rect.left),
               (int)(m.rect.bottom - m.rect.top));
    std::wstring s = buf;
    if (m.refreshHz > 1) {
        s += L", " + std::to_wstring(m.refreshHz) + L" Hz";
    }
    if (m.primary) {
        s += L" (primary)";
    }
    return s;
}
