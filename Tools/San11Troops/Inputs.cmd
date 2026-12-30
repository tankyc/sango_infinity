@echo off
rem Called under the Bake script's setlocal. Resolve paths before changing into S11Bake.
set "ARCHIVE=%~f1"
if not defined ARCHIVE set "ARCHIVE=%SAN11_SOURCE_ARCHIVE%"
if not defined ARCHIVE set "ARCHIVE=J:\311\San11pk tc\Media\san11pkres.bin"
for %%F in ("%ARCHIVE%") do set "ARCHIVE=%%~fF"
if not exist "%ARCHIVE%" (
    echo Set SAN11_SOURCE_ARCHIVE to the original LINK archive. 1>&2
    exit /b 1
)
set "TARGET=%~f2"
if not defined TARGET set "TARGET=%ROOT%\Temp\San11Export\Project\Assets\%~3"
powershell.exe -NoProfile -Command "if ((Get-FileHash -LiteralPath $env:ARCHIVE -Algorithm SHA256).Hash -ne '36164c43e427fbf1888806e3bd5f26a6911c1b7f8105a644e07052d353873e79') { throw 'Unexpected LINK archive' }"
exit /b %ERRORLEVEL%
