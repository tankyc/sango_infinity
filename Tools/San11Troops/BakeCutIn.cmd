@echo off
setlocal
set "REF=%~1"
if not defined REF set "REF=J:\311"
set "ROOT=%~dp0..\.."
call "%~dp0Inputs.cmd" "%~2" "%~3" "Sango\Resources\San11CutIn"
if errorlevel 1 exit /b 1
set "IDS=115 116 117 118 121 122"
call "%~dp0build.cmd" "%REF%"
if errorlevel 1 exit /b 1
pushd "%ROOT%\Project\Temp\S11Bake" || exit /b 1
set "SAN11_TRACE_OFF=1"
for %%I in (%IDS%) do (
    Baker.exe "%ARCHIVE%" %%I "CutIn%%I.bytes"
    if errorlevel 1 goto failed
)
if not exist "%TARGET%" mkdir "%TARGET%"
for %%I in (%IDS%) do (
    copy /y "CutIn%%I.bytes" "%TARGET%\CutIn%%I.bytes" >nul
    if errorlevel 1 goto failed
)
popd
exit /b 0
:failed
popd
exit /b 1
