@echo off
setlocal
if exist "%ProgramFiles(x86)%\Microsoft Visual Studio\Installer\vswhere.exe" (
  for /f "usebackq delims=" %%i in (powershell -NoProfile -Command "& 'C:\Program Files (x86)\Microsoft Visual Studio\Installer\vswhere.exe' -latest -products * -requires Microsoft.VisualStudio.Component.VC.Tools.x86.x64 -property installationPath") do set "VSDIR=%%i"
)
if not defined VSDIR if exist "D:\vs2022\VC\Auxiliary\Build\vcvars64.bat" set "VSDIR=D:\vs2022"
call "%VSDIR%\VC\Auxiliary\Build\vcvars64.bat" >nul 2>&1
cd /d "%~dp0.."
cl /nologo /LD /O2 /EHsc /MT /W3 "src\BeamProbe.cpp" /link user32.lib /OUT:"dist\ETS2BeamProbe.dll"
echo EXITCODE=%ERRORLEVEL%
