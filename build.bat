@echo off
REM ZedCopy Portable - build via double-click (Windows)
REM Calls build.ps1 with -ExecutionPolicy Bypass, so there is no
REM need to change the system execution policy and no signed
REM script is required. All arguments are passed to build.ps1.
REM Example: build.bat -BuildOnly
powershell -NoProfile -ExecutionPolicy Bypass -File "%~dp0build.ps1" %*
if errorlevel 1 (
  echo.
  echo Build FAILED. See the error message above.
  pause
  exit /b 1
)
echo.
echo Build DONE. Run dist\ZedCopy.exe
pause
