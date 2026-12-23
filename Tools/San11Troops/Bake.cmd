@echo off
setlocal
set "REF=%~1"
if not defined REF set "REF=J:\311"
set "ROOT=%~dp0..\.."
set "ARCHIVE=%ROOT%\Build\Content\Assets\san11pkres.bin"
set "TARGET=%ROOT%\Project\Assets\Mods\Content\Assets\San11Troops\Effects"
set "IDS=36 37 38 39 40 41 42 43 44 45 46 47 48 49 50 51 52 53 54 55 56 57 65 67 72 78 80 82 87 88"
powershell.exe -NoProfile -Command "if ((Get-FileHash -LiteralPath $env:ARCHIVE -Algorithm SHA256).Hash -ne '36164c43e427fbf1888806e3bd5f26a6911c1b7f8105a644e07052d353873e79') { throw 'Unexpected LINK archive' }"
if errorlevel 1 exit /b 1
call "%~dp0build.cmd" "%REF%"
if errorlevel 1 exit /b 1
pushd "%ROOT%\Project\Temp\S11Bake" || exit /b 1
set "SAN11_TRACE_OFF=1"
for %%I in (%IDS%) do (
    Baker.exe "%ARCHIVE%" %%I "Fx%%I.bytes"
    if errorlevel 1 goto failed
)
if not exist "%TARGET%" mkdir "%TARGET%"
for %%I in (%IDS%) do (
    copy /y "Fx%%I.bytes" "%TARGET%\Fx%%I.bytes" >nul
    if errorlevel 1 goto failed
)
popd
exit /b 0
:failed
popd
exit /b 1
