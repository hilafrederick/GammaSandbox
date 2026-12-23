@echo off
setlocal
echo ======================================================================
echo   Building g4_worker_nai (Headless Geant4 Native Worker)
echo ======================================================================

set "PROJECT_DIR=%~dp0"
set "BUILD_DIR=%PROJECT_DIR%build"
if defined GS_NATIVE_BUILD_DIR set "BUILD_DIR=%GS_NATIVE_BUILD_DIR%"
if "%BUILD_DIR:~-1%"=="\" set "BUILD_DIR=%BUILD_DIR:~0,-1%"
:: Honor the caller's toolchain, then try PATH and the installed VS CMake.
if not defined CMAKE_EXE for /f "delims=" %%I in ('where cmake.exe 2^>nul') do if not defined CMAKE_EXE set "CMAKE_EXE=%%I"
if not defined CMAKE_EXE if exist "%ProgramFiles(x86)%\Microsoft Visual Studio\Installer\vswhere.exe" (
    for /f "usebackq delims=" %%I in (`"%ProgramFiles(x86)%\Microsoft Visual Studio\Installer\vswhere.exe" -latest -products * -requires Microsoft.VisualStudio.Component.VC.CMake.Project -find Common7\IDE\CommonExtensions\Microsoft\CMake\CMake\bin\cmake.exe`) do set "CMAKE_EXE=%%I"
)

if not defined CMAKE_EXE (
    echo [ERROR] CMake not found. Add it to PATH or set CMAKE_EXE.
    exit /b 1
)
"%CMAKE_EXE%" --version >nul 2>&1
if errorlevel 1 (
    echo [ERROR] Cannot run CMake: %CMAKE_EXE%
    exit /b 1
)

echo [1/3] Loading Geant4 environment...
if not defined GEANT4_DIR set "GEANT4_DIR=C:\Custom\Geant4"
if not exist "%GEANT4_DIR%\install\bin\geant4.bat" (
    echo [ERROR] Geant4 environment not found under %GEANT4_DIR%\install\bin.
    exit /b 1
)
call "%GEANT4_DIR%\install\bin\geant4.bat"
if errorlevel 1 exit /b 1

if not exist "%BUILD_DIR%" (
    mkdir "%BUILD_DIR%"
)

echo [2/3] Configuring with CMake...
:: An unset generator lets CMake select its default or reuse the build cache.
:: Only pass -G/-A on fresh configuration or after clearing a mismatched cache,
:: because Visual Studio caches omit CMAKE_GENERATOR_PLATFORM when configured with defaults.
set "CACHED_GENERATOR="
set "CACHED_PLATFORM="
if exist "%BUILD_DIR%\CMakeCache.txt" (
    for /f "tokens=1,* delims==" %%A in ('findstr /b "CMAKE_GENERATOR:INTERNAL=" "%BUILD_DIR%\CMakeCache.txt" 2^>nul') do set "CACHED_GENERATOR=%%B"
    for /f "tokens=1,* delims==" %%A in ('findstr /b "CMAKE_GENERATOR_PLATFORM:INTERNAL=" "%BUILD_DIR%\CMakeCache.txt" 2^>nul') do set "CACHED_PLATFORM=%%B"
)

if exist "%BUILD_DIR%\CMakeCache.txt" if defined CMAKE_GENERATOR if /i not "%CACHED_GENERATOR%"=="%CMAKE_GENERATOR%" (
    echo       Clearing mismatched CMake cache ^(cached "%CACHED_GENERATOR%" vs "%CMAKE_GENERATOR%"^)...
    del /f /q "%BUILD_DIR%\CMakeCache.txt" >nul 2>&1
    if exist "%BUILD_DIR%\CMakeFiles" rmdir /s /q "%BUILD_DIR%\CMakeFiles"
)
if exist "%BUILD_DIR%\CMakeCache.txt" if defined CACHED_GENERATOR if /i "%CACHED_GENERATOR:~0,13%"=="Visual Studio" if defined CACHED_PLATFORM if /i not "%CACHED_PLATFORM%"=="x64" (
    echo       Clearing mismatched CMake platform cache ^("%CACHED_PLATFORM%" vs x64^)...
    del /f /q "%BUILD_DIR%\CMakeCache.txt" >nul 2>&1
    if exist "%BUILD_DIR%\CMakeFiles" rmdir /s /q "%BUILD_DIR%\CMakeFiles"
)

set "GENERATOR_ARGS="
set "GENERATOR_KIND=default"
if exist "%BUILD_DIR%\CMakeCache.txt" if defined CACHED_GENERATOR set "GENERATOR_KIND=%CACHED_GENERATOR%"
if not exist "%BUILD_DIR%\CMakeCache.txt" if defined CMAKE_GENERATOR (
    set GENERATOR_ARGS=-G "%CMAKE_GENERATOR%"
    set "GENERATOR_KIND=%CMAKE_GENERATOR%"
)
if not exist "%BUILD_DIR%\CMakeCache.txt" if /i "%GENERATOR_KIND:~0,13%"=="Visual Studio" set GENERATOR_ARGS=%GENERATOR_ARGS% -A x64
set "BUILD_TYPE_ARG="
if /i "%GENERATOR_KIND:~0,5%"=="Ninja" set "BUILD_TYPE_ARG=-DCMAKE_BUILD_TYPE=Release"
if /i "%GENERATOR_KIND:~0,5%"=="NMake" set "BUILD_TYPE_ARG=-DCMAKE_BUILD_TYPE=Release"
"%CMAKE_EXE%" -S "%PROJECT_DIR%." -B "%BUILD_DIR%" %GENERATOR_ARGS% %BUILD_TYPE_ARG% -DCMAKE_PREFIX_PATH="%GEANT4_DIR%\install" -DCMAKE_RUNTIME_OUTPUT_DIRECTORY_RELEASE="%BUILD_DIR%\Release"
if errorlevel 1 (
    echo [ERROR] CMake configuration failed!
    exit /b 1
)

echo [3/3] Compiling Release build (18 parallel jobs)...
"%CMAKE_EXE%" --build "%BUILD_DIR%" --config Release -j 18
if errorlevel 1 (
    echo [ERROR] Build failed!
    exit /b 1
)

echo.
echo ======================================================================
echo   Build completed successfully!
echo   Executable: %BUILD_DIR%\Release\g4_worker_nai.exe
if exist "%BUILD_DIR%\Release\g4_geometry_export.exe" echo   Exporter:   %BUILD_DIR%\Release\g4_geometry_export.exe
echo ======================================================================
