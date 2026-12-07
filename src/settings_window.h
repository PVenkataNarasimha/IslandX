#pragma once

#include "settings.h"

// Called after the user saves valid settings (OK or Apply).
using SettingsAppliedCallback = void (*)(const ValueMap& values);

// Opens the settings window, or brings it to the front if already open.
void ShowSettingsWindow(HINSTANCE instance, SettingsAppliedCallback onApplied);
bool IsSettingsWindowOpen();
void CloseSettingsWindow();

// Keyboard navigation (Tab, Enter, Esc). Call for every message; returns
// true if the message was handled.
bool HandleSettingsDialogMessage(MSG& msg);
