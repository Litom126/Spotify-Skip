@echo off
setlocal
cd /d "%~dp0"

where py >nul 2>nul
if errorlevel 1 (
  echo Python launcher was not found. Install Python 3 from python.org, then run this file again.
  pause
  exit /b 1
)

echo Preparing the required Python package...
py -3 -m pip install --user -r requirements.txt
if errorlevel 1 (
  echo Could not install the dependency. Check your internet connection and Python installation.
  pause
  exit /b 1
)

echo Starting Spotify ad monitor. Press Ctrl+C in this window to stop.
py -3 spotify_ad_restart.py
if errorlevel 1 pause
