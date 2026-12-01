@echo off
setlocal
if exist "D:\vs2022\VC\Auxiliary\Build\vcvars64.bat" set "VSDIR=D:\vs2022"
if not defined VSDIR if exist "%ProgramFiles%\Microsoft Visual Studio\2022\Community\VC\Auxiliary\Build\vcvars64.bat" set "VSDIR=%ProgramFiles%\Microsoft Visual Studio\2022\Community"
if not defined VSDIR if exist "C:\Program Files\Microsoft Visual Studio\2022\Community\VC\Auxiliary\Build\vcvars64.bat" set "VSDIR=C:\Program Files\Microsoft Visual Studio\2022\Community"
call "%VSDIR%\VC\Auxiliary\Build\vcvars64.bat" >nul 2>&1
cd /d "%~dp0.."
cl /nologo /LD /O2 /EHsc /MT /W3 "src\BeamProbe2.cpp" /link user32.lib /OUT:"dist\ETS2BeamProbe2.dll"
echo EXITCODE=%ERRORLEVEL%
