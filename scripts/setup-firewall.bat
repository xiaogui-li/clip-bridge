@echo off
chcp 65001 >nul
net session >nul 2>&1
if errorlevel 1 (
  echo [ERROR] Run this script as Administrator.
  pause
  exit /b 1
)
netsh advfirewall firewall delete rule name="ClipBridge" >nul 2>&1
netsh advfirewall firewall add rule name="ClipBridge" dir=in action=allow protocol=TCP localport=47831
if errorlevel 1 (
  echo [ERROR] firewall rule add failed.
) else (
  echo [OK] inbound TCP 47831 allowed.
)
pause
