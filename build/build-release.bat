@echo off
setlocal EnableDelayedExpansion

:: ============================================================================
:: GammaSandbox Automated Release & Packaging Pipeline
:: Layout:
::   build/build-release.bat  - Automated one-click release script
::   build/InnoSetup.iss      - Inno Setup 6 64-bit installer definition
:: Targets:
::   dist\<App>-v<Version>-Setup.exe
:: ============================================================================

:: ----------------------------------------------------------------------------
:: STEP 0: Execution Agnostic Path Anchoring & Version Initialization
:: ----------------------------------------------------------------------------
set "BUILD_DIR=%~dp0"
if "%BUILD_DIR:~-1%"=="\" set "BUILD_DIR=%BUILD_DIR:~0,-1%"
for %%I in ("%BUILD_DIR%\..") do set "ROOT_DIR=%%~fI"
cd /d "%ROOT_DIR%"

set "APP_NAME=GammaSandbox"
set "DEFAULT_VERSION=1.0.0"
set "APP_VERSION=%DEFAULT_VERSION%"

set "CSPROJ_PATH=%ROOT_DIR%\GammaSandbox\GammaSandbox.csproj"
set "ISS_PATH=%BUILD_DIR%\InnoSetup.iss"
set "DIST_DIR=%ROOT_DIR%\dist"
set "STAGING_DIR=%DIST_DIR%\staging"
set "ENGINE_STAGING_DIR=%STAGING_DIR%\engine"
set "ENGINE_DATA_STAGING_DIR=%ENGINE_STAGING_DIR%\data"
if not defined GEANT4_DIR set "GEANT4_DIR=C:\Custom\Geant4"
set "NATIVE_WORKER_DIR=%ROOT_DIR%\GammaSandbox\native\g4_worker_nai"
set "NATIVE_WORKER_BUILD_DIR=%NATIVE_WORKER_DIR%\build"
if defined GS_NATIVE_BUILD_DIR set "NATIVE_WORKER_BUILD_DIR=%GS_NATIVE_BUILD_DIR%"
if "%NATIVE_WORKER_BUILD_DIR:~-1%"=="\" set "NATIVE_WORKER_BUILD_DIR=%NATIVE_WORKER_BUILD_DIR:~0,-1%"
set "NATIVE_WORKER_EXE=%NATIVE_WORKER_BUILD_DIR%\Release\g4_worker_nai.exe"
set "NATIVE_EXPORTER_EXE=%NATIVE_WORKER_BUILD_DIR%\Release\g4_geometry_export.exe"

:: Dynamic Versioning: read argument override or extract from GammaSandbox.csproj
if not "%~1"=="" (
    set "APP_VERSION=%~1"
) else (
    if exist "%CSPROJ_PATH%" (
        for /f "usebackq delims=" %%v in (`powershell -NoProfile -Command "(Select-Xml -Path '%CSPROJ_PATH%' -XPath '//Version').Node.InnerText" 2^>nul`) do (
            if not "%%v"=="" set "APP_VERSION=%%v"
        )
    )
)

set "SETUP_EXE=%DIST_DIR%\%APP_NAME%-v%APP_VERSION%-Setup.exe"
set "OUTPUT_SETUP_BASE=%APP_NAME%-v%APP_VERSION%-Setup"

echo ============================================================================
echo   %APP_NAME% Automated Release Pipeline v%APP_VERSION%
echo   Solution Root : %ROOT_DIR%
echo   Build Scripts : %BUILD_DIR%
echo   Deliverables  : %DIST_DIR%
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

:: 1.2 Verify .NET SDK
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
)

if not defined CMAKE_EXE for /f "delims=" %%I in ('where cmake.exe 2^>nul') do if not defined CMAKE_EXE set "CMAKE_EXE=%%I"
if not defined CMAKE_EXE if defined VS_DIR if exist "%VS_DIR%\Common7\IDE\CommonExtensions\Microsoft\CMake\CMake\bin\cmake.exe" set "CMAKE_EXE=%VS_DIR%\Common7\IDE\CommonExtensions\Microsoft\CMake\CMake\bin\cmake.exe"
if not defined CMAKE_EXE (
    echo [ERROR] CMake not found. Add it to PATH or set CMAKE_EXE.
    exit /b 1
)
"%CMAKE_EXE%" --version >nul 2>&1
if errorlevel 1 (
    echo [ERROR] Cannot run CMake: %CMAKE_EXE%
    exit /b 1
)
:: Pass these environment variables through to the native build script.
set "VS_VERSION=unknown"
if defined VisualStudioVersion set "VS_VERSION=%VisualStudioVersion%"
if not defined CMAKE_GENERATOR if "%VS_VERSION:~0,2%"=="18" set "CMAKE_GENERATOR=Visual Studio 18 2026"
if not defined CMAKE_GENERATOR if "%VS_VERSION:~0,2%"=="17" set "CMAKE_GENERATOR=Visual Studio 17 2022"
echo    CMake executable: %CMAKE_EXE%
if defined CMAKE_GENERATOR echo    CMake generator: %CMAKE_GENERATOR%
where dumpbin.exe >nul 2>&1
if errorlevel 1 (
    echo [ERROR] MSVC dumpbin.exe is required to stage the native runtime dependency closure.
    exit /b 1
)

:: 1.4 Detect Inno Setup Compiler (ISCC.exe)
echo  - Checking Inno Setup compiler...
set "ISCC_CMD="
where iscc.exe >nul 2>&1
if not errorlevel 1 set "ISCC_CMD=iscc.exe"
if "%ISCC_CMD%"=="" if exist "%ProgramFiles(x86)%\Inno Setup 6\ISCC.exe" set "ISCC_CMD=%ProgramFiles(x86)%\Inno Setup 6\ISCC.exe"
if "%ISCC_CMD%"=="" if exist "%ProgramFiles%\Inno Setup 6\ISCC.exe" set "ISCC_CMD=%ProgramFiles%\Inno Setup 6\ISCC.exe"
if "%ISCC_CMD%"=="" if exist "%ProgramFiles(x86)%\Inno Setup 5\ISCC.exe" set "ISCC_CMD=%ProgramFiles(x86)%\Inno Setup 5\ISCC.exe"
if "%ISCC_CMD%"=="" if exist "%ProgramFiles%\Inno Setup 5\ISCC.exe" set "ISCC_CMD=%ProgramFiles%\Inno Setup 5\ISCC.exe"
if "%ISCC_CMD%"=="" if exist "C:\Program Files (x86)\Inno Setup 6\ISCC.exe" set "ISCC_CMD=C:\Program Files (x86)\Inno Setup 6\ISCC.exe"
if "%ISCC_CMD%"=="" if exist "C:\Program Files\Inno Setup 6\ISCC.exe" set "ISCC_CMD=C:\Program Files\Inno Setup 6\ISCC.exe"

if defined ISCC_CMD (
    echo    Found Inno Setup Compiler: "%ISCC_CMD%"
) else (
    echo [ERROR] Inno Setup compiler ^(ISCC.exe^) not found. Setup installer cannot be generated.
    exit /b 1
)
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
if not exist "%NATIVE_EXPORTER_EXE%" (
    echo [ERROR] Geometry exporter binary was not generated: %NATIVE_EXPORTER_EXE%
    exit /b 1
)
echo [SUCCESS] Native worker binary verified at: %NATIVE_WORKER_EXE%
echo [SUCCESS] Native geometry exporter verified at: %NATIVE_EXPORTER_EXE%
echo.

:: ----------------------------------------------------------------------------
:: STEP 3: Clean Slate (Wipe & Recreate dist/ and staging/)
:: ----------------------------------------------------------------------------
echo [STEP 3/6] Preparing clean release workspace...
if exist "%DIST_DIR%" (
    echo  - Wiping previous dist directory...
    rmdir /s /q "%DIST_DIR%" 2>nul
)
if exist "%DIST_DIR%" (
    del /f /q /s "%DIST_DIR%\*" 2>nul
    for /d %%p in ("%DIST_DIR%\*") do rmdir /s /q "%%p" 2>nul
)
mkdir "%DIST_DIR%"
mkdir "%STAGING_DIR%"
echo [SUCCESS] Clean slate prepared at: %DIST_DIR%
echo.

:: ----------------------------------------------------------------------------
:: STEP 4: Publish C# Avalonia Application & Assemble Staging Layout
:: ----------------------------------------------------------------------------
echo [STEP 4/6] Publishing C# Avalonia Application (.NET 10 win-x64)...
if not exist "%CSPROJ_PATH%" (
    echo [ERROR] Project file not found: %CSPROJ_PATH%
    exit /b 1
)

:: Clear MSVC vcvars Platform=x64 so MSBuild uses the project's AnyCPU obj/bin paths,
:: and disable shared Roslyn/MSBuild compiler servers to prevent CS2012 file-lock races.
set "Platform="
:: Wipe Release win-x64 intermediates so MSBuild cannot skip CoreCompile and silently skip
:: Avalonia's TargetsTriggeredByCompilation hook (CompileAvaloniaXaml).
echo  - Cleaning Release win-x64 intermediate/output directories...
if exist "%ROOT_DIR%\GammaSandbox\obj\Release\net10.0\win-x64" rmdir /s /q "%ROOT_DIR%\GammaSandbox\obj\Release\net10.0\win-x64"
if exist "%ROOT_DIR%\GammaSandbox\bin\Release\net10.0\win-x64" rmdir /s /q "%ROOT_DIR%\GammaSandbox\bin\Release\net10.0\win-x64"
if exist "%ROOT_DIR%\GammaSandbox\obj\Release\net10.0\win-x64" (
    echo [ERROR] Failed to clean GammaSandbox\obj\Release\net10.0\win-x64!
    exit /b 1
)
:: Enforce English-Only Resources: pass SatelliteResourceLanguages=en-US
dotnet publish "%CSPROJ_PATH%" -c Release -r win-x64 --self-contained true --disable-build-servers -m:1 -p:UseSharedCompilation=false -p:SatelliteResourceLanguages=en-US -p:Version="%APP_VERSION%" -o "%STAGING_DIR%"
if errorlevel 1 (
    echo [ERROR] dotnet publish failed!
    exit /b 1
)
:: Keep the literal XAML marker names out of cmd's delayed variable expansion.
powershell -NoProfile -ExecutionPolicy Bypass -File "%BUILD_DIR%\verify-avalonia-xaml.ps1" -AssemblyPath "%STAGING_DIR%\GammaSandbox.dll"
if errorlevel 1 (
    echo [ERROR] Avalonia XAML compilation verification failed for %STAGING_DIR%\GammaSandbox.dll!
    exit /b 1
)
echo    * Verified precompiled Avalonia XAML IL in GammaSandbox.dll.

:: Additional purge step for any satellite resource folders
echo  - Enforcing English-only satellite resources (purging localized folders)...
for /d %%D in ("%STAGING_DIR%\*") do (
    if exist "%%D\*resources.dll" (
        set "FOLDERNAME=%%~nxD"
        if /i not "!FOLDERNAME!"=="en" if /i not "!FOLDERNAME!"=="en-US" (
            echo    Purging satellite directory: %%~nxD
            rmdir /s /q "%%D"
        )
    )
)

echo  - Assembling distribution payload into staging...
if not exist "%ENGINE_STAGING_DIR%" mkdir "%ENGINE_STAGING_DIR%"

:: 4.1 Native engine executables and runtime DLLs (Qt stays separate and optional)
echo    * Copying g4_worker_nai.exe...
copy /Y "%NATIVE_WORKER_EXE%" "%ENGINE_STAGING_DIR%\" >nul
if errorlevel 1 exit /b 1

echo    * Copying g4_geometry_export.exe...
copy /Y "%NATIVE_EXPORTER_EXE%" "%ENGINE_STAGING_DIR%\" >nul
if errorlevel 1 exit /b 1

echo    * Copying the worker's transitive native runtime DLL dependencies...
powershell -NoProfile -ExecutionPolicy Bypass -File "%BUILD_DIR%\stage-native-runtime.ps1" -WorkerPath "%NATIVE_WORKER_EXE%" -RuntimeDirectory "%GEANT4_DIR%\install\bin" -Destination "%ENGINE_STAGING_DIR%"
if errorlevel 1 (
    echo [ERROR] Failed to stage the native worker runtime dependency closure!
    exit /b 1
)

echo    * Copying the geometry exporter's transitive native runtime DLL dependencies...
powershell -NoProfile -ExecutionPolicy Bypass -File "%BUILD_DIR%\stage-native-runtime.ps1" -WorkerPath "%NATIVE_EXPORTER_EXE%" -RuntimeDirectory "%GEANT4_DIR%\install\bin" -Destination "%ENGINE_STAGING_DIR%"
if errorlevel 1 (
    echo [ERROR] Failed to stage the geometry exporter runtime dependency closure!
    exit /b 1
)

echo    * Verifying engine\ contains no Qt or Geant4 visualization/OpenGL plugins...
powershell -NoProfile -ExecutionPolicy Bypass -Command "$bad = Get-ChildItem -LiteralPath '%ENGINE_STAGING_DIR%' -Filter '*.dll' | Where-Object { $_.Name -match '^(Qt\d|G4OpenGL|G4ToolsSG|G4vis_|G4FR|G4VRML|G4RayTracer|G4GMocren|G4Tree|G4interfaces|G4modeling|opengl32|libEGL|libGLES)' }; if ($bad) { throw ('Unexpected GUI/vis DLLs staged in engine\: ' + ($bad.Name -join ', ')) }"
if errorlevel 1 exit /b 1

:: 4.2 Minimal Geant4 Datasets (EMLOW, ENSDFSTATE, PhotonEvaporation, RadioactiveDecay)
if not exist "%ENGINE_DATA_STAGING_DIR%" mkdir "%ENGINE_DATA_STAGING_DIR%"
echo    * Syncing minimal Geant4 datasets to engine\data...
set "EMLOW_SRC=%GEANT4_DIR%\install\share\Geant4\data\G4EMLOW8.8"
set "EMLOW_EXCLUDE_DIRS="
for %%x in (dna microelec dpwa JAEAESData pixe pixe_ANSTO XRayReflection_data fluor_ANSTO fluor_Bearden fluor_XDB_EADL) do (
    set "EMLOW_EXCLUDE_DIRS=!EMLOW_EXCLUDE_DIRS! "%EMLOW_SRC%\%%x""
)
for %%d in (G4EMLOW8.8 G4ENSDFSTATE3.0 PhotonEvaporation6.1.2 RadioactiveDecay6.1.2) do (
    if exist "%GEANT4_DIR%\install\share\Geant4\data\%%d" (
        if /i "%%d"=="G4EMLOW8.8" (
            robocopy "%GEANT4_DIR%\install\share\Geant4\data\%%d" "%ENGINE_DATA_STAGING_DIR%\%%d" /E /XD !EMLOW_EXCLUDE_DIRS! /NFL /NDL /NJH /NJS /nc /ns /np
        ) else (
            robocopy "%GEANT4_DIR%\install\share\Geant4\data\%%d" "%ENGINE_DATA_STAGING_DIR%\%%d" /E /NFL /NDL /NJH /NJS /nc /ns /np
        )
        if !errorlevel! GEQ 8 (
            echo [ERROR] Failed to copy dataset %%d!
            exit /b 1
        )
    ) else (
        echo [WARNING] Geant4 dataset %%d not found at %GEANT4_DIR%\install\share\Geant4\data\%%d
    )
)

:: 4.3 Essential data files are staged by dotnet publish.
if not exist "%STAGING_DIR%\data\radionuclides.json" (
    echo [ERROR] dotnet publish did not stage data\radionuclides.json!
    exit /b 1
)
for %%f in (detector-nai.gsx.json source-cs137.gsx.json environment-shield.gsx.json USER_MODELS.md) do (
    if not exist "%STAGING_DIR%\data\examples\%%f" (
        echo [ERROR] dotnet publish did not stage data\examples\%%f!
        exit /b 1
    )
)
echo    * Verified published user models and guide in data\examples.
for %%f in (detectors.json environments.json containers.json encapsulations.json source_presets.json README.md) do (
    if not exist "%STAGING_DIR%\data\presets\%%f" (
        echo [ERROR] dotnet publish did not stage data\presets\%%f!
        exit /b 1
    )
)
echo    * Verified published preset catalogs and guide in data\presets.

:: 4.4 Documentation and notices for the portable payload
if exist "%ROOT_DIR%\README.md" (
    echo    * Bundling README.md...
    copy /Y "%ROOT_DIR%\README.md" "%STAGING_DIR%\" >nul
)
for %%f in (LICENSE THIRD-PARTY-NOTICES.txt CITATION.cff RELEASE_NOTES.md CHANGELOG.md) do (
    if exist "%ROOT_DIR%\%%f" (
        echo    * Bundling %%f...
        copy /Y "%ROOT_DIR%\%%f" "%STAGING_DIR%\" >nul
        if errorlevel 1 exit /b 1
    )
)
echo [SUCCESS] Staging layout successfully assembled.
echo.

:: ----------------------------------------------------------------------------
:: STEP 5: Compile Inno Setup Windows Installer & Final Cleanup
:: ----------------------------------------------------------------------------
echo [STEP 5/6] Generating Windows Installer (%SETUP_EXE%) and finalizing deliverables...
if not exist "%ISS_PATH%" (
    echo [ERROR] Inno Setup script not found at: %ISS_PATH%
    exit /b 1
)
echo  - Compiling installer with Inno Setup: %ISS_PATH%
"%ISCC_CMD%" /Qp /DMyAppName="%APP_NAME%" /DMyAppVersion="%APP_VERSION%" /DSourceDir="%STAGING_DIR%" /DOutputDir="%DIST_DIR%" /DOutputBaseFilename="%OUTPUT_SETUP_BASE%" "%ISS_PATH%"
if errorlevel 1 (
    echo [ERROR] Inno Setup compilation failed!
    exit /b 1
)
echo [SUCCESS] Setup installer generated: %SETUP_EXE%

:: Cleanup staging directory unless KEEP_STAGING=1 is requested for inspection
if /i "%KEEP_STAGING%"=="1" (
    echo  - Keeping staging directory ^(KEEP_STAGING=1^): %STAGING_DIR%
) else if exist "%STAGING_DIR%" (
    echo  - Cleaning up temporary staging directory...
    rmdir /s /q "%STAGING_DIR%"
)

:: ----------------------------------------------------------------------------
:: STEP 6: Clear & Refresh Windows Icon Cache
:: ----------------------------------------------------------------------------
echo.
echo [STEP 6/6] Refreshing Windows shell icon cache...
if /i "%SKIP_ICON_CACHE_REFRESH%"=="1" (
    echo  - Skipping Windows icon cache refresh ^(SKIP_ICON_CACHE_REFRESH=1^).
) else if exist "%BUILD_DIR%\refresh-icon-cache.ps1" (
    powershell -NoProfile -ExecutionPolicy Bypass -File "%BUILD_DIR%\refresh-icon-cache.ps1"
    if errorlevel 1 (
        echo [WARNING] Icon cache refresh reported an issue; release artifacts are unaffected.
    ) else (
        echo [SUCCESS] Windows icon cache refreshed.
    )
) else (
    echo [WARNING] Helper script not found: %BUILD_DIR%\refresh-icon-cache.ps1
)

:: ----------------------------------------------------------------------------
:: Build Summary
:: ----------------------------------------------------------------------------
echo.
echo ============================================================================
echo   RELEASE PACKAGING COMPLETE!
echo ============================================================================
echo   Output Folder : %DIST_DIR%
if exist "%SETUP_EXE%"    echo   [1] Setup EXE    : %SETUP_EXE%
echo ============================================================================

endlocal
exit /b 0
