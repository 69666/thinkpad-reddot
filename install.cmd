@echo off
setlocal enabledelayedexpansion
cd /d "%~dp0"
call :main > "%~dp0install.log" 2>&1
type "%~dp0install.log"
echo.
echo (Log saved to install.log. You can close this window.)
pause
exit /b

:main
echo === ThinkPad Red Dot Off - installer ===
fltmc >nul 2>&1
if errorlevel 1 (
  echo ERROR: not running as administrator.
  echo Right-click install.cmd and choose "Run as administrator".
  exit /b 1
)
echo [1/2] Admin OK. Turning red dot OFF now (this loads the WinRing0 driver)...
"%~dp0LedDot.exe" off
set rc=!errorlevel!
echo LedDot.exe exit code: !rc!
if not "!rc!"=="0" (
  echo ERROR: LedDot.exe failed ^(rc=!rc!^). Not registering autostart.
  exit /b 1
)
echo [2/2] Registering scheduled task "ThinkPad Red Dot Off" ...
schtasks /Create /TN "ThinkPad Red Dot Off" /XML "%~dp0task.xml" /F
if errorlevel 1 (
  echo First attempt failed, retrying with /RU SYSTEM ...
  schtasks /Create /TN "ThinkPad Red Dot Off" /RU SYSTEM /XML "%~dp0task.xml" /F
)
if errorlevel 1 (
  echo ERROR: could not register the scheduled task.
  exit /b 1
)
echo.
echo DONE. The red dot is off now and will stay off after reboot, logon and wake-from-sleep.
exit /b 0
