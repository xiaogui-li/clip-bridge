@echo off
setlocal
set ROOT=%~dp0..

REM ============================================================
REM 本机路径配置（对内说明：以下三处为本机工具路径，换机器构建时需改成实际路径；
REM 这些改动只在本工作区保留，不纳入版本提交）
REM   DOTNET_ROOT : .NET 8 SDK 根目录
REM   ISCC        : Inno Setup 命令行编译器（生成 exe 安装包）
REM   WIX         : WiX v6 命令行编译器（生成 msi 安装包，dotnet tool 安装）
REM ============================================================
set DOTNET_ROOT=E:\_WorkTools\net-sdk
set ISCC=D:\_WorkTools\InnoSetup7\app\ISCC.exe
set WIX=%USERPROFILE%\.dotnet\tools\wix.exe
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
REM installer\ holds the exe and msi installers.
set APP_VERSION=0.0.3
set TARGET_ARCH=x64
set PUBDIR=%ROOT%\publish
set APPDIR=%PUBDIR%\portable
set ZIPFILE=%PUBDIR%\clipbridge-package.zip
set INSTALLERDIR=%PUBDIR%\installer
set WXSFILE=%PUBDIR%\clipbridge-msi.generated.wxs

if not exist "%PUBDIR%" mkdir "%PUBDIR%"
if exist "%APPDIR%" rmdir /S /Q "%APPDIR%"
if exist "%ZIPFILE%" del /Q "%ZIPFILE%"
if not exist "%INSTALLERDIR%" mkdir "%INSTALLERDIR%"
if exist "%INSTALLERDIR%\*.exe" del /Q "%INSTALLERDIR%\*.exe"
if exist "%INSTALLERDIR%\*.msi" del /Q "%INSTALLERDIR%\*.msi"
REM Remove the legacy zip at repository root so only the new location is used.
if exist "%ROOT%\clipbridge-package.zip" del /Q "%ROOT%\clipbridge-package.zip"

dotnet publish src\ClipBridge\ClipBridge.csproj -c Release -r win-x64 --self-contained true -p:PublishSingleFile=false -p:DebugType=None -p:Version=%APP_VERSION% -o "%APPDIR%"
if errorlevel 1 exit /b 1

copy /Y "%ROOT%\scripts\start-sender.bat" "%APPDIR%\" >nul
copy /Y "%ROOT%\scripts\start-receiver.bat" "%APPDIR%\" >nul
copy /Y "%ROOT%\scripts\start-selftest.bat" "%APPDIR%\" >nul
copy /Y "%ROOT%\scripts\setup-firewall.bat" "%APPDIR%\" >nul

powershell -NoProfile -Command "Compress-Archive -Path '%APPDIR%\*' -DestinationPath '%ZIPFILE%' -Force"
echo Package: %ZIPFILE%
echo Executable dir: %APPDIR%

REM Build exe installer: clipbridge-win-<arch>-<version>.exe
if not exist "%ISCC%" (
  echo Inno Setup compiler not found: %ISCC%
  exit /b 1
)
"%ISCC%" /Qp /DAppVersion=%APP_VERSION% /DTargetArch=%TARGET_ARCH% "%ROOT%\scripts\clipbridge-installer.iss"
if errorlevel 1 exit /b 1

REM Build msi installer: clipbridge-win-<arch>-<version>.msi
if not exist "%WIX%" (
  echo WiX compiler not found: %WIX%
  exit /b 1
)
python "%ROOT%\scripts\gen_msi_wxs.py" --source "%APPDIR%" --output "%WXSFILE%" --version %APP_VERSION% --arch %TARGET_ARCH% --icon "%ROOT%\src\ClipBridge\clipbridge.ico"
if errorlevel 1 exit /b 1
"%WIX%" build "%WXSFILE%" -out "%INSTALLERDIR%\clipbridge-win-%TARGET_ARCH%-%APP_VERSION%.msi" -pdbtype none -arch %TARGET_ARCH%
if errorlevel 1 exit /b 1

echo Installer dir: %INSTALLERDIR%
endlocal
