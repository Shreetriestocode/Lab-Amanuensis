@echo off
setlocal
cd /d "%~dp0"
set "compiler=%windir%\Microsoft.NET\Framework64\v4.0.30319\csc.exe"
if not exist "%compiler%" (
    echo The x64 .NET Framework compiler is required.
    exit /b 1
)
for /r "%windir%\Microsoft.NET\assembly\GAC_MSIL\System.Speech" %%s in (System.Speech.dll) do if exist "%%s" set "speech=%%s"
if not defined speech (
    echo System.Speech.dll is required to compile Lab Amanuensis.
    exit /b 1
)
if not exist dist mkdir dist
"%compiler%" /nologo /target:winexe /platform:x64 /out:dist\LabAmanuensis.exe /r:"%speech%" /r:System.IO.Compression.dll /r:System.Xml.Linq.dll /r:System.Web.Extensions.dll src\*.cs
exit /b %errorlevel%
