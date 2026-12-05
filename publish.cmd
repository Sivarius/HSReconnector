@echo off
rem Single-file self-contained publish -> publish\HSReconnector.exe
dotnet publish src\HSReconnector -c Release -r win-x64 --self-contained true ^
  -p:PublishSingleFile=true ^
  -p:IncludeNativeLibrariesForSelfExtract=true ^
  -p:EnableCompressionInSingleFile=true ^
  -p:DebugType=none ^
  -o publish
if errorlevel 1 (
  echo PUBLISH FAILED
  exit /b 1
)
echo.
echo Done: publish\HSReconnector.exe
