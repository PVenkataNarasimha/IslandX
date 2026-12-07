#pragma once

#ifndef NOMINMAX
#define NOMINMAX
#endif
#ifndef UNICODE
#define UNICODE
#endif
#ifndef _UNICODE
#define _UNICODE
#endif

#include <windows.h>

#include <string>
#include <vector>

template <class T>
void SafeRelease(T*& p) {
    if (p) {
        p->Release();
        p = nullptr;
    }
}

std::wstring ToLower(std::wstring s);
std::wstring Trim(const std::wstring& s);
std::vector<std::wstring> Split(const std::wstring& s, wchar_t sep);

// %LOCALAPPDATA%\IslandX, created on first use.
std::wstring AppDataDir();
std::wstring ExePath();

// Writes to the debugger and to %LOCALAPPDATA%\IslandX\islandx.log (which
// is cleared on every start).
void LogInit();
void Log(const wchar_t* fmt, ...);
