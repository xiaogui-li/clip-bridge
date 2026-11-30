@echo off
chcp 65001 >nul
set "EXE=%~dp0..\publish\portable\clipbridge.exe"
if not exist "%EXE%" (
  echo [ERROR] not found: %EXE%
  pause
  exit /b 1
)
echo [receiver] starting on port 47831 ...
"%EXE%" --role receiver --port 47831 --key mysecret123 --out-dir "%~dp0..\publish\inbox"
pause
