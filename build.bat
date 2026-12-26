@echo off
setlocal enabledelayedexpansion
cd /d "%~dp0"

:: CONFIG: Release (default) / Debug
set "CONFIG=Release"
if /i "%~1"=="Debug" set "CONFIG=Debug"

:: NOPAUSE=1 skips the key-wait at the end (for script/toolchain calls).
:: By default the window waits for a key press so double-click users can see the result.
set "WAIT=1"
if "%NOPAUSE%"=="1" set "WAIT=0"

set "MSBUILD="
set "VSWHERE=%ProgramFiles(x86)%\Microsoft Visual Studio\Installer\vswhere.exe"
if not exist "%VSWHERE%" goto :msbuild_fixed
for /f "usebackq delims=" %%i in (`"%VSWHERE%" -latest -products * -requires Microsoft.Component.MSBuild -find MSBuild\**\Bin\MSBuild.exe`) do set "MSBUILD=%%i"

:msbuild_fixed
if defined MSBUILD goto :msbuild_check
if exist "C:\Program Files\Microsoft Visual Studio\2022\Community\MSBuild\Current\Bin\MSBuild.exe" set "MSBUILD=C:\Program Files\Microsoft Visual Studio\2022\Community\MSBuild\Current\Bin\MSBuild.exe"
if defined MSBUILD goto :msbuild_check
if exist "C:\Program Files\Microsoft Visual Studio\2022\Professional\MSBuild\Current\Bin\MSBuild.exe" set "MSBUILD=C:\Program Files\Microsoft Visual Studio\2022\Professional\MSBuild\Current\Bin\MSBuild.exe"

:msbuild_check
if not defined MSBUILD goto :no_msbuild

set "REFARG="
set "REFPACK=%ProgramFiles(x86)%\Reference Assemblies\Microsoft\Framework\.NETFramework\v4.8"
if exist "%REFPACK%\mscorlib.dll" goto :ref_ready
set "REFROOT=%TEMP%\refasm\pkg\build"
if exist "%REFROOT%\.NETFramework\v4.8\mscorlib.dll" set "REFARG=/p:TargetFrameworkRootPath=%REFROOT%"

:ref_ready
echo Building %CONFIG% (x86) ...
"%MSBUILD%" "XmlAttrReorder.csproj" /nologo /v:m /p:Configuration=%CONFIG% /p:Platform=x86 %REFARG%
if errorlevel 1 goto :build_failed
echo.
echo Build succeeded. Output:
for %%f in ("bin\%CONFIG%\*.exe") do echo   %%~f
set "EXITCODE=0"
goto :finish

:no_msbuild
echo [ERROR] MSBuild not found.
set "EXITCODE=1"
goto :finish

:build_failed
echo.
echo [ERROR] Build failed.
set "EXITCODE=1"
goto :finish

:finish
:: Wait for a key press so the window does not flash away on double-click
if "%WAIT%"=="1" (
    echo.
    echo Press any key to close this window...
    pause >nul
)
exit /b %EXITCODE%
