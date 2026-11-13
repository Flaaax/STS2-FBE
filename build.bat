@echo off
setlocal EnableDelayedExpansion

rem ===== Configure latest supported STS2 version here =====
set "LATEST_VERSION=0.111.0"
set "BUILD_TARGET=latest"
set "BUILD_TARGET_SET=0"
set "NO_DEPLOY=0"
set "BUILD_PROPERTIES="

rem Go to the directory where this .bat file is located.
pushd "%~dp0"

:parse_args
if "%~1"=="" goto args_parsed
if /I "%~1"=="--no-deploy" (
    set "NO_DEPLOY=1"
    shift
    goto parse_args
)
if "%BUILD_TARGET_SET%"=="1" goto unknown_argument
set "BUILD_TARGET=%~1"
set "BUILD_TARGET_SET=1"
shift
goto parse_args

:args_parsed
if "%NO_DEPLOY%"=="1" (
    for /f %%I in ('powershell -NoProfile -Command "[guid]::NewGuid().ToString('N')"') do set "BUILD_ID=%%I"
    set "STAGING_ROOT=%TEMP%\STS2-FBE-no-deploy\!BUILD_ID!\FBE"
    set BUILD_PROPERTIES=-p:IsolatedBuild=true "-p:DispatchPublishDir=!STAGING_ROOT!"
    echo Game mod deployment disabled.
    echo Package staging directory: !STAGING_ROOT!
    echo.
)

if /I "%BUILD_TARGET%"=="all" goto build_all
if /I "%BUILD_TARGET%"=="latest" goto build_latest
if /I "%BUILD_TARGET%"=="help" goto help
if /I "%BUILD_TARGET%"=="-h" goto help
if /I "%BUILD_TARGET%"=="/?" goto help

goto build_specific


:build_latest
echo Building latest STS2 version: %LATEST_VERSION%
dotnet build -t:CurrentVersion -c "Release %LATEST_VERSION%" %BUILD_PROPERTIES%
set "RESULT=%ERRORLEVEL%"
goto end


:build_all
echo Building all supported STS2 versions...
dotnet build -t:AllVersion -c "Release %LATEST_VERSION%" %BUILD_PROPERTIES%
set "RESULT=%ERRORLEVEL%"
goto end


:build_specific
set "TARGET_VERSION=%BUILD_TARGET%"
echo Building STS2 version: %TARGET_VERSION%
dotnet build -t:CurrentVersion -c "Release %TARGET_VERSION%" %BUILD_PROPERTIES%
set "RESULT=%ERRORLEVEL%"
goto end


:unknown_argument
echo Unknown extra argument: %~1
echo Run build help for usage.
set "RESULT=2"
goto end


:help
echo Usage:
echo.
echo   build
echo     Build latest version: %LATEST_VERSION%
echo.
echo   build all
echo     Build all supported versions.
echo.
echo   build 0.107.1
echo   build 0.111.0
echo     Build specified STS2 version.
echo.
echo   build latest
echo     Same as build.
echo.
echo   build [latest^|all^|VERSION] --no-deploy
echo     Build and stage the package under a unique system temporary directory without publishing
echo     to the game's mods directory. --no-deploy may appear in any position.
echo.
set "RESULT=0"
goto end


:end
popd
exit /b %RESULT%
