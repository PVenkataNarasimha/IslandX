#pragma once

#include "settings.h"

// The island window: rendering, animation, interaction, activities and
// fullscreen detection. All functions run on the UI (main) thread.
namespace island {

bool Create(HINSTANCE instance);
void Destroy();

// Applies new settings (also the first time, after Create).
void Apply(const Settings& settings);

bool IsExpanded();
void ToggleExpanded();
bool IsUserHidden();
void SetUserHidden(bool hidden);

// Called when the user right-clicks the island (screen coordinates).
void SetContextMenuHandler(void (*handler)(POINT screenPt));

// Runs the message loop until WM_QUIT. While something moves, frames are
// paced by the display; when idle, the thread sleeps. `handles` are extra
// kernel objects to wait on; `onSignaled` gets the index of a signaled one.
// `preTranslate` may consume a message (e.g. for dialog keyboard handling).
int RunMessageLoop(const HANDLE* handles,
                   DWORD handleCount,
                   void (*onSignaled)(DWORD index),
                   bool (*preTranslate)(MSG& msg));

}  // namespace island
