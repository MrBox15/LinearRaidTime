@echo off
cd /d "%~dp0"
where dotnet >nul 2>nul
if errorlevel 1 (
  echo The .NET 10 SDK is missing. Get it from https://dotnet.microsoft.com/download/dotnet/10.0
  pause
  exit /b 1
)
dotnet build Server -c Release || goto failed
dotnet build Client -c Release || goto failed
powershell -NoProfile -Command "Compress-Archive -Path 'release\SPT_Runtime','release\BepInEx' -DestinationPath 'LinearRaidTime-1.1.0.zip' -Force" || goto failed
echo.
echo Done: LinearRaidTime-1.1.0.zip
pause
exit /b 0
:failed
echo.
echo The build failed. Copy the red text above.
pause
exit /b 1
