@echo off
setlocal
cd /d "%~dp0"
set "EXE=%~dp0bin\Release\net10.0-windows\HwndMarimba.exe"
if not exist "%EXE%" (
    echo [HWND-Marimba] Building Release binary...
    dotnet build -c Release "%~dp0HwndMarimba.csproj"
    if errorlevel 1 (
        echo [HWND-Marimba] Build failed.
        pause
        exit /b 1
    )
)
if "%~1"=="" goto :run_gui
set "OUT=%TEMP%\hwnd_marimba_cli_%RANDOM%_%RANDOM%.log"
"%EXE%" %* > "%OUT%" 2>&1
set "RC=%ERRORLEVEL%"
if exist "%OUT%" (
    type "%OUT%"
    del /Q "%OUT%" >nul 2>&1
)
exit /b %RC%
:run_gui
start "" /D "%~dp0" "%EXE%"
