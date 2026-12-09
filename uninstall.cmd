@echo off
setlocal
cd /d "%~dp0"
fltmc >nul 2>&1
if errorlevel 1 (
  echo Run as administrator: right-click uninstall.cmd -^> "Run as administrator".
  pause
  exit /b 1
)
echo Restoring red dot to ON...
"%~dp0LedDot.exe" on
echo Removing scheduled task...
schtasks /Delete /TN "ThinkPad Red Dot Off" /F
echo Removing WinRing0 driver service...
sc stop   WinRing0_1_2_0 >nul 2>&1
sc delete WinRing0_1_2_0 >nul 2>&1
sc stop   WinRing0x64     >nul 2>&1
sc delete WinRing0x64     >nul 2>&1
sc stop   WinRing0        >nul 2>&1
sc delete WinRing0        >nul 2>&1
echo.
echo Uninstalled. The red dot will light up normally again.
pause
exit /b 0
