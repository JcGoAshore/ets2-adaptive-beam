@echo off
setlocal
set "VSWHERE=%ProgramFiles(x86)%\Microsoft Visual Studio\Installer\vswhere.exe"
if not exist "%VSWHERE%" ( echo [ERROR] vswhere not found. Install Visual Studio with C++ tools. & exit /b 1 )
for /f "usebackq tokens=*" %%i in ("%VSWHERE%" -latest -products * -requires Microsoft.VisualStudio.Component.VC.Tools.x86.x64 -property installationPath) do set "VSDIR=%%i"
if "%VSDIR%"=="" ( echo [ERROR] MSVC toolchain not found. & exit /b 1 )
call "%VSDIR%\VC\Auxiliary\Build\vcvars64.bat" >nul
pushd "%~dp0.."
cl /nologo /LD /O2 /EHsc /MT /W3 "src\ETS2AdaptiveBeam.cpp" /link user32.lib gdi32.lib /OUT:"plugin\ETS2AdaptiveBeam.dll"
set RC=%ERRORLEVEL%
popd
if %RC%==0 ( echo [OK] plugin\ETS2AdaptiveBeam.dll ) else ( echo [FAIL] build error )
exit /b %RC%
