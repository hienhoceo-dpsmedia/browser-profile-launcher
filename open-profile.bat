@echo off
setlocal
chcp 65001 >nul
cd /d "%~dp0"

if not "%~1"=="" goto :cli_mode

where pyw >nul 2>nul
if %errorlevel%==0 (
    start "" pyw -3 "%~dp0scripts\open_profile.py"
    exit /b 0
)

where pythonw >nul 2>nul
if %errorlevel%==0 (
    start "" pythonw "%~dp0scripts\open_profile.py"
    exit /b 0
)

:cli_mode
where py >nul 2>nul
if %errorlevel%==0 (
    py -3 "%~dp0scripts\open_profile.py" %*
    exit /b %errorlevel%
)

where python >nul 2>nul
if %errorlevel%==0 (
    python "%~dp0scripts\open_profile.py" %*
    exit /b %errorlevel%
)

echo [ERR] Khong tim thay Python 3.9+ tren may.
pause
exit /b 1
