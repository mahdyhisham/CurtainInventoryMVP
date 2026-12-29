
@echo off
title Curtain Inventory App

cd /d "%~dp0"

echo Starting AI Service...
start "AI Service" cmd /k "cd /d "%~dp0ai-service" && .venv\Scripts\python.exe -m uvicorn main:app --host 127.0.0.1 --port 8001"

echo Waiting for AI Service...
timeout /t 5 /nobreak >nul

echo Starting Web Application...
cd /d "%~dp0src\CurtainInventory.Web"
start "Curtain Inventory Web" cmd /k "dotnet run"

timeout /t 5 /nobreak >nul
start http://localhost:5000

exit
