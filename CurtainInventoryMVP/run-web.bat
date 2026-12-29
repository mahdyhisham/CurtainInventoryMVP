@echo off
cd /d "%~dp0src\CurtainInventory.Web"
dotnet restore
dotnet run
pause
