@echo off
"%~dp0BatteryMonitor.exe" --install-autostart
start "" "%~dp0BatteryMonitor.exe"
echo Autostart enabled.
timeout /t 3 >nul
