@echo off
chcp 65001 >nul
set "EXE=%~dp0clipbridge.exe"
if not exist "%EXE%" (
  echo [ERROR] not found: %EXE%
  echo [INFO] put clipbridge.exe in the same folder as this script.
  pause
  exit /b 1
)
set "HOST=%~1"
if "%HOST%"=="" set "HOST=3.2.25.226"
set "HOTKEY=%~2"
if "%HOTKEY%"=="" set "HOTKEY=Ctrl+Shift+C"
set "SHOTKEY=%~3"
if "%SHOTKEY%"=="" set "SHOTKEY=Ctrl+Shift+A"
echo [sender] target=%HOST%:47831 copy=%HOTKEY% screenshot=%SHOTKEY%
"%EXE%" --role sender --host %HOST% --port 47831 --key mysecret123 --hotkey "%HOTKEY%" --screenshot-hotkey "%SHOTKEY%"
pause
