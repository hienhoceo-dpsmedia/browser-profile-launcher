@echo off
setlocal
chcp 65001 >nul
cd /d "%~dp0"

set "CSC=%WINDIR%\Microsoft.NET\Framework64\v4.0.30319\csc.exe"
set "PLAT=x64"
if not exist "%CSC%" (
    set "CSC=%WINDIR%\Microsoft.NET\Framework\v4.0.30319\csc.exe"
    set "PLAT=anycpu"
)

if exist "%CSC%" (
    echo [INFO] Compiling open-profile.exe with built-in .NET csc.exe...
    "%CSC%" /nologo /target:winexe /platform:%PLAT% /optimize+ ^
        /out:"%~dp0open-profile.exe" ^
        /win32icon:"%~dp0assets\open-profile.ico" ^
        /win32manifest:"%~dp0scripts\win\app.manifest" ^
        /r:System.dll /r:System.Core.dll /r:System.Drawing.dll /r:System.Windows.Forms.dll /r:System.Web.Extensions.dll ^
        "%~dp0scripts\win\OpenProfileLauncher.cs" "%~dp0scripts\win\MainForm.cs"
    if %errorlevel%==0 (
        echo [OK] Build succeeded: "%~dp0open-profile.exe"
        exit /b 0
    )
    echo [ERR] Compilation failed.
    pause
    exit /b 1
)

where python >nul 2>nul
if %errorlevel%==0 (
    python "%~dp0scripts\build_exe.py" %*
    exit /b %errorlevel%
)

echo [ERR] Neither .NET Framework csc.exe nor Python was found.
pause
exit /b 1
