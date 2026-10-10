@echo off
setlocal
echo ======================================================================
echo   Building g4_worker_nai (Headless Geant4 Native Worker)
echo ======================================================================

set "PROJECT_DIR=%~dp0"
set "BUILD_DIR=%PROJECT_DIR%build"
set "CMAKE_EXE=C:\Program Files\Microsoft Visual Studio\18\Community\Common7\IDE\CommonExtensions\Microsoft\CMake\CMake\bin\cmake.exe"

if not exist "%CMAKE_EXE%" (
    echo [ERROR] CMake not found at: %CMAKE_EXE%
    exit /b 1
)

echo [1/3] Loading Geant4 environment...
call "C:\Custom\Geant4\install\bin\geant4.bat"

if not exist "%BUILD_DIR%" (
    mkdir "%BUILD_DIR%"
)

cd /d "%BUILD_DIR%"

echo [2/3] Configuring with CMake...
"%CMAKE_EXE%" -G "Visual Studio 18 2026" -A x64 -DCMAKE_PREFIX_PATH="C:/Custom/Geant4/install" ..
if errorlevel 1 (
    echo [ERROR] CMake configuration failed!
    exit /b 1
)

echo [3/3] Compiling Release build (18 parallel jobs)...
"%CMAKE_EXE%" --build . --config Release -j 18
if errorlevel 1 (
    echo [ERROR] Build failed!
    exit /b 1
)

echo.
echo ======================================================================
echo   Build completed successfully!
echo   Executable: %BUILD_DIR%\Release\g4_worker_nai.exe
echo ======================================================================
