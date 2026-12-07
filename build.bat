@echo off
cd /d "%~dp0"
set CSC="%WINDIR%\Microsoft.NET\Framework64\v4.0.30319\csc.exe"
set OPTS=/nologo /target:winexe /platform:x64 /codepage:65001 /r:System.Windows.Forms.dll /r:System.Drawing.dll
if not exist battery.ico (
  %CSC% %OPTS% /out:"%TEMP%\bm_icon.exe" BatteryMonitor.cs || goto fail
  "%TEMP%\bm_icon.exe" --make-icon "%~dp0battery.ico"
  del "%TEMP%\bm_icon.exe"
)
%CSC% %OPTS% /win32icon:battery.ico /out:BatteryMonitor.exe BatteryMonitor.cs || goto fail
echo Done: BatteryMonitor.exe
exit /b 0
:fail
pause
exit /b 1
