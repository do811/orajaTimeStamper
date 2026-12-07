@echo off
setlocal EnableExtensions
cd /d "%~dp0"

rem Usage: build_release.bat [version]
rem Example: build_release.bat 1.2.0
set "RELEASE_VERSION=%~1"
if not defined RELEASE_VERSION set "RELEASE_VERSION=dev"

rem Keep the version safe to use in a directory and archive name.
if /I "%RELEASE_VERSION%"=="dev" goto :version_ok
echo(%RELEASE_VERSION%| findstr /R /X "[0-9][0-9]*\.[0-9][0-9]*\.[0-9][0-9]*" >nul
if errorlevel 1 goto :invalid_version

:version_ok
set "RELEASE_NAME=orajaTimeStamper-v%RELEASE_VERSION%"
set "RELEASE_ROOT=%~dp0release"
set "RELEASE_DIR=%RELEASE_ROOT%\%RELEASE_NAME%"
set "ARCHIVE=%RELEASE_ROOT%\%RELEASE_NAME%.zip"

if exist "%RELEASE_DIR%" (
    echo ERROR: "%RELEASE_DIR%" already exists.
    echo Remove it or choose another version before building again.
    exit /b 1
)
if exist "%ARCHIVE%" (
    echo ERROR: "%ARCHIVE%" already exists.
    echo Remove it or choose another version before building again.
    exit /b 1
)

echo [1/3] Building all executables...
call "%~dp0build.bat"
if errorlevel 1 goto :build_failed

for %%F in (timestamp.exe config.exe regenerate.exe README.md LICENSE start_monitor.bat) do (
    if not exist "%~dp0%%F" (
        echo ERROR: Required release file is missing: %%F
        exit /b 1
    )
)

echo [2/3] Preparing release folder...
if not exist "%RELEASE_ROOT%" mkdir "%RELEASE_ROOT%"
mkdir "%RELEASE_DIR%"
if errorlevel 1 goto :package_failed
mkdir "%RELEASE_DIR%\sessions"
mkdir "%RELEASE_DIR%\timestamps"
mkdir "%RELEASE_DIR%\logs"
if errorlevel 1 goto :package_failed

for %%F in (timestamp.exe config.exe regenerate.exe README.md LICENSE start_monitor.bat) do (
    copy /Y "%~dp0%%F" "%RELEASE_DIR%\%%F" >nul
    if errorlevel 1 goto :package_failed
)

rem Include GCC runtime DLLs copied by build.bat when the selected toolchain needs them.
for %%D in (libwinpthread-1.dll libgcc_s_seh-1.dll libgcc_s_dw2-1.dll libgcc_s_sjlj-1.dll) do (
    if exist "%~dp0%%D" (
        copy /Y "%~dp0%%D" "%RELEASE_DIR%\%%D" >nul
        if errorlevel 1 goto :package_failed
    )
)

echo [3/3] Creating GitHub Release ZIP...
powershell.exe -NoProfile -ExecutionPolicy Bypass -Command "Compress-Archive -LiteralPath '%RELEASE_DIR%' -DestinationPath '%ARCHIVE%' -CompressionLevel Optimal"
if errorlevel 1 goto :archive_failed

echo.
echo Release package is ready:
echo   Folder:  %RELEASE_DIR%
echo   Archive: %ARCHIVE%
echo Upload the ZIP file to the GitHub Release page.
exit /b 0

:invalid_version
echo ERROR: Version must be in x.y.z format, for example 1.2.0.
exit /b 1

:build_failed
echo ERROR: build.bat failed. No release package was created.
exit /b 1

:package_failed
echo ERROR: Failed to prepare the release folder: %RELEASE_DIR%
exit /b 1

:archive_failed
echo ERROR: Failed to create the ZIP archive. The release folder is available at:
echo   %RELEASE_DIR%
exit /b 1
