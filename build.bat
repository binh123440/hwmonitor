@echo off
setlocal EnableExtensions EnableDelayedExpansion

cd /d "%~dp0"

set "PROJECT=LiteTelemetryMonitor.csproj"
set "RID=win-x64"
set "CONFIG=Release"
set "ARTIFACT_ROOT=artifacts"
set "BUILD_ID="

for /f %%I in ('powershell -NoProfile -Command "Get-Date -Format yyyyMMdd-HHmmss"') do set "BUILD_ID=%%I"
if "%BUILD_ID%"=="" set "BUILD_ID=run-%RANDOM%"

set "OUT_ROOT=%ARTIFACT_ROOT%\%BUILD_ID%"

if not exist "%PROJECT%" (
  echo [ERROR] Could not find %PROJECT% in current folder.
  echo Run this script from project root.
  goto :end_error
)

where dotnet >nul 2>nul
if errorlevel 1 (
  echo [ERROR] dotnet CLI not found.
  echo Install .NET 8 SDK first: winget install Microsoft.DotNet.SDK.8
  goto :end_error
)

if not exist "%ARTIFACT_ROOT%" mkdir "%ARTIFACT_ROOT%" >nul 2>nul
if not exist "%OUT_ROOT%" mkdir "%OUT_ROOT%" >nul 2>nul
if not exist "%OUT_ROOT%\bin" mkdir "%OUT_ROOT%\bin" >nul 2>nul
if not exist "%OUT_ROOT%\obj" mkdir "%OUT_ROOT%\obj" >nul 2>nul

echo ==============================================
echo LiteTelemetryMonitor build script
echo Project : %PROJECT%
echo Config  : %CONFIG%
echo Runtime : %RID%
echo Output root : %OUT_ROOT%
echo Build output path : %OUT_ROOT%\bin
echo Intermediate path : %OUT_ROOT%\obj
echo ==============================================
echo.
echo Select publish mode:
echo   1. Framework-dependent ^(smaller, requires .NET runtime on target PC^)
echo   2. Self-contained single-file ^(larger, no .NET runtime required^)
echo   3. Build both
echo.

set "CHOICE="
set /p "CHOICE=Enter choice [1/2/3] (default 3): "
if "%CHOICE%"=="" set "CHOICE=3"

if "%CHOICE%"=="1" (
  call :publish_fd
  if errorlevel 1 goto :end_error
  goto :done
)

if "%CHOICE%"=="2" (
  call :publish_sc
  if errorlevel 1 goto :end_error
  goto :done
)

if "%CHOICE%"=="3" (
  call :publish_fd
  if errorlevel 1 goto :end_error
  call :publish_sc
  if errorlevel 1 goto :end_error
  goto :done
)

echo [ERROR] Invalid choice: %CHOICE%
goto :end_error

:publish_fd
set "OUT_DIR=%OUT_ROOT%\%RID%-fd"
echo.
echo [INFO] Publishing framework-dependent build...
dotnet publish "%PROJECT%" -c %CONFIG% -r %RID% --self-contained false -o "%OUT_DIR%" "/p:BaseOutputPath=%OUT_ROOT%\bin/" "/p:BaseIntermediateOutputPath=%OUT_ROOT%\obj/"
if errorlevel 1 (
  echo [ERROR] Framework-dependent publish failed.
  exit /b 1
)
call :copy_presentmon "%OUT_DIR%"
echo [OK] Output: %CD%\%OUT_DIR%
exit /b 0

:publish_sc
set "OUT_DIR=%OUT_ROOT%\%RID%-sc-single"
echo.
echo [INFO] Publishing self-contained single-file build...
dotnet publish "%PROJECT%" -c %CONFIG% -r %RID% --self-contained true /p:PublishSingleFile=true /p:IncludeNativeLibrariesForSelfExtract=true /p:DebugType=None /p:DebugSymbols=false -o "%OUT_DIR%" "/p:BaseOutputPath=%OUT_ROOT%\bin/" "/p:BaseIntermediateOutputPath=%OUT_ROOT%\obj/"
if errorlevel 1 (
  echo [ERROR] Self-contained publish failed.
  exit /b 1
)
call :copy_presentmon "%OUT_DIR%"
echo [OK] Output: %CD%\%OUT_DIR%
exit /b 0

:copy_presentmon
set "TARGET_DIR=%~1"
if exist "tools\PresentMon.exe" (
  if not exist "%TARGET_DIR%\tools" mkdir "%TARGET_DIR%\tools" >nul 2>nul
  copy /Y "tools\PresentMon.exe" "%TARGET_DIR%\tools\PresentMon.exe" >nul
  if errorlevel 1 (
    echo [WARN] Could not copy tools\PresentMon.exe to %TARGET_DIR%\tools.
  ) else (
    echo [INFO] Copied PresentMon.exe to %TARGET_DIR%\tools.
  )
) else (
  echo [INFO] tools\PresentMon.exe not found. FPS can still be set manually in app.
)
exit /b 0

:done
echo.
echo Build finished.
echo All build outputs are under: %CD%\%OUT_ROOT%
goto :end_ok

:end_error
echo.
echo Build failed.
pause
exit /b 1

:end_ok
pause
exit /b 0
