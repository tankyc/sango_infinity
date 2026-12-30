@echo off
setlocal
if "%~1"=="" exit /b 1
set "REF=%~f1"
set "LIBS=%REF%\build\vs2026d\Release"
if not defined VCToolsInstallDir call "J:\Tools\Microsoft Visual Studio\18\Community\VC\Auxiliary\Build\vcvars32.bat" >nul
if not exist "%~dp0..\..\Project\Temp\S11Bake" mkdir "%~dp0..\..\Project\Temp\S11Bake"
pushd "%~dp0..\..\Project\Temp\S11Bake"
cl /nologo /std:c++latest /MD /O2 /utf-8 /EHsc /I"%REF%\src\rebuild" "%~dp0Baker.cpp" /link /MAP:san11_rebuild.map /MACHINE:X86 /DYNAMICBASE:NO /BASE:0x100000 /OPT:NOREF /OPT:NOICF /INCREMENTAL:NO /WHOLEARCHIVE:"%LIBS%\san11_rebuild.lib" "%LIBS%\san11_core.lib" user32.lib gdi32.lib winmm.lib ole32.lib oleaut32.lib uuid.lib shell32.lib shlwapi.lib comctl32.lib d3d9.lib version.lib advapi32.lib dbghelp.lib comdlg32.lib winspool.lib
set "RETURN=%ERRORLEVEL%"
popd
exit /b %RETURN%
