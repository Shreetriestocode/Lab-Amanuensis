@echo off
setlocal
cd /d "%~dp0"
call build.cmd
if errorlevel 1 goto failed
"%windir%\Microsoft.NET\Framework64\v4.0.30319\csc.exe" /nologo /target:exe /platform:x64 /out:dist\SetupEngine.exe tools\SetupEngine.cs
if errorlevel 1 goto failed
dist\SetupEngine.exe %*
if errorlevel 1 goto failed
echo Ready. Open dist\LabAmanuensis.exe.
exit /b 0
:failed
echo Setup could not finish. See docs\USAGE.md for options.
exit /b 1
