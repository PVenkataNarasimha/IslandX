#include "settings.h"

#include <algorithm>
#include <cwctype>

namespace {

Field Bool(const wchar_t* key, const wchar_t* label, bool def,
           const wchar_t* help = L"") {
    Field f;
    f.key = key;
    f.type = FieldType::Bool;
    f.label = label;
    f.def = def ? 1 : 0;
    f.help = help;
    return f;
}

Field Int(const wchar_t* key, const wchar_t* label, int def, int lo, int hi,
          const wchar_t* help = L"") {
    Field f;
    f.key = key;
    f.type = FieldType::Int;
    f.label = label;
    f.def = def;
    f.lo = lo;
    f.hi = hi;
    f.help = help;
    return f;
}

Field Opt(const wchar_t* key, const wchar_t* label, const wchar_t* def,
          std::vector<FieldOption> options, const wchar_t* help = L"") {
    Field f;
    f.key = key;
    f.type = FieldType::Option;
    f.label = label;
    f.textDef = def;
    f.options = std::move(options);
    f.help = help;
    return f;
}

Field Text(const wchar_t* key, const wchar_t* label, const wchar_t* def,
           const wchar_t* help = L"") {
    Field f;
    f.key = key;
    f.type = FieldType::Text;
    f.label = label;
    f.textDef = def;
    f.help = help;
    return f;
}

Field MonitorChoice(const wchar_t* key, const wchar_t* label,
                    const wchar_t* help = L"") {
    Field f;
    f.key = key;
    f.type = FieldType::Monitor;
    f.label = label;
    f.textDef = L"primary";
    f.help = help;
    return f;
}

Field Color(const wchar_t* key, const wchar_t* label,
            const wchar_t* help = L"") {
    Field f;
    f.key = key;
    f.type = FieldType::Color;
    f.label = label;
    f.help = help;
    return f;
}

constexpr wchar_t kAutostartKey[] = L"app.startWithWindows";
constexpr wchar_t kRunKey[] =
    L"Software\\Microsoft\\Windows\\CurrentVersion\\Run";
constexpr wchar_t kRunValue[] = L"IslandX";

std::vector<SettingsPage> BuildSchema() {
    std::vector<SettingsPage> pages;

    pages.push_back(
        {L"General",
         {
             Bool(kAutostartKey, L"Start IslandX when I sign in to Windows",
                  false),
             Bool(L"general.enabled", L"Show the island", true,
                  L"Turn off to hide the island while keeping IslandX in the "
                  L"tray."),
             Opt(L"general.position", L"Position", L"center",
                 {{L"center", L"Top center"},
                  {L"left", L"Top left"},
                  {L"right", L"Top right"}}),
             Int(L"general.offsetX", L"Horizontal offset (DIPs)", 0, -4000,
                 4000,
                 L"Moves the island right (positive) or left (negative) from "
                 L"its position."),
             Int(L"general.offsetY", L"Distance from the top edge (DIPs)", 8,
                 0, 400,
                 L"The macOS notch style ignores this, because it is attached "
                 L"to the edge."),
             MonitorChoice(
                 L"general.monitor", L"Monitor",
                 L"Primary, the monitor of the window you're using, or a "
                 L"specific display. If the chosen display is disconnected, "
                 L"the island moves to the primary monitor."),
             Bool(L"general.allowDrag", L"Drag the island to move it", false,
                  L"Hold the left mouse button on the compact island and "
                  L"drag. The new position is saved. It snaps to the center; "
                  L"the notch style moves horizontally only."),
             Opt(L"general.expandOn", L"Expand on", L"hoverAndClick",
                 {{L"hoverAndClick", L"Hover to preview, click to open"},
                  {L"click", L"Click only"},
                  {L"hover", L"Hover only"}}),
             Int(L"general.hoverDelay", L"Hover delay (ms)", 180, 0, 3000),
             Int(L"general.collapseDelay",
                 L"Collapse delay after the pointer leaves (ms)", 450, 0,
                 5000),
             Int(L"general.activityDuration",
                 L"How long activities stay on screen (ms)", 3000, 800,
                 30000),
             Text(L"general.hotkey", L"Open/close shortcut", L"Ctrl+Alt+I",
                  L"Ctrl, Alt, Shift and Win plus A-Z, 0-9, F1-F24 or Space. "
                  L"Leave empty for none."),
             Text(L"general.visibilityHotkey", L"Show/hide shortcut",
                  L"Ctrl+Alt+Shift+I",
                  L"Hides the island until you press it again. Leave empty "
                  L"for none."),
             Bool(L"general.autoHide", L"Fade out when idle", false,
                  L"The compact island fades out after a while with nothing "
                  L"to show."),
             Int(L"general.autoHideDelay",
                 L"Idle time before fading out (seconds)", 5, 1, 600),
             Int(L"general.autoHideOpacity", L"Opacity when faded out (%)",
                 15, 0, 100,
                 L"0 makes it invisible. Hovering over its spot still brings "
                 L"it back."),
             Bool(L"general.hideInFullscreen",
                  L"Hide during fullscreen games and videos", true),
             Text(L"general.excludedApps",
                  L"Hide while these apps are in front", L"",
                  L"File names separated by semicolons, for example "
                  L"game.exe;obs64.exe"),
         }});

    pages.push_back(
        {L"Appearance",
         {
             Opt(L"appearance.style", L"Style", L"dynamicIsland",
                 {{L"dynamicIsland", L"iPhone Dynamic Island"},
                  {L"notch", L"macOS notch (attached to the top)"},
                  {L"floatingPill", L"Floating pill (translucent)"},
                  {L"windows11", L"Windows 11 (small corners)"}}),
             Opt(L"appearance.theme", L"Theme", L"dark",
                 {{L"dark", L"Dark"},
                  {L"light", L"Light"},
                  {L"auto", L"Follow the Windows app theme"}}),
             Int(L"appearance.compactWidth", L"Compact width (DIPs)", 128, 60,
                 600),
             Int(L"appearance.compactHeight", L"Compact height (DIPs)", 34,
                 20, 80),
             Int(L"appearance.expandedWidth", L"Expanded width (DIPs)", 400,
                 280, 900),
             Int(L"appearance.expandedHeight", L"Expanded height (DIPs)", 140,
                 100, 600),
             Int(L"appearance.activityWidth", L"Activity width (DIPs)", 290,
                 160, 700),
             Int(L"appearance.activityHeight", L"Activity height (DIPs)", 36,
                 24, 90),
             Int(L"appearance.cornerRadius",
                 L"Expanded corner radius (DIPs, 0 = style default)", 0, 0,
                 120),
             Int(L"appearance.opacity", L"Background opacity (%)", 100, 10,
                 100, L"Text and icons stay fully opaque."),
             Color(L"appearance.backgroundColor", L"Background color",
                   L"#RRGGBB, #AARRGGBB or R,G,B. Empty = the style and theme "
                   L"default."),
             Color(L"appearance.gradientColor", L"Gradient end color",
                   L"A second background color for a gradient. Empty = solid "
                   L"background."),
             Opt(L"appearance.gradientDirection", L"Gradient direction",
                 L"vertical",
                 {{L"vertical", L"Top to bottom"},
                  {L"horizontal", L"Left to right"},
                  {L"diagonal", L"Diagonal"}}),
             Color(L"appearance.textColor", L"Text color",
                   L"Empty = theme default."),
             Color(L"appearance.accentColor", L"Accent color",
                   L"Used for the glow. Empty = Windows accent color."),
             Color(L"appearance.borderColor", L"Border color",
                   L"Empty = style default."),
             Int(L"appearance.borderWidth",
                 L"Border thickness (DIPs, 0 = none)", 1, 0, 6),
             Bool(L"appearance.shadow", L"Shadow", true),
             Int(L"appearance.shadowStrength", L"Shadow strength (%)", 60, 0,
                 100),
             Bool(L"appearance.glow", L"Glow", false,
                  L"A soft colored glow around the island."),
             Color(L"appearance.glowColor", L"Glow color",
                   L"Empty = accent color."),
             Int(L"appearance.glowSize", L"Glow size (DIPs)", 12, 2, 40),
             Text(L"appearance.font", L"Font", L"",
                  L"A font family name, for example Segoe UI or Bahnschrift. "
                  L"Empty = Segoe UI Variable."),
         }});

    pages.push_back(
        {L"Animation",
         {
             Opt(L"animation.speed", L"Animation speed", L"normal",
                 {{L"slow", L"Slow"}, {L"normal", L"Normal"}, {L"fast",
                                                                L"Fast"}}),
             Int(L"animation.bounce", L"Spring bounce (0-100)", 45, 0, 100,
                 L"0 = no overshoot. Higher values make the island bounce "
                 L"more."),
             Opt(L"animation.motion", L"Motion", L"system",
                 {{L"system", L"Follow the Windows animation setting"},
                  {L"full", L"Full animations"},
                  {L"reduced", L"Reduced motion"}},
                 L"Reduced motion: no bounce or zoom, quick transitions."),
             Int(L"animation.intensity", L"Animation intensity (0-100)", 50,
                 0, 100,
                 L"How much content zooms in, how far the island grows "
                 L"under the pointer, and how bright the charging pulse is. "
                 L"0 = fades only."),
         }});

    pages.push_back(
        {L"Battery",
         {
             Bool(L"battery.enabled", L"Battery activities", true,
                  L"Charger connected/disconnected and low battery "
                  L"activities."),
             Bool(L"battery.showInPanel", L"Show battery in the expanded island",
                  true),
             Bool(L"battery.compactIndicator",
                  L"Status dot in the compact island", true,
                  L"Green while charging, red on low battery."),
             Bool(L"battery.compactPercent",
                  L"Percentage in the compact island", false,
                  L"Shows the percentage instead of the dot while charging or "
                  L"low."),
             Bool(L"battery.chargingAnimation", L"Charging animation", true,
                  L"The battery fills up and the island glows green when you "
                  L"plug in the charger."),
             Int(L"battery.lowThreshold", L"Low battery warning at (%)", 20, 5,
                 50),
             Int(L"battery.criticalThreshold",
                 L"Critical battery warning at (%)", 10, 1, 30),
         }});

    pages.push_back(
        {L"Clock",
         {
             Bool(L"clock.enabled", L"Clock and date in the expanded island",
                  true),
             Opt(L"clock.format", L"Time format", L"system",
                 {{L"system", L"Windows setting"},
                  {L"h12", L"12-hour"},
                  {L"h24", L"24-hour"}}),
             Bool(L"clock.showSeconds", L"Show seconds in the expanded island",
                  false),
             Bool(L"clock.showDate", L"Show the date", true),
             Bool(L"clock.showGreeting", L"Show a greeting", true),
             Bool(L"clock.compactClock", L"Show the time in the compact island",
                  false),
         }});

    return pages;
}

bool IsAppKey(const std::wstring& key) {
    return key.rfind(L"app.", 0) == 0;
}

std::wstring DefaultText(const Field& f) {
    switch (f.type) {
        case FieldType::Bool:
            return f.def ? L"1" : L"0";
        case FieldType::Int:
            return std::to_wstring(f.def);
        default:
            return f.textDef;
    }
}

bool TextToBool(const std::wstring& v, bool def) {
    std::wstring t = ToLower(Trim(v));
    if (t == L"1" || t == L"true" || t == L"yes" || t == L"on") {
        return true;
    }
    if (t == L"0" || t == L"false" || t == L"no" || t == L"off") {
        return false;
    }
    return def;
}

// Brings any stored text into the field's valid form.
std::wstring Normalize(const Field& f, const std::wstring& raw) {
    std::wstring v = Trim(raw);
    switch (f.type) {
        case FieldType::Bool:
            return TextToBool(v, f.def != 0) ? L"1" : L"0";
        case FieldType::Int: {
            wchar_t* end = nullptr;
            long n = wcstol(v.c_str(), &end, 10);
            if (v.empty() || !end || *end) {
                return DefaultText(f);
            }
            return std::to_wstring(std::clamp((int)n, f.lo, f.hi));
        }
        case FieldType::Monitor:
            if (v.empty() || v == L"0") {
                return L"primary";
            }
            return ToLower(v) == L"active" || ToLower(v) == L"primary"
                       ? ToLower(v)
                       : v;
        case FieldType::Option: {
            std::wstring lower = ToLower(v);
            for (auto& o : f.options) {
                if (ToLower(o.value) == lower) {
                    return o.value;
                }
            }
            return f.textDef;
        }
        default:
            return v;
    }
}

std::string ToUtf8(const std::wstring& s) {
    if (s.empty()) {
        return {};
    }
    int n = WideCharToMultiByte(CP_UTF8, 0, s.data(), (int)s.size(), nullptr,
                                0, nullptr, nullptr);
    std::string out(n, '\0');
    WideCharToMultiByte(CP_UTF8, 0, s.data(), (int)s.size(), out.data(), n,
                        nullptr, nullptr);
    return out;
}

// Reads the file as UTF-8 (with or without BOM) or UTF-16LE (with BOM).
bool ReadTextFile(const std::wstring& path, std::wstring& out) {
    HANDLE f = CreateFileW(path.c_str(), GENERIC_READ,
                           FILE_SHARE_READ | FILE_SHARE_WRITE |
                               FILE_SHARE_DELETE,
                           nullptr, OPEN_EXISTING, 0, nullptr);
    if (f == INVALID_HANDLE_VALUE) {
        return false;
    }
    LARGE_INTEGER size{};
    GetFileSizeEx(f, &size);
    if (size.QuadPart > 1 << 20) {
        CloseHandle(f);
        return false;
    }
    std::string bytes((size_t)size.QuadPart, '\0');
    DWORD read = 0;
    BOOL ok = bytes.empty() ||
              ReadFile(f, bytes.data(), (DWORD)bytes.size(), &read, nullptr);
    CloseHandle(f);
    if (!ok) {
        return false;
    }
    bytes.resize(read);
    if (bytes.size() >= 2 && (unsigned char)bytes[0] == 0xFF &&
        (unsigned char)bytes[1] == 0xFE) {
        out.assign(reinterpret_cast<const wchar_t*>(bytes.data() + 2),
                   (bytes.size() - 2) / 2);
        return true;
    }
    size_t skip = (bytes.size() >= 3 && (unsigned char)bytes[0] == 0xEF &&
                   (unsigned char)bytes[1] == 0xBB &&
                   (unsigned char)bytes[2] == 0xBF)
                      ? 3
                      : 0;
    int n = MultiByteToWideChar(CP_UTF8, 0, bytes.data() + skip,
                                (int)(bytes.size() - skip), nullptr, 0);
    out.assign(n, L'\0');
    MultiByteToWideChar(CP_UTF8, 0, bytes.data() + skip,
                        (int)(bytes.size() - skip), out.data(), n);
    return true;
}

// Minimal INI reader: [section] headers, key=value lines, ; or # comments.
std::map<std::wstring, std::wstring> ParseIni(const std::wstring& text) {
    std::map<std::wstring, std::wstring> out;
    std::wstring section;
    size_t pos = 0;
    while (pos < text.size()) {
        size_t eol = text.find(L'\n', pos);
        if (eol == std::wstring::npos) {
            eol = text.size();
        }
        std::wstring line = Trim(text.substr(pos, eol - pos));
        pos = eol + 1;
        if (line.empty() || line[0] == L';' || line[0] == L'#') {
            continue;
        }
        if (line[0] == L'[') {
            size_t close = line.find(L']');
            section = ToLower(Trim(line.substr(1, close == std::wstring::npos
                                                      ? std::wstring::npos
                                                      : close - 1)));
            continue;
        }
        size_t eq = line.find(L'=');
        if (eq == std::wstring::npos || section.empty()) {
            continue;
        }
        std::wstring key = ToLower(section + L"." + Trim(line.substr(0, eq)));
        std::wstring value = Trim(line.substr(eq + 1));
        if (value.size() >= 2 && value.front() == L'"' &&
            value.back() == L'"') {
            value = value.substr(1, value.size() - 2);
        }
        out[key] = value;
    }
    return out;
}

std::wstring QuoteCommandLine() {
    return L"\"" + ExePath() + L"\" --autostart";
}

}  // namespace

const std::vector<SettingsPage>& SettingsSchema() {
    static const std::vector<SettingsPage> schema = BuildSchema();
    return schema;
}

const Field* FindField(const std::wstring& key) {
    static const std::map<std::wstring, const Field*> index = [] {
        std::map<std::wstring, const Field*> m;
        for (auto& page : SettingsSchema()) {
            for (auto& f : page.fields) {
                m[f.key] = &f;
            }
        }
        return m;
    }();
    auto it = index.find(key);
    return it == index.end() ? nullptr : it->second;
}

std::wstring SettingsFilePath() {
    return AppDataDir() + L"\\settings.ini";
}

ValueMap DefaultValues() {
    ValueMap v;
    for (auto& page : SettingsSchema()) {
        for (auto& f : page.fields) {
            v[f.key] = DefaultText(f);
        }
    }
    return v;
}

ValueMap LoadValues(bool* fileExists) {
    ValueMap values = DefaultValues();
    std::wstring text;
    bool exists = ReadTextFile(SettingsFilePath(), text);
    if (fileExists) {
        *fileExists = exists;
    }
    if (exists) {
        auto ini = ParseIni(text);
        for (auto& page : SettingsSchema()) {
            for (auto& f : page.fields) {
                if (IsAppKey(f.key)) {
                    continue;
                }
                auto it = ini.find(ToLower(f.key));
                if (it != ini.end()) {
                    values[f.key] = Normalize(f, it->second);
                }
            }
        }
    }
    values[kAutostartKey] = IsAutostartEnabled() ? L"1" : L"0";
    return values;
}

bool SaveValues(const ValueMap& values) {
    std::wstring text =
        L"; IslandX settings\r\n"
        L"; Change them in the Settings window (right-click the tray icon), "
        L"or edit\r\n"
        L"; this file: IslandX applies your changes when you save it.\r\n";
    for (auto& page : SettingsSchema()) {
        std::wstring section;
        for (auto& f : page.fields) {
            std::wstring key = f.key;
            if (IsAppKey(key)) {
                continue;
            }
            size_t dot = key.find(L'.');
            std::wstring sec = key.substr(0, dot);
            if (sec != section) {
                section = sec;
                text += L"\r\n[" + sec + L"]\r\n";
            }
            text += L"; " + std::wstring(f.label);
            if (f.type == FieldType::Int) {
                text += L" (" + std::to_wstring(f.lo) + L" to " +
                        std::to_wstring(f.hi) + L")";
            } else if (f.type == FieldType::Bool) {
                text += L" (1 or 0)";
            } else if (f.type == FieldType::Monitor) {
                text += L" (primary, active, or a display such as "
                        L"\\\\.\\DISPLAY2)";
            } else if (f.type == FieldType::Option) {
                text += L" (";
                for (size_t i = 0; i < f.options.size(); i++) {
                    text += (i ? L", " : L"") + std::wstring(f.options[i].value);
                }
                text += L")";
            }
            text += L"\r\n";
            auto it = values.find(key);
            std::wstring value =
                Normalize(f, it != values.end() ? it->second : DefaultText(f));
            text += key.substr(dot + 1) + L"=" + value + L"\r\n";
        }
    }

    // Write a temporary file, then replace, so a crash never leaves a
    // half-written settings file.
    std::wstring path = SettingsFilePath();
    std::wstring tmp = path + L".tmp";
    std::string bytes = "\xEF\xBB\xBF" + ToUtf8(text);
    HANDLE f = CreateFileW(tmp.c_str(), GENERIC_WRITE, 0, nullptr,
                           CREATE_ALWAYS, FILE_ATTRIBUTE_NORMAL, nullptr);
    if (f == INVALID_HANDLE_VALUE) {
        Log(L"Cannot write %ls: error %u", tmp.c_str(), GetLastError());
        return false;
    }
    DWORD written = 0;
    BOOL ok = WriteFile(f, bytes.data(), (DWORD)bytes.size(), &written,
                        nullptr) &&
              written == bytes.size();
    CloseHandle(f);
    if (!ok || !MoveFileExW(tmp.c_str(), path.c_str(),
                            MOVEFILE_REPLACE_EXISTING |
                                MOVEFILE_WRITE_THROUGH)) {
        Log(L"Saving settings failed: error %u", GetLastError());
        DeleteFileW(tmp.c_str());
        return false;
    }

    auto it = values.find(kAutostartKey);
    bool autostart = it != values.end() && TextToBool(it->second, false);
    if (autostart != IsAutostartEnabled() || autostart) {
        // Re-registering also fixes the path after the exe was moved.
        if (!SetAutostart(autostart)) {
            return false;
        }
    }
    return true;
}

std::wstring ValidateValues(const ValueMap& values) {
    std::wstring errors;
    UINT hotMods[2] = {}, hotVk[2] = {};
    int hotIndex = 0;
    for (auto& page : SettingsSchema()) {
        for (auto& f : page.fields) {
            auto it = values.find(f.key);
            std::wstring v = it != values.end() ? Trim(it->second) : L"";
            if (f.type == FieldType::Color && !v.empty() && !ParseColor(v)) {
                errors += std::wstring(L"\x2022 ") + page.title + L" > " +
                          f.label + L": \"" + v +
                          L"\" is not a color. Use #RRGGBB, #AARRGGBB or "
                          L"R,G,B.\n";
            }
            bool isHotkey = wcscmp(f.key, L"general.hotkey") == 0 ||
                            wcscmp(f.key, L"general.visibilityHotkey") == 0;
            if (isHotkey && !v.empty()) {
                UINT mods, vk;
                if (!ParseHotkey(v, mods, vk)) {
                    errors += std::wstring(L"\x2022 ") + page.title + L" > " +
                              f.label + L": \"" + v +
                              L"\" is not a valid shortcut. Example: "
                              L"Ctrl+Alt+I\n";
                } else if (hotIndex < 2) {
                    hotMods[hotIndex] = mods;
                    hotVk[hotIndex] = vk;
                    hotIndex++;
                }
            }
        }
    }
    if (hotIndex == 2 && hotMods[0] == hotMods[1] && hotVk[0] == hotVk[1]) {
        errors += L"\x2022 General: the two shortcuts are the same.\n";
    }
    return errors;
}

bool IsAutostartEnabled() {
    WCHAR buf[2048];
    DWORD size = sizeof(buf);
    return RegGetValueW(HKEY_CURRENT_USER, kRunKey, kRunValue, RRF_RT_REG_SZ,
                        nullptr, buf, &size) == ERROR_SUCCESS;
}

bool SetAutostart(bool enable) {
    HKEY key;
    if (RegCreateKeyExW(HKEY_CURRENT_USER, kRunKey, 0, nullptr, 0,
                        KEY_SET_VALUE, nullptr, &key, nullptr) !=
        ERROR_SUCCESS) {
        Log(L"Cannot open the Run key");
        return false;
    }
    LSTATUS st;
    if (enable) {
        std::wstring cmd = QuoteCommandLine();
        st = RegSetValueExW(key, kRunValue, 0, REG_SZ,
                            reinterpret_cast<const BYTE*>(cmd.c_str()),
                            (DWORD)((cmd.size() + 1) * sizeof(wchar_t)));
    } else {
        st = RegDeleteValueW(key, kRunValue);
        if (st == ERROR_FILE_NOT_FOUND) {
            st = ERROR_SUCCESS;
        }
    }
    RegCloseKey(key);
    if (st != ERROR_SUCCESS) {
        Log(L"Updating the Run key failed: %ld", st);
    }
    return st == ERROR_SUCCESS;
}

////////////////////////////////////////////////////////////////////////////////
// Parsing

namespace {

class Reader {
   public:
    explicit Reader(const ValueMap& v) : values_(v) {}

    bool Bool(const wchar_t* key) const {
        return TextToBool(Raw(key), Def(key).def != 0);
    }
    int Int(const wchar_t* key) const {
        return _wtoi(Normalize(Def(key), Raw(key)).c_str());
    }
    std::wstring Opt(const wchar_t* key) const {
        return ToLower(Normalize(Def(key), Raw(key)));
    }
    std::wstring Text(const wchar_t* key) const { return Trim(Raw(key)); }
    std::optional<D2D1_COLOR_F> Color(const wchar_t* key) const {
        return ParseColor(Raw(key));
    }

   private:
    std::wstring Raw(const wchar_t* key) const {
        auto it = values_.find(key);
        if (it != values_.end()) {
            return it->second;
        }
        return DefaultText(Def(key));
    }
    const Field& Def(const wchar_t* key) const {
        const Field* f = FindField(key);
        static const Field empty;
        return f ? *f : empty;
    }
    const ValueMap& values_;
};

D2D1_COLOR_F Rgba(int r, int g, int b, float a) {
    return D2D1_COLOR_F{r / 255.f, g / 255.f, b / 255.f, a};
}

}  // namespace

Settings ParseSettings(const ValueMap& values) {
    Reader r(values);
    Settings s;
    s.enabled = r.Bool(L"general.enabled");
    std::wstring pos = r.Opt(L"general.position");
    s.anchor = pos == L"left"    ? Anchor::Left
               : pos == L"right" ? Anchor::Right
                                 : Anchor::Center;
    s.offsetX = r.Int(L"general.offsetX");
    s.offsetY = r.Int(L"general.offsetY");
    std::wstring mon = r.Text(L"general.monitor");
    if (mon.empty() || mon == L"0" || ToLower(mon) == L"primary") {
        s.monitorMode = MonitorMode::Primary;
    } else if (ToLower(mon) == L"active") {
        s.monitorMode = MonitorMode::ActiveWindow;
    } else {
        s.monitorMode = MonitorMode::Specific;
        wchar_t* end = nullptr;
        long n = wcstol(mon.c_str(), &end, 10);
        if (end && !*end && n > 0) {
            s.monitorIndex = (int)n;  // Older numeric setting.
        } else {
            s.monitorDevice = mon;
        }
    }
    s.allowDrag = r.Bool(L"general.allowDrag");
    std::wstring trig = r.Opt(L"general.expandOn");
    s.trigger = trig == L"click"   ? ExpandTrigger::Click
                : trig == L"hover" ? ExpandTrigger::Hover
                                   : ExpandTrigger::HoverAndClick;
    s.hoverDelay = r.Int(L"general.hoverDelay");
    s.collapseDelay = r.Int(L"general.collapseDelay");
    s.activityDuration = r.Int(L"general.activityDuration");
    s.hotkey = r.Text(L"general.hotkey");
    s.visibilityHotkey = r.Text(L"general.visibilityHotkey");
    s.autoHide = r.Bool(L"general.autoHide");
    s.autoHideDelay = r.Int(L"general.autoHideDelay");
    s.autoHideOpacity = r.Int(L"general.autoHideOpacity");
    s.hideInFullscreen = r.Bool(L"general.hideInFullscreen");
    for (auto& app : Split(r.Text(L"general.excludedApps"), L';')) {
        s.excludedApps.push_back(ToLower(app));
    }

    std::wstring style = r.Opt(L"appearance.style");
    s.style = style == L"notch"          ? Style::Notch
              : style == L"floatingpill" ? Style::FloatingPill
              : style == L"windows11"    ? Style::Windows11
                                         : Style::DynamicIsland;
    std::wstring theme = r.Opt(L"appearance.theme");
    s.theme = theme == L"light"  ? ThemeSetting::Light
              : theme == L"auto" ? ThemeSetting::Auto
                                 : ThemeSetting::Dark;
    s.compactW = r.Int(L"appearance.compactWidth");
    s.compactH = r.Int(L"appearance.compactHeight");
    s.expandedW = r.Int(L"appearance.expandedWidth");
    s.expandedH = r.Int(L"appearance.expandedHeight");
    s.activityW = r.Int(L"appearance.activityWidth");
    s.activityH = r.Int(L"appearance.activityHeight");
    s.cornerRadius = r.Int(L"appearance.cornerRadius");
    s.opacity = r.Int(L"appearance.opacity");
    s.backgroundColor = r.Color(L"appearance.backgroundColor");
    s.gradientColor = r.Color(L"appearance.gradientColor");
    std::wstring dir = r.Opt(L"appearance.gradientDirection");
    s.gradientDir = dir == L"horizontal" ? GradientDir::Horizontal
                    : dir == L"diagonal" ? GradientDir::Diagonal
                                         : GradientDir::Vertical;
    s.textColor = r.Color(L"appearance.textColor");
    s.accentColor = r.Color(L"appearance.accentColor");
    s.borderColor = r.Color(L"appearance.borderColor");
    s.borderWidth = r.Int(L"appearance.borderWidth");
    s.shadow = r.Bool(L"appearance.shadow");
    s.shadowStrength = r.Int(L"appearance.shadowStrength");
    s.glow = r.Bool(L"appearance.glow");
    s.glowColor = r.Color(L"appearance.glowColor");
    s.glowSize = r.Int(L"appearance.glowSize");
    s.font = r.Text(L"appearance.font");

    std::wstring speed = r.Opt(L"animation.speed");
    s.speed = speed == L"slow" ? 1.45f : speed == L"fast" ? 0.68f : 1.f;
    s.bounce = r.Int(L"animation.bounce");
    std::wstring motion = r.Opt(L"animation.motion");
    s.motion = motion == L"full"      ? Motion::Full
               : motion == L"reduced" ? Motion::Reduced
                                      : Motion::System;
    s.intensity = r.Int(L"animation.intensity");

    s.batteryActivities = r.Bool(L"battery.enabled");
    s.batteryInPanel = r.Bool(L"battery.showInPanel");
    s.batteryCompactIndicator = r.Bool(L"battery.compactIndicator");
    s.batteryCompactPercent = r.Bool(L"battery.compactPercent");
    s.chargingAnimation = r.Bool(L"battery.chargingAnimation");
    s.lowThreshold = r.Int(L"battery.lowThreshold");
    s.criticalThreshold =
        std::min(r.Int(L"battery.criticalThreshold"), s.lowThreshold);

    s.clockEnabled = r.Bool(L"clock.enabled");
    std::wstring fmt = r.Opt(L"clock.format");
    s.clockFormat = fmt == L"h12"   ? ClockFormat::H12
                    : fmt == L"h24" ? ClockFormat::H24
                                    : ClockFormat::System;
    s.clockSeconds = r.Bool(L"clock.showSeconds");
    s.clockDate = r.Bool(L"clock.showDate");
    s.clockGreeting = r.Bool(L"clock.showGreeting");
    s.clockCompact = r.Bool(L"clock.compactClock");
    return s;
}

std::optional<D2D1_COLOR_F> ParseColor(const std::wstring& text) {
    std::wstring t = Trim(text);
    if (t.empty()) {
        return std::nullopt;
    }
    if (t.find(L',') != std::wstring::npos) {
        auto parts = Split(t, L',');
        if (parts.size() != 3 && parts.size() != 4) {
            return std::nullopt;
        }
        int v[4] = {0, 0, 0, 255};
        for (size_t i = 0; i < parts.size(); i++) {
            wchar_t* end = nullptr;
            long n = wcstol(parts[i].c_str(), &end, 10);
            if (!end || *end || n < 0 || n > 255) {
                return std::nullopt;
            }
            v[i] = (int)n;
        }
        return Rgba(v[0], v[1], v[2], v[3] / 255.f);
    }
    if (t[0] == L'#') {
        t = t.substr(1);
    }
    if (t.size() == 3) {
        t = std::wstring{t[0], t[0], t[1], t[1], t[2], t[2]};
    }
    if (t.size() != 6 && t.size() != 8) {
        return std::nullopt;
    }
    for (wchar_t c : t) {
        if (!iswxdigit(c)) {
            return std::nullopt;
        }
    }
    unsigned long v = wcstoul(t.c_str(), nullptr, 16);
    if (t.size() == 6) {
        return Rgba((v >> 16) & 0xff, (v >> 8) & 0xff, v & 0xff, 1.f);
    }
    return Rgba((v >> 16) & 0xff, (v >> 8) & 0xff, v & 0xff,
                ((v >> 24) & 0xff) / 255.f);
}

bool ParseHotkey(const std::wstring& text, UINT& mods, UINT& vk) {
    mods = 0;
    vk = 0;
    for (auto& raw : Split(text, L'+')) {
        std::wstring t = ToLower(raw);
        if (t == L"ctrl" || t == L"control") {
            mods |= MOD_CONTROL;
        } else if (t == L"alt") {
            mods |= MOD_ALT;
        } else if (t == L"shift") {
            mods |= MOD_SHIFT;
        } else if (t == L"win" || t == L"windows") {
            mods |= MOD_WIN;
        } else if (t == L"space") {
            vk = VK_SPACE;
        } else if (t.size() == 1 && iswalnum(t[0])) {
            vk = (UINT)towupper(t[0]);
        } else if (t.size() >= 2 && t[0] == L'f') {
            int n = _wtoi(t.c_str() + 1);
            if (n < 1 || n > 24) {
                return false;
            }
            vk = VK_F1 + n - 1;
        } else {
            return false;
        }
    }
    return vk != 0 && mods != 0;
}
