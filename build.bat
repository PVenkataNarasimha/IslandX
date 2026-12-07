@echo off
rem Builds IslandX.exe with the Microsoft C++ Build Tools (Visual Studio 2022).
rem Usage: build.bat [release|debug]     Output: build\<config>\IslandX.exe
setlocal enableextensions

set "ROOT=%~dp0"
set "CONFIG=%~1"
if "%CONFIG%"=="" set "CONFIG=release"

if /i "%CONFIG%"=="debug" (
    set "CFLAGS=/Od /Zi /MTd /D_DEBUG"
    set "LFLAGS=/DEBUG"
) else if /i "%CONFIG%"=="release" (
    set "CFLAGS=/O2 /Oi /GL /MT /DNDEBUG"
    set "LFLAGS=/LTCG /OPT:REF /OPT:ICF"
) else (
    echo Unknown configuration "%CONFIG%". Use release or debug.
    exit /b 1
)

where cl >nul 2>nul
if not errorlevel 1 goto :have_compiler

rem Find vcvars64.bat: ask vswhere, then try the standard install folders.
set "VCVARS="
set "VSWHERE=%ProgramFiles(x86)%\Microsoft Visual Studio\Installer\vswhere.exe"
if exist "%VSWHERE%" (
    for /f "usebackq delims=" %%i in (`"%VSWHERE%" -latest -products * -requires Microsoft.VisualStudio.Component.VC.Tools.x86.x64 -property installationPath`) do (
        if exist "%%i\VC\Auxiliary\Build\vcvars64.bat" set "VCVARS=%%i\VC\Auxiliary\Build\vcvars64.bat"
    )
)
if not defined VCVARS (
    for %%p in ("%ProgramFiles%" "%ProgramFiles(x86)%") do (
        for %%e in (Enterprise Professional Community BuildTools) do (
            if not defined VCVARS if exist "%%~p\Microsoft Visual Studio\2022\%%e\VC\Auxiliary\Build\vcvars64.bat" (
                set "VCVARS=%%~p\Microsoft Visual Studio\2022\%%e\VC\Auxiliary\Build\vcvars64.bat"
            )
        )
    )
)
if not defined VCVARS (
    echo Visual Studio 2022 or its Build Tools with the "Desktop development with C++" workload are required.
    exit /b 1
)
call "%VCVARS%" >nul || exit /b 1

:have_compiler

set "OUT=%ROOT%build\%CONFIG%"
set "OBJ=%OUT%\obj"
if not exist "%OBJ%" mkdir "%OBJ%"

if not exist "%ROOT%res\islandx.ico" (
    python "%ROOT%tools\make_icon.py" || exit /b 1
)

rc /nologo /fo "%OBJ%\islandx.res" "%ROOT%res\islandx.rc" || exit /b 1

cl /nologo /std:c++20 /permissive- /EHsc /W4 /WX /utf-8 /MP %CFLAGS% ^
   /DUNICODE /D_UNICODE /DNOMINMAX /D_WIN32_WINNT=0x0A00 /DWINVER=0x0A00 ^
   /Fo"%OBJ%\\" /Fd"%OBJ%\\" ^
   "%ROOT%src\main.cpp" "%ROOT%src\island.cpp" "%ROOT%src\settings.cpp" ^
   "%ROOT%src\settings_window.cpp" "%ROOT%src\common.cpp" "%ROOT%src\monitors.cpp" ^
   "%OBJ%\islandx.res" ^
   /Fe"%OUT%\IslandX.exe" ^
   /link /nologo /SUBSYSTEM:WINDOWS /MANIFEST:NO %LFLAGS% ^
   user32.lib gdi32.lib shell32.lib ole32.lib advapi32.lib comctl32.lib ^
   comdlg32.lib shcore.lib dwmapi.lib d2d1.lib d3d11.lib dxgi.lib ^
   dcomp.lib dwrite.lib || exit /b 1

echo.
echo Built "%OUT%\IslandX.exe"
