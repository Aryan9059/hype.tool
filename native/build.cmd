@echo off
rem Builds globe.dll into the folder given as the first argument. Needs the Visual Studio C++ x64 tools.
setlocal
set "VSWHERE=%ProgramFiles(x86)%\Microsoft Visual Studio\Installer\vswhere.exe"
if not exist "%VSWHERE%" goto missing
for /f "usebackq delims=" %%i in (`"%VSWHERE%" -latest -products * -requires Microsoft.VisualStudio.Component.VC.Tools.x86.x64 -property installationPath`) do set "VS=%%i"
if not defined VS goto missing
call "%VS%\VC\Auxiliary\Build\vcvars64.bat" >nul || exit /b 1
if not exist "%~1" mkdir "%~1"
rem Compile by relative name so the full local path does not end up in the DLL.
pushd "%~dp0" || exit /b 1
cl /nologo /std:c++20 /EHsc /O2 /MT /W3 /utf-8 /DUNICODE /D_UNICODE /LD globe.cpp /Fo"%~1\\" /Fe"%~1\globe.dll" /link /EXPORT:DllGetClassObject,PRIVATE /EXPORT:DllCanUnloadNow,PRIVATE windowsapp.lib advapi32.lib ole32.lib
exit /b %errorlevel%
:missing
echo globe.cpp : error : Visual Studio C++ x64 build tools were not found.
exit /b 1
