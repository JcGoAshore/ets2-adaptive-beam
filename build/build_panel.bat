@echo off
setlocal
set "CSC=%WINDIR%\Microsoft.NET\Framework64\v4.0.30319\csc.exe"
if not exist "%CSC%" ( echo [ERROR] .NET Framework 4.x csc.exe not found. & exit /b 1 )
pushd "%~dp0.."
"%CSC%" /nologo /target:winexe /optimize+ /utf8output /out:"panel\BeamPanel.exe" /r:System.Windows.Forms.dll /r:System.Drawing.dll "src\AdaptiveBeamPanel.cs"
set RC=%ERRORLEVEL%
popd
if %RC%==0 ( echo [OK] panel\BeamPanel.exe ) else ( echo [FAIL] build error )
exit /b %RC%
