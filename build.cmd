@echo off
chcp 65001 >nul
setlocal
cd /d "%~dp0"

set "CSC=%WINDIR%\Microsoft.NET\Framework64\v4.0.30319\csc.exe"
if not exist "%CSC%" set "CSC=%WINDIR%\Microsoft.NET\Framework\v4.0.30319\csc.exe"
if not exist "%CSC%" (
    echo [!] csc.exe not found. Install .NET Framework 4.x first.
    pause
    exit /b 1
)

"%CSC%" /nologo /target:winexe /platform:anycpu /codepage:65001 /optimize+ ^
  /out:"dist\小米鼠标电量.exe" /r:System.dll /r:System.Drawing.dll /r:System.Windows.Forms.dll ^
  "src\MiMouseBattery.cs"

if errorlevel 1 (
    echo [!] Build failed.
    pause
    exit /b 1
)
echo [OK] dist\小米鼠标电量.exe
pause