@echo off
setlocal enabledelayedexpansion
cd /d "%~dp0"

set "CONFIG=Release"
if /i "%~1"=="Debug" set "CONFIG=Debug"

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
exit /b 0

:no_msbuild
echo [ERROR] MSBuild not found.
exit /b 1

:build_failed
echo [ERROR] Build failed.
exit /b 1
