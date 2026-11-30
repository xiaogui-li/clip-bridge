@echo off
setlocal
set ROOT=%~dp0..
set DOTNET_ROOT=E:\_WorkTools\dotnet
set PATH=%DOTNET_ROOT%;%PATH%
chcp 65001 >nul

cd /d "%ROOT%"
set ROOT=%CD%

cd /d "%ROOT%\ui"
call npm run build
if errorlevel 1 exit /b 1

cd /d "%ROOT%"

REM publish\ is the delivery root.
REM portable\ holds the extracted-ready executable directory.
REM clipbridge-package.zip is compressed from portable\ and stays under publish\.
REM installer\ is reserved for future installation packages (not implemented yet).
set PUBDIR=%ROOT%\publish
set APPDIR=%PUBDIR%\portable
set ZIPFILE=%PUBDIR%\clipbridge-package.zip

if not exist "%PUBDIR%" mkdir "%PUBDIR%"
if exist "%APPDIR%" rmdir /S /Q "%APPDIR%"
if exist "%ZIPFILE%" del /Q "%ZIPFILE%"
REM Remove the legacy zip at repository root so only the new location is used.
if exist "%ROOT%\clipbridge-package.zip" del /Q "%ROOT%\clipbridge-package.zip"

dotnet publish src\ClipBridge\ClipBridge.csproj -c Release -r win-x64 --self-contained true -p:PublishSingleFile=false -p:DebugType=None -o "%APPDIR%"
if errorlevel 1 exit /b 1

copy /Y "%ROOT%\scripts\start-sender.bat" "%APPDIR%\" >nul
copy /Y "%ROOT%\scripts\start-receiver.bat" "%APPDIR%\" >nul
copy /Y "%ROOT%\scripts\start-selftest.bat" "%APPDIR%\" >nul
copy /Y "%ROOT%\scripts\setup-firewall.bat" "%APPDIR%\" >nul

powershell -NoProfile -Command "Compress-Archive -Path '%APPDIR%\*' -DestinationPath '%ZIPFILE%' -Force"
echo Package: %ZIPFILE%
echo Executable dir: %APPDIR%
endlocal
