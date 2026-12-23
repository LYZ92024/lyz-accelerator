@echo off
chcp 65001 >nul
setlocal
cd /d "%~dp0"

set CSC=%WINDIR%\Microsoft.NET\Framework64\v4.0.30319\csc.exe
if not exist "%CSC%" (
  echo [ERROR] 找不到 csc.exe，请先安装 .NET Framework 4.x
  pause
  exit /b 1
)

echo 正在编译 lyz加速器.exe ...
"%CSC%" /nologo /codepage:65001 /target:winexe /platform:anycpu /optimize+ ^
  /out:"lyz加速器.exe" ^
  /win32icon:app.ico /win32manifest:app.manifest ^
  /r:System.dll /r:System.Core.dll /r:System.Drawing.dll /r:System.Windows.Forms.dll ^
  JifengAccel.cs

if errorlevel 1 (
  echo.
  echo [FAILED] 编译失败，请检查上面的错误信息。
  pause
  exit /b 1
)

echo.
echo [OK] 已生成 lyz加速器.exe
pause
