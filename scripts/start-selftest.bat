@echo off
chcp 65001 >nul
set "EXE=%~dp0..\publish\portable\clipbridge.exe"
if not exist "%EXE%" (
  echo [ERROR] not found: %EXE%
  pause
  exit /b 1
)
echo [selftest] start receiver in background ...
start "clipbridge-receiver" /min "%EXE%" --role receiver --port 47831 --key mysecret123 --out-dir "%~dp0..\publish\inbox"
timeout /t 1 /nobreak >nul
echo [selftest] send test text ...
"%EXE%" --role sender --mode test --text "hello-from-selftest" --host 127.0.0.1 --port 47831 --key mysecret123
echo [selftest] done. Check clipboard with Win+V.
echo [selftest] close the minimized receiver window when finished.
pause
