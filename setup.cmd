@echo off
setlocal
cd /d "%~dp0"
if not "%~1"=="" set "BF3_ROOT=%~1"
if not defined BF3_ROOT set "BF3_ROOT=%ProgramFiles(x86)%\Steam\steamapps\common\Battlefield 3"
if not exist "%BF3_ROOT%\Data\layout.toc" set /p "BF3_ROOT=Enter the Battlefield 3 installation folder: "
set "BF3_ROOT=%BF3_ROOT:"=%"
if not exist "%BF3_ROOT%\Data\layout.toc" goto missing
set "REV=8d441789cf3144add46c09559549f3b2ee309559"
if exist ".deps\Rime\RimeLibLite\RimeLibLite.csproj" goto build
git init -q .deps/Rime || goto failed
git -C .deps/Rime fetch --depth 1 https://github.com/ModdersLink/Rime.git %REV% || goto failed
git -C .deps/Rime checkout --detach %REV% || goto failed
:build
dotnet build Probe -m:1 || goto failed
dotnet Probe\bin\Debug\net10.0\Probe.dll catalog "%BF3_ROOT%" || goto failed
if /i "%~2"=="--editor-only" goto ready
if not "%~2"=="" set "SBOX_ROOT=%~2"
if not defined SBOX_ROOT set "SBOX_ROOT=%ProgramFiles(x86)%\Steam\steamapps\common\sbox"
if not exist "%SBOX_ROOT%\bin\managed\Sandbox.Mounting.dll" set /p "SBOX_ROOT=Enter the s&box game folder: "
set "SBOX_ROOT=%SBOX_ROOT:"=%"
dotnet Probe\bin\Debug\net10.0\Probe.dll install "%SBOX_ROOT%" || goto failed
:ready
echo Ready. For editor placement, open "%CD%\Mount\bf3.sbproj".
pause
exit /b 0
:missing
echo Could not find Data\layout.toc in the selected folder.
:failed
echo Setup failed. Check the messages above and make sure Git and the .NET 10 SDK are installed.
pause
exit /b 1
