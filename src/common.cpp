#include "common.h"

#include <shlobj.h>

#include <cstdarg>
#include <cstdio>
#include <cwctype>

std::wstring ToLower(std::wstring s) {
    for (auto& c : s) {
        c = (wchar_t)towlower(c);
    }
    return s;
}

std::wstring Trim(const std::wstring& s) {
    size_t b = s.find_first_not_of(L" \t\r\n");
    if (b == std::wstring::npos) {
        return L"";
    }
    size_t e = s.find_last_not_of(L" \t\r\n");
    return s.substr(b, e - b + 1);
}

std::vector<std::wstring> Split(const std::wstring& s, wchar_t sep) {
    std::vector<std::wstring> out;
    size_t start = 0;
    while (start <= s.size()) {
        size_t pos = s.find(sep, start);
        if (pos == std::wstring::npos) {
            pos = s.size();
        }
        std::wstring part = Trim(s.substr(start, pos - start));
        if (!part.empty()) {
            out.push_back(part);
        }
        start = pos + 1;
    }
    return out;
}

std::wstring AppDataDir() {
    static std::wstring dir;
    if (!dir.empty()) {
        return dir;
    }
    PWSTR base = nullptr;
    if (SUCCEEDED(SHGetKnownFolderPath(FOLDERID_LocalAppData, KF_FLAG_CREATE,
                                       nullptr, &base))) {
        dir = std::wstring(base) + L"\\IslandX";
        CoTaskMemFree(base);
    } else {
        // Fall back to the folder next to the executable.
        std::wstring exe = ExePath();
        dir = exe.substr(0, exe.find_last_of(L'\\')) + L"\\data";
    }
    CreateDirectoryW(dir.c_str(), nullptr);
    return dir;
}

std::wstring ExePath() {
    std::wstring path(MAX_PATH, L'\0');
    for (;;) {
        DWORD n = GetModuleFileNameW(nullptr, path.data(), (DWORD)path.size());
        if (n == 0) {
            return L"";
        }
        if (n < path.size()) {
            path.resize(n);
            return path;
        }
        path.resize(path.size() * 2);
    }
}

namespace {
FILE* g_logFile;
}

void LogInit() {
    std::wstring path = AppDataDir() + L"\\islandx.log";
    g_logFile = _wfsopen(path.c_str(), L"w, ccs=UTF-8", _SH_DENYWR);
}

void Log(const wchar_t* fmt, ...) {
    wchar_t msg[1024];
    va_list args;
    va_start(args, fmt);
    _vsnwprintf_s(msg, _TRUNCATE, fmt, args);
    va_end(args);

    SYSTEMTIME st;
    GetLocalTime(&st);
    wchar_t line[1100];
    swprintf_s(line, L"%02d:%02d:%02d.%03d %ls\n", st.wHour, st.wMinute,
               st.wSecond, st.wMilliseconds, msg);
    OutputDebugStringW(line);
    if (g_logFile) {
        fputws(line, g_logFile);
        fflush(g_logFile);
    }
}
