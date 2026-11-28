@echo off
setlocal enabledelayedexpansion
pushd "%~dp0.."

set "VSDIR="

if exist "%ProgramFiles(x86)%\Microsoft Visual Studio\Installer\vswhere.exe" (
  for /f "usebackq delims=" %%i in (`powershell -NoProfile -Command "$p='${env:ProgramFiles(x86)}\Microsoft Visual Studio\Installer\vswhere.exe'; if (Test-Path $p) { & $p -latest -products * -requires Microsoft.VisualStudio.Component.VC.Tools.x86.x64 -property installationPath }"`) do set "VSDIR=%%i"
)

if not defined VSDIR (
  for %%d in ("C:\Program Files\Microsoft Visual Studio\2022\Community"
              "C:\Program Files\Microsoft Visual Studio\2022\Professional"
              "C:\Program Files\Microsoft Visual Studio\2022\Enterprise"
              "D:\vs2022"
              "C:\Program Files (x86)\Microsoft Visual Studio\2022\BuildTools") do (
    if exist "%%~d\VC\Auxiliary\Build\vcvars64.bat" set "VSDIR=%%~d"
  )
)

if not defined VSDIR (
  echo [ERROR] Visual Studio C++ toolchain not found.
  echo         Install "Desktop development with C++" or edit this script.
  popd & exit /b 1
)

echo [INFO] VS: %VSDIR%
call "%VSDIR%\VC\Auxiliary\Build\vcvars64.bat" >nul 2>&1
if errorlevel 1 ( echo [ERROR] vcvars64.bat failed. & popd & exit /b 1 )

cl /nologo /LD /O2 /EHsc /MT /W3 "src\ETS2AdaptiveBeam.cpp" /link user32.lib gdi32.lib shell32.lib /OUT:"plugin\ETS2AdaptiveBeam.dll"
set RC=%ERRORLEVEL%
popd
if %RC%==0 ( echo [OK] plugin\ETS2AdaptiveBeam.dll ) else ( echo [FAIL] compile error )
exit /b %RC%