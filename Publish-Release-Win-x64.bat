
@echo off
setlocal
cd /d "%~dp0"

title Taiye - Release Publisher

set "PROJECT=Desktop\Desktop.csproj"
set "OUTPUT=dist\win-x64"

echo ========================================
echo       Taiye Release Publisher
echo              .NET 10
echo ========================================
echo.

if not exist "%PROJECT%" (
    echo [ERROR] Project not found!
    pause
    exit /b 1
)

echo [1/3] Checking output directory...

if exist "%OUTPUT%" (
    rmdir /s /q "%OUTPUT%"

    if exist "%OUTPUT%" (
        echo [ERROR] Cannot clean output directory.
        echo Please close Taiye.exe and try again.
        pause
        exit /b 1
    )
)

echo.
echo [2/3] Restoring NuGet packages...

dotnet restore "%PROJECT%" -r win-x64

if errorlevel 1 (
    echo [ERROR] NuGet restore failed!
    pause
    exit /b 1
)

echo.
echo [3/3] Publishing Windows x64...

dotnet publish "%PROJECT%" ^
    -c Release ^
    -r win-x64 ^
    --self-contained true ^
    --no-restore ^
    -o "%OUTPUT%" ^
    -p:PublishSingleFile=true ^
    -p:IncludeNativeLibrariesForSelfExtract=true ^
    -p:EnableCompressionInSingleFile=true ^
    -p:DebugType=None ^
    -p:DebugSymbols=false

if errorlevel 1 (
    echo.
    echo [ERROR] Publishing failed!
    pause
    exit /b 1
)

echo.
echo ========================================
echo       PUBLISH SUCCESSFUL
echo ========================================
echo Output: %OUTPUT%
echo.
pause
