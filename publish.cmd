@echo off
rem Builds dist\DaevaKit.exe: one file with .NET included, no install needed (Npcap must be installed).
cd /d "%~dp0"
dotnet publish src\App\DaevaKit.csproj -c Release -r win-x64 --self-contained true ^
  -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -p:EnableCompressionInSingleFile=true ^
  -p:DebugType=none -o dist || exit /b 1
copy /y README.md dist\README.md >nul
echo.
echo Done: %~dp0dist\DaevaKit.exe
