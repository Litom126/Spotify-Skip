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
if not exist dist mkdir dist
"%CSC%" /nologo /codepage:65001 /r:"%FW%\System.Runtime.dll" /r:"%FW%\System.Runtime.WindowsRuntime.dll" /r:"%WINDIR%\System32\WinMetadata\Windows.Foundation.winmd" /r:"%WINDIR%\System32\WinMetadata\Windows.Media.winmd" /target:winexe /platform:x64 /win32icon:SpotifySkip.ico /optimize+ /out:dist\SpotifySkip.exe /r:System.Windows.Forms.dll /r:System.Drawing.dll /r:"%FW%\WPF\UIAutomationClient.dll" /r:"%FW%\WPF\UIAutomationTypes.dll" /r:"%FW%\WPF\WindowsBase.dll" SpotifySkipTray.cs
if errorlevel 1 (
  pause
  exit /b 1
)
echo Built dist\SpotifySkip.exe
