@echo off
setlocal EnableDelayedExpansion

:: ============================================================================
:: GammaSandbox Automated Build & Packaging Pipeline
:: Targets:
::   1. Windows Portable Distribution (dist\GammaSandbox_Portable_win-x64 & .zip)
::   2. Windows Installer (dist\GammaSandbox_Setup_win-x64.exe via Inno Setup)
:: ============================================================================

set "ROOT_DIR=%~dp0"
if "%ROOT_DIR:~-1%"=="\" set "ROOT_DIR=%ROOT_DIR:~0,-1%"
cd /d "%ROOT_DIR%"

set "APP_VERSION=1.0.0"
if not "%~1"=="" (
    set "APP_VERSION=%~1"
)

set "DIST_DIR=%ROOT_DIR%\dist"
set "STAGING_DIR=%DIST_DIR%\staging"
set "PORTABLE_DIR=%DIST_DIR%\GammaSandbox_Portable_win-x64"
set "ENGINE_STAGING_DIR=%STAGING_DIR%\engine"
set "ENGINE_DATA_STAGING_DIR=%ENGINE_STAGING_DIR%\data"
set "GEANT4_DIR=C:\Custom\Geant4"
set "NATIVE_WORKER_DIR=%ROOT_DIR%\GammaSandbox\native\g4_worker_nai"
set "NATIVE_WORKER_EXE=%NATIVE_WORKER_DIR%\build\Release\g4_worker_nai.exe"
set "CSPROJ_PATH=%ROOT_DIR%\GammaSandbox\GammaSandbox.csproj"
set "ISS_PATH=%ROOT_DIR%\installer.iss"

echo ============================================================================
echo   GammaSandbox Packaging Pipeline v%APP_VERSION%
echo   Solution Root : %ROOT_DIR%
echo   Output Root   : %DIST_DIR%
echo ============================================================================
echo.

:: ----------------------------------------------------------------------------
:: STEP 1: Prerequisite & Environment Verification
:: ----------------------------------------------------------------------------
echo [STEP 1/6] Verifying toolchain prerequisites and loading environment...

:: 1.1 Verify and source Geant4 environment
if not exist "%GEANT4_DIR%\install\bin\geant4.bat" (
    echo [ERROR] Geant4 installation not found at %GEANT4_DIR%\install\bin\geant4.bat
    exit /b 1
)
echo  - Loading Geant4 environment from: %GEANT4_DIR%\install\bin\geant4.bat
call "%GEANT4_DIR%\install\bin\geant4.bat"
if errorlevel 1 (
    echo [ERROR] Failed to execute geant4.bat!
    exit /b 1
)

:: 1.2 Verify .NET 10 SDK
echo  - Checking .NET SDK...
where dotnet >nul 2>&1
if errorlevel 1 (
    echo [ERROR] 'dotnet' CLI tool is not installed or not in PATH!
    exit /b 1
)
for /f "tokens=*" %%v in ('dotnet --version') do set "DOTNET_VER=%%v"
echo    Detected .NET SDK: %DOTNET_VER%

:: 1.3 Verify MSVC / CMake toolchain
echo  - Checking MSVC / CMake toolchain...
set "VS_DIR="
if exist "%ProgramFiles(x86)%\Microsoft Visual Studio\Installer\vswhere.exe" (
    for /f "usebackq tokens=*" %%i in (`"%ProgramFiles(x86)%\Microsoft Visual Studio\Installer\vswhere.exe" -latest -products * -requires Microsoft.VisualStudio.Component.VC.Tools.x86.x64 -property installationPath`) do (
        set "VS_DIR=%%i"
    )
)
if not defined VS_DIR if exist "C:\Program Files\Microsoft Visual Studio\18\Community" set "VS_DIR=C:\Program Files\Microsoft Visual Studio\18\Community"
if not defined VS_DIR if exist "C:\Program Files\Microsoft Visual Studio\2022\Community" set "VS_DIR=C:\Program Files\Microsoft Visual Studio\2022\Community"

if defined VS_DIR (
    if exist "%VS_DIR%\VC\Auxiliary\Build\vcvars64.bat" (
        echo    Initializing Visual Studio x64 toolchain from: %VS_DIR%
        call "%VS_DIR%\VC\Auxiliary\Build\vcvars64.bat" >nul
    )
    if exist "%VS_DIR%\Common7\IDE\CommonExtensions\Microsoft\CMake\CMake\bin" (
        set "PATH=%VS_DIR%\Common7\IDE\CommonExtensions\Microsoft\CMake\CMake\bin;!PATH!"
    )
)

where cmake >nul 2>&1
if errorlevel 1 (
    if not exist "C:\Program Files\Microsoft Visual Studio\18\Community\Common7\IDE\CommonExtensions\Microsoft\CMake\CMake\bin\cmake.exe" (
        echo [ERROR] CMake could not be located in PATH or Visual Studio installation!
        exit /b 1
    )
)

:: 1.4 Verify Inno Setup Compiler (iscc.exe)
echo  - Checking Inno Setup compiler...
set "ISCC_CMD="
where iscc.exe >nul 2>&1
if not errorlevel 1 set "ISCC_CMD=iscc.exe"
if "%ISCC_CMD%"=="" if exist "C:\Program Files (x86)\Inno Setup 6\ISCC.exe" set "ISCC_CMD=C:\Program Files (x86)\Inno Setup 6\ISCC.exe"
if "%ISCC_CMD%"=="" if exist "C:\Program Files\Inno Setup 6\ISCC.exe" set "ISCC_CMD=C:\Program Files\Inno Setup 6\ISCC.exe"
if "%ISCC_CMD%"=="" if exist "C:\Program Files (x86)\Inno Setup 5\ISCC.exe" set "ISCC_CMD=C:\Program Files (x86)\Inno Setup 5\ISCC.exe"
if "%ISCC_CMD%"=="" if exist "C:\Program Files\Inno Setup 5\ISCC.exe" set "ISCC_CMD=C:\Program Files\Inno Setup 5\ISCC.exe"

if "%ISCC_CMD%"=="" (
    echo [ERROR] Inno Setup compiler ISCC.exe not found!
    echo Please install Inno Setup 6: https://jrsoftware.org/isdl.php or add ISCC.exe to PATH.
    exit /b 1
)
echo    Found Inno Setup Compiler: "%ISCC_CMD%"
echo    Prerequisites verified successfully.
echo.

:: ----------------------------------------------------------------------------
:: STEP 2: Compile Native Geant4 Headless Worker
:: ----------------------------------------------------------------------------
echo [STEP 2/6] Compiling Native Geant4 Headless Worker (g4_worker_nai)...
if not exist "%NATIVE_WORKER_DIR%\build.bat" (
    echo [ERROR] Native build script not found: %NATIVE_WORKER_DIR%\build.bat
    exit /b 1
)

call "%NATIVE_WORKER_DIR%\build.bat"
if errorlevel 1 (
    echo [ERROR] Native worker build failed!
    exit /b 1
)
cd /d "%ROOT_DIR%"

if not exist "%NATIVE_WORKER_EXE%" (
    echo [ERROR] Worker binary was not generated: %NATIVE_WORKER_EXE%
    exit /b 1
)
echo [SUCCESS] Native worker binary verified at: %NATIVE_WORKER_EXE%
echo.

:: ----------------------------------------------------------------------------
:: STEP 3: Publish C# Avalonia Application
:: ----------------------------------------------------------------------------
echo [STEP 3/6] Publishing C# Avalonia Application (.NET 10 self-contained win-x64)...
if not exist "%CSPROJ_PATH%" (
    echo [ERROR] Project file not found: %CSPROJ_PATH%
    exit /b 1
)

if not exist "%DIST_DIR%" mkdir "%DIST_DIR%"
if not exist "%STAGING_DIR%" mkdir "%STAGING_DIR%"

dotnet publish "%CSPROJ_PATH%" -c Release -r win-x64 --self-contained true -o "%STAGING_DIR%"
if errorlevel 1 (
    echo [ERROR] dotnet publish failed!
    exit /b 1
)
echo [SUCCESS] .NET publish completed into: %STAGING_DIR%
echo.

:: ----------------------------------------------------------------------------
:: STEP 4: Assembly & Structure Layout
:: ----------------------------------------------------------------------------
echo [STEP 4/6] Assembling distribution payload...

:: 4.1 Native engine executable and runtime DLLs
if not exist "%ENGINE_STAGING_DIR%" mkdir "%ENGINE_STAGING_DIR%"

echo  - Copying g4_worker_nai.exe...
copy /Y "%NATIVE_WORKER_EXE%" "%ENGINE_STAGING_DIR%\" >nul

echo  - Copying Geant4 unmanaged runtime DLLs...
copy /Y "%GEANT4_DIR%\install\bin\G4*.dll" "%ENGINE_STAGING_DIR%\" >nul
copy /Y "%GEANT4_DIR%\install\bin\msvcp140*.dll" "%ENGINE_STAGING_DIR%\" >nul
copy /Y "%GEANT4_DIR%\install\bin\vcruntime140*.dll" "%ENGINE_STAGING_DIR%\" >nul
copy /Y "%GEANT4_DIR%\install\bin\concrt140*.dll" "%ENGINE_STAGING_DIR%\" >nul

:: 4.2 Minimal Geant4 Datasets (EMLOW, ENSDFSTATE, PhotonEvaporation, RadioactiveDecay)
if not exist "%ENGINE_DATA_STAGING_DIR%" mkdir "%ENGINE_DATA_STAGING_DIR%"
echo  - Syncing minimal Geant4 datasets to engine\data...
for %%d in (G4EMLOW8.8 G4ENSDFSTATE3.0 PhotonEvaporation6.1.2 RadioactiveDecay6.1.2) do (
    if exist "%GEANT4_DIR%\install\share\Geant4\data\%%d" (
        robocopy "%GEANT4_DIR%\install\share\Geant4\data\%%d" "%ENGINE_DATA_STAGING_DIR%\%%d" /E /NFL /NDL /NJH /NJS /nc /ns /np
        if !errorlevel! GEQ 8 (
            echo [ERROR] Failed to copy dataset %%d!
            exit /b 1
        )
    ) else (
        echo [WARNING] Geant4 dataset %%d not found at %GEANT4_DIR%\install\share\Geant4\data\%%d
    )
)

:: 4.3 Essential data files
if not exist "%STAGING_DIR%\data" mkdir "%STAGING_DIR%\data"
if exist "%ROOT_DIR%\GammaSandbox\data\radionuclides.json" (
    echo  - Copying data\radionuclides.json...
    copy /Y "%ROOT_DIR%\GammaSandbox\data\radionuclides.json" "%STAGING_DIR%\data\" >nul
)

:: 4.4 Documentation and License
if exist "%ROOT_DIR%\README.md" (
    echo  - Bundling README.md...
    copy /Y "%ROOT_DIR%\README.md" "%STAGING_DIR%\" >nul
)
if exist "%ROOT_DIR%\LICENSE" (
    echo  - Bundling LICENSE...
    copy /Y "%ROOT_DIR%\LICENSE" "%STAGING_DIR%\" >nul
)
echo [SUCCESS] Staging layout successfully prepared.
echo.

:: ----------------------------------------------------------------------------
:: STEP 5: Generate Portable Distribution
:: ----------------------------------------------------------------------------
echo [STEP 5/6] Generating Portable Distribution...
if not exist "%PORTABLE_DIR%" mkdir "%PORTABLE_DIR%"

echo  - Mirroring staged files to portable directory: %PORTABLE_DIR%
robocopy "%STAGING_DIR%" "%PORTABLE_DIR%" /MIR /NFL /NDL /NJH /NJS /nc /ns /np
if !errorlevel! GEQ 8 (
    echo [ERROR] Failed to mirror staged payload into portable directory!
    exit /b 1
)

echo  - Compressing portable distribution into ZIP...
set "ZIP_TARGET=%DIST_DIR%\GammaSandbox_Portable_win-x64.zip"

powershell -NoProfile -ExecutionPolicy Bypass -Command "$ErrorActionPreference = 'Stop'; Write-Host '   Creating ZIP archive: %ZIP_TARGET%...'; Compress-Archive -Path '%PORTABLE_DIR%' -DestinationPath '%ZIP_TARGET%' -CompressionLevel Fastest -Force; Write-Host '   ZIP archive created successfully.'"
if errorlevel 1 (
    echo [ERROR] ZIP compression failed!
    exit /b 1
)
echo [SUCCESS] Portable distribution generated:
echo   - Directory: %PORTABLE_DIR%
echo   - Archive  : %ZIP_TARGET%
echo.

:: ----------------------------------------------------------------------------
:: STEP 6: Build Installer
:: ----------------------------------------------------------------------------
echo [STEP 6/6] Compiling Windows Installer via Inno Setup...
if not exist "%ISS_PATH%" (
    echo [ERROR] Inno Setup script not found: %ISS_PATH%
    exit /b 1
)

set "SETUP_TARGET=%DIST_DIR%\GammaSandbox_Setup_win-x64.exe"

"%ISCC_CMD%" /Qp /DMyAppVersion="%APP_VERSION%" /DSourceDir="%STAGING_DIR%" /DOutputDir="%DIST_DIR%" /DOutputBaseFilename="GammaSandbox_Setup_win-x64" "%ISS_PATH%"
if errorlevel 1 (
    echo [ERROR] Inno Setup compilation failed!
    exit /b 1
)

echo [SUCCESS] Windows Installer generated:
echo   - Installer: %SETUP_TARGET%
echo.

:: Clean up temporary staging directory
if exist "%STAGING_DIR%" (
    echo  - Cleaning up temporary staging directory...
    rmdir /s /q "%STAGING_DIR%"
)

:: ----------------------------------------------------------------------------
:: Build Summary
:: ----------------------------------------------------------------------------
echo ============================================================================
echo   BUILD AND PACKAGING COMPLETE!
echo ============================================================================
echo   1. Portable Folder   : %PORTABLE_DIR%
echo   2. Portable ZIP      : %ZIP_TARGET%
echo   3. Installer Setup   : %SETUP_TARGET%
echo ============================================================================

endlocal
exit /b 0
