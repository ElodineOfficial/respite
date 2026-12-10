@echo off
setlocal EnableExtensions DisableDelayedExpansion
cd /d "%~dp0"
set "REPORT=%~dp0Shack-Report.txt"
> "%REPORT%" echo The Shack - Dragon Campaign 4.23.7 - Windows launch report
if errorlevel 1 goto unwritable
>> "%REPORT%" echo.
ver >> "%REPORT%"
if not exist "app\Shack.cs" goto missing
if not exist "app\Field.cs" goto missing
if not exist "app\Cast.bin" goto missing
if not exist "app\FieldLight.bin" goto missing
if not exist "app\Maps.bin" goto missing
if not exist "app\MapsHD.bin" goto missing
if not exist "app\Battle.bin" goto missing
if not exist "app\Prairie.mcq" goto missing
if not exist "app\Battle.cs" goto missing
if not exist "app\BattleCode.bin" goto missing
if not exist "app\BattleScripts.cs" goto missing
if not exist "app\ScriptVm.cs" goto missing
if not exist "app\Psx.cs" goto missing
if not exist "app\PsxCode.g.cs" goto missing
if not exist "app\Ui.cs" goto missing
if not exist "app\Ui.bin" goto missing
if not exist "app\Title.cs" goto missing
if not exist "app\Intro.cs" goto missing
if not exist "app\Bindings.cs" goto missing
if not exist "app\Shop.bin" goto missing
if not exist "app\Menu.bin" goto missing
if not exist "app\Menu.cs" goto missing
set "CSC=%SystemRoot%\Microsoft.NET\Framework64\v4.0.30319\csc.exe"
if not exist "%CSC%" goto compiler
"%CSC%" /nologo /target:winexe /platform:x64 /optimize+ /out:"app\Shack.exe" /r:System.Windows.Forms.dll /r:System.Drawing.dll /r:System.Web.Extensions.dll /r:System.IO.Compression.FileSystem.dll /r:System.IO.Compression.dll "app\Shack.cs" "app\Runtime.cs" "app\Field.cs" "app\Ui.cs" "app\Battle.cs" "app\Title.cs" "app\Intro.cs" "app\Bindings.cs" "app\Menu.cs" "app\BattleScripts.cs" "app\ScriptVm.cs" "app\Psx.cs" "app\PsxCode.g.cs" >> "%REPORT%" 2>&1
if errorlevel 1 goto failed
start "" /wait "app\Shack.exe"
if errorlevel 1 goto failed
exit /b 0
:missing
>> "%REPORT%" echo Missing app source. Extract the entire ZIP before launching.
goto failed
:compiler
>> "%REPORT%" echo Windows x64 .NET Framework 4.x compiler missing. This build targets Windows 10/11 x64.
goto failed
:unwritable
echo Extract the whole ZIP into a writable folder such as Downloads and run again.
pause
exit /b 1
:failed
echo The Shack needs attention. Attach Shack-Report.txt from this folder to the chat.
type "%REPORT%"
pause
exit /b 1
