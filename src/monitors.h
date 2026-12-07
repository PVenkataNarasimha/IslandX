#pragma once

#include "common.h"

// Connected monitors in Windows enumeration order, with friendly names.
struct MonitorEntry {
    HMONITOR handle = nullptr;
    std::wstring device;  // GDI device name, e.g. \\.\DISPLAY1 (stable ID)
    std::wstring name;    // e.g. "HP 24mh" or "Built-in display"
    RECT rect{};          // Physical pixels.
    int refreshHz = 0;
    bool primary = false;
};

std::vector<MonitorEntry> EnumerateMonitors();

// "Built-in display - 1920 x 1080, 144 Hz (primary)"
std::wstring DescribeMonitor(const MonitorEntry& m);
