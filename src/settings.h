#pragma once

#include "common.h"

#include <d2d1.h>

#include <map>
#include <optional>
#include <string>
#include <vector>

////////////////////////////////////////////////////////////////////////////////
// Schema: every setting is declared once, with its label, help text, default
// and valid range. The settings window, the INI file and parsing all use it.

// Monitor: a choice among the connected displays, stored as "primary",
// "active" or a GDI device name such as \.\DISPLAY2.
enum class FieldType { Bool, Int, Option, Text, Color, Monitor };

struct FieldOption {
    const wchar_t* value;
    const wchar_t* label;
};

struct Field {
    const wchar_t* key = L"";  // "section.name"
    FieldType type = FieldType::Bool;
    const wchar_t* label = L"";
    const wchar_t* help = L"";
    int def = 0;
    int lo = 0;
    int hi = 0;
    const wchar_t* textDef = L"";
    std::vector<FieldOption> options;
};

struct SettingsPage {
    const wchar_t* title;
    std::vector<Field> fields;
};

const std::vector<SettingsPage>& SettingsSchema();
const Field* FindField(const std::wstring& key);

// Values as text, keyed by "section.name".
using ValueMap = std::map<std::wstring, std::wstring>;

ValueMap DefaultValues();
// Reads the settings file. Missing or invalid entries get their defaults.
ValueMap LoadValues(bool* fileExists = nullptr);
// Writes the settings file and applies "Start with Windows".
bool SaveValues(const ValueMap& values);
// Returns an empty string if the values are valid, else a message.
std::wstring ValidateValues(const ValueMap& values);

std::wstring SettingsFilePath();

// "Start with Windows" uses the current user's Run key, which needs no
// administrator rights.
bool IsAutostartEnabled();
bool SetAutostart(bool enable);

////////////////////////////////////////////////////////////////////////////////
// Parsed settings, as the island uses them.

enum class Anchor { Center, Left, Right };
enum class ExpandTrigger { HoverAndClick, Click, Hover };
enum class Style { DynamicIsland, Notch, FloatingPill, Windows11 };
enum class ThemeSetting { Dark, Light, Auto };
enum class Motion { System, Full, Reduced };
enum class GradientDir { Vertical, Horizontal, Diagonal };
enum class ClockFormat { System, H12, H24 };
enum class MonitorMode { Primary, ActiveWindow, Specific };

struct Settings {
    // General
    bool enabled = true;
    Anchor anchor = Anchor::Center;
    int offsetX = 0;
    int offsetY = 8;
    MonitorMode monitorMode = MonitorMode::Primary;
    std::wstring monitorDevice;  // For MonitorMode::Specific.
    int monitorIndex = 0;        // Legacy numeric setting (1-based).
    bool allowDrag = false;
    ExpandTrigger trigger = ExpandTrigger::HoverAndClick;
    int hoverDelay = 180;
    int collapseDelay = 450;
    int activityDuration = 3000;
    std::wstring hotkey;
    std::wstring visibilityHotkey;
    bool autoHide = false;
    int autoHideDelay = 5;
    int autoHideOpacity = 15;
    bool hideInFullscreen = true;
    std::vector<std::wstring> excludedApps;

    // Appearance
    Style style = Style::DynamicIsland;
    ThemeSetting theme = ThemeSetting::Dark;
    int compactW = 128, compactH = 34;
    int expandedW = 400, expandedH = 140;
    int activityW = 290, activityH = 36;
    int cornerRadius = 0;
    int opacity = 100;
    std::optional<D2D1_COLOR_F> backgroundColor, gradientColor, textColor,
        accentColor, borderColor, glowColor;
    GradientDir gradientDir = GradientDir::Vertical;
    int borderWidth = 1;
    bool shadow = true;
    int shadowStrength = 60;
    bool glow = false;
    int glowSize = 12;
    std::wstring font;

    // Animation
    float speed = 1.f;  // response-time multiplier
    int bounce = 45;
    Motion motion = Motion::System;
    int intensity = 50;  // 0 = fades only, 100 = strong zoom and pop

    // Battery module
    bool batteryActivities = true;
    bool batteryInPanel = true;
    bool batteryCompactIndicator = true;
    bool batteryCompactPercent = false;
    bool chargingAnimation = true;
    int lowThreshold = 20;
    int criticalThreshold = 10;

    // Clock module
    bool clockEnabled = true;
    ClockFormat clockFormat = ClockFormat::System;
    bool clockSeconds = false;
    bool clockDate = true;
    bool clockGreeting = true;
    bool clockCompact = false;
};

Settings ParseSettings(const ValueMap& values);

// #RGB, #RRGGBB, #AARRGGBB (# optional), or R,G,B[,A] with 0-255 parts.
std::optional<D2D1_COLOR_F> ParseColor(const std::wstring& text);
// "Ctrl+Alt+I" style. Needs at least one modifier and one key.
bool ParseHotkey(const std::wstring& text, UINT& mods, UINT& vk);
