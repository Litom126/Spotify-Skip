@echo off
setlocal
cd /d "%~dp0"
set "CSC=%WINDIR%\Microsoft.NET\Framework64\v4.0.30319\csc.exe"
if not exist "%CSC%" set "CSC=%WINDIR%\Microsoft.NET\Framework\v4.0.30319\csc.exe"
if not exist "%CSC%" (
  echo Could not find the .NET Framework C# compiler.
  pause
  exit /b 1
)
set "FW=%WINDIR%\Microsoft.NET\Framework64\v4.0.30319"
if not exist "%FW%\WPF\UIAutomationClient.dll" set "FW=%WINDIR%\Microsoft.NET\Framework\v4.0.30319"
set "OUT=dist\Test"
set "FLAGS="
set "MODE=%~1"
if not defined MODE set "MODE=release"
if /i "%MODE%"=="release" (
  set "OUT=dist\Release"
  set "FLAGS=/define:RELEASE_BUILD"
) else if not "%~1"=="" if /i not "%~1"=="test" (
  echo Usage: build_exe.bat [test^|release]
  exit /b 2
)
if not exist "%OUT%" mkdir "%OUT%"
"%CSC%" /nologo /codepage:65001 /r:"%FW%\System.Runtime.dll" /r:"%FW%\System.Runtime.InteropServices.WindowsRuntime.dll" /r:"%FW%\System.Runtime.WindowsRuntime.dll" /r:"%WINDIR%\System32\WinMetadata\Windows.Foundation.winmd" /r:"%WINDIR%\System32\WinMetadata\Windows.Media.winmd" /r:"%WINDIR%\System32\WinMetadata\Windows.Graphics.winmd" /r:"%WINDIR%\System32\WinMetadata\Windows.Storage.winmd" /r:"%WINDIR%\System32\WinMetadata\Windows.Globalization.winmd" /target:winexe /platform:x64 /win32icon:SpotifySkip.ico /optimize+ %FLAGS% /out:"%OUT%\SpotifySkip.exe" /r:System.Windows.Forms.dll /r:System.Drawing.dll /r:System.Web.Extensions.dll /r:"%FW%\WPF\UIAutomationClient.dll" /r:"%FW%\WPF\UIAutomationTypes.dll" /r:"%FW%\WPF\WindowsBase.dll" SpotifySkipTray.cs
if errorlevel 1 (
  pause
  exit /b 1
)
echo Built %OUT%\SpotifySkip.exe
