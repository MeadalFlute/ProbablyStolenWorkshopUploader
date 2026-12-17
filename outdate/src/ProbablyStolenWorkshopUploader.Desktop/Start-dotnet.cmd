@echo off
setlocal
cd /d "%~dp0"
if not defined PSWU_DATA_ROOT set "PSWU_DATA_ROOT=%~dp0data"
dotnet "%~dp0ProbablyStolenWorkshopUploader.Desktop.dll"
pause
