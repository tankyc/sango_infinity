@echo off
setlocal
set "REF=%~1"
if not defined REF set "REF=J:\311"
set "ROOT=%~dp0..\.."
call "%~dp0Inputs.cmd" "%~2" "%~3" "Sango\Resources\San11Schemes"
if errorlevel 1 exit /b 1
set "IDS=15 58 59 60 62 63 64 68 73 75 77 79 84 86 92 105 106 107 108"
set "ROLLS=105_2 106_2 106_3 106_4 107_2 107_3"
call "%~dp0build.cmd" "%REF%"
if errorlevel 1 exit /b 1
pushd "%ROOT%\Project\Temp\S11Bake" || exit /b 1
set "SAN11_TRACE_OFF=1"
Baker.exe "%ARCHIVE%" 13 Scheme13.bytes FireTracks.bytes
if errorlevel 1 goto failed
for %%I in (%ROLLS%) do for /f "tokens=1,2 delims=_" %%A in ("%%I") do (
    Baker.exe "%ARCHIVE%" %%A "Scheme%%I.bytes" %%B
    if errorlevel 1 goto failed
)
for %%I in (%IDS%) do (
    Baker.exe "%ARCHIVE%" %%I "Scheme%%I.bytes"
    if errorlevel 1 goto failed
)
if not exist "%TARGET%" mkdir "%TARGET%"
copy /y FireTracks.bytes "%TARGET%\FireTracks.bytes" >nul
if errorlevel 1 goto failed
for %%I in (13 %IDS% %ROLLS%) do (
    copy /y "Scheme%%I.bytes" "%TARGET%\Scheme%%I.bytes" >nul
    if errorlevel 1 goto failed
)
popd
exit /b 0
:failed
popd
exit /b 1
