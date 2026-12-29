@echo off
cd /d "%~dp0"
dotnet publish Desktop -c Release -r win-x64 --self-contained true -o dist/win-x64 -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -p:EnableCompressionInSingleFile=true -p:DebugType=None -p:DebugSymbols=false
if errorlevel 1 pause
