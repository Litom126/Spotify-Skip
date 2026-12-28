@echo off
setlocal
cd /d "%~dp0"

set "CSC=%WINDIR%\Microsoft.NET\Framework64\v4.0.30319\csc.exe"
if not exist "%CSC%" set "CSC=%WINDIR%\Microsoft.NET\Framework\v4.0.30319\csc.exe"
if not exist "%CSC%" (
  echo Could not find the .NET Framework C# compiler.
  echo Install the .NET Framework developer tools or use SpotifySkip.exe.
  pause
  exit /b 1
)

set "FW=%WINDIR%\Microsoft.NET\Framework64\v4.0.30319"
if not exist "%FW%\WPF\UIAutomationClient.dll" set "FW=%WINDIR%\Microsoft.NET\Framework\v4.0.30319"
set "OUT=%TEMP%\SpotifySkip-source"
if not exist "%OUT%" mkdir "%OUT%"

"%CSC%" /nologo /codepage:65001 /r:"%FW%\System.Runtime.dll" /r:"%FW%\System.Runtime.WindowsRuntime.dll" /r:"%WINDIR%\System32\WinMetadata\Windows.Foundation.winmd" /r:"%WINDIR%\System32\WinMetadata\Windows.Media.winmd" /target:winexe /platform:x64 /win32icon:SpotifySkip.ico /optimize+ /out:"%OUT%\SpotifySkip.exe" /r:System.Windows.Forms.dll /r:System.Drawing.dll /r:"%FW%\WPF\UIAutomationClient.dll" /r:"%FW%\WPF\UIAutomationTypes.dll" /r:"%FW%\WPF\WindowsBase.dll" SpotifySkipTray.cs
if errorlevel 1 (
  pause
  exit /b 1
)
start "" "%OUT%\SpotifySkip.exe"
