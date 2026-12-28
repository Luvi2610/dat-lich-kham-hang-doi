@echo off
setlocal
cd /d "%~dp0"
docker info >nul 2>&1
if errorlevel 1 (
  echo Dang khoi dong Docker Desktop...
  docker desktop start
  if errorlevel 1 goto :fail
)
docker compose up -d --build
if errorlevel 1 goto :fail
for /f "tokens=2 delims=:" %%p in ('docker compose port web 80') do set "APP_PORT=%%p"
if not defined APP_PORT goto :fail
set "APP_URL=http://127.0.0.1:%APP_PORT%"
for /l %%i in (1,1,45) do (
  curl.exe -fs "%APP_URL%/doctors" >nul 2>&1
  if not errorlevel 1 goto :ready
  timeout /t 2 /nobreak >nul
)
:fail
echo Khong the khoi dong. Kiem tra Docker Desktop va lenh docker compose logs.
pause
exit /b 1
:ready
echo Ung dung da san sang tai %APP_URL%
if /i not "%~1"=="--no-browser" start "" "%APP_URL%"
exit /b 0
