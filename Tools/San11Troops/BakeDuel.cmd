@echo off
setlocal
set "REF=%~1"
if not defined REF set "REF=J:\311"
set "ROOT=%~dp0..\.."
set "ARCHIVE=%ROOT%\Build\Content\Assets\san11pkres.bin"
set "TARGET=%ROOT%\Project\Assets\Sango\Resources\San11Duel"
set "IDS=186 192 193 194 195 196 200 202 203 204 217 220 226 232 238 240 241"
call "%~dp0build.cmd" "%REF%"
if errorlevel 1 exit /b 1
pushd "%ROOT%\Project\Temp\S11Bake" || exit /b 1
set "SAN11_TRACE_OFF=1"
for %%I in (%IDS%) do (
    Baker.exe "%ARCHIVE%" %%I "Duel%%I.bytes"
    if errorlevel 1 goto failed
)
if not exist "%TARGET%" mkdir "%TARGET%"
for %%I in (%IDS%) do (
    copy /y "Duel%%I.bytes" "%TARGET%\Duel%%I.bytes" >nul
    if errorlevel 1 goto failed
)
popd
exit /b 0
:failed
popd
exit /b 1
