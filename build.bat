@echo off
setlocal EnableExtensions
REM ZedCopy Portable - build, test, and publish script (Windows)
REM Supports:
REM   build.bat              (interactive, pauses on completion/error)
REM   build.bat --no-pause   (non-interactive, skips pause)
REM   build.bat -BuildOnly   (compile and test only, skip publish)
REM   build.bat -SkipTests   (publish without running unit tests)

set "ROOT_DIR=%~dp0"
set "NO_PAUSE=0"
set "PS_ARGS="

:parse_args
if "%~1"=="" goto run_build
if /I "%~1"=="--no-pause" (
    set "NO_PAUSE=1"
    set "PS_ARGS=%PS_ARGS% -NoPause"
    shift
    goto parse_args
)
if /I "%~1"=="-NoPause" (
    set "NO_PAUSE=1"
    set "PS_ARGS=%PS_ARGS% -NoPause"
    shift
    goto parse_args
)
set "PS_ARGS=%PS_ARGS% %~1"
shift
goto parse_args

:run_build
echo ============================================================
echo  ZedCopy Portable Builder (win-x64 Single-File)
echo ============================================================
echo.

powershell -NoProfile -ExecutionPolicy Bypass -File "%ROOT_DIR%scripts\publish.ps1" %PS_ARGS%
if errorlevel 1 (
    echo.
    echo [ERROR] Build or tests failed! Check the messages above.
    if "%NO_PAUSE%"=="0" pause
    exit /b 1
)

echo.
echo [OK] ZedCopy portable release is ready in dist\win-x64\
if "%NO_PAUSE%"=="0" pause
exit /b 0
