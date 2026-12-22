@echo off
setlocal
cd /d "%~dp0"
if exist "..\Ticksy.exe" "..\Ticksy.exe" --quit
ping -n 3 127.0.0.1 >nul
set "FW="
for %%F in (FrameworkArm64 Framework64 Framework) do if not defined FW if exist "%WINDIR%\Microsoft.NET\%%F\v4.0.30319\csc.exe" if exist "%WINDIR%\Microsoft.NET\%%F\v4.0.30319\WPF\PresentationFramework.dll" set "FW=%WINDIR%\Microsoft.NET\%%F\v4.0.30319"
if not defined FW echo .NET Framework 4.8 was not found.> "..\build-log.txt" & type "..\build-log.txt" & pause & exit /b 1
set "WM=%WINDIR%\System32\WinMetadata"
"%FW%\csc.exe" /nologo /utf8output /codepage:65001 /optimize+ /target:winexe /platform:anycpu /out:"..\Ticksy.exe" /win32icon:Ticksy.ico /win32manifest:Ticksy.manifest /resource:Theme.xaml,Theme.xaml /resource:icon.png,icon.png /lib:"%FW%","%FW%\WPF" /r:System.dll /r:System.Core.dll /r:System.Xml.dll /r:System.Xaml.dll /r:System.Runtime.Serialization.dll /r:WindowsBase.dll /r:PresentationCore.dll /r:PresentationFramework.dll /r:System.Runtime.dll /r:System.Runtime.InteropServices.WindowsRuntime.dll /r:System.Runtime.WindowsRuntime.dll /r:"%WM%\Windows.UI.winmd" /r:"%WM%\Windows.Data.winmd" /r:"%WM%\Windows.Foundation.winmd" System.cs Drawer.cs > "..\build-log.txt" 2>&1
if errorlevel 1 echo BUILD FAILED>> "..\build-log.txt" & type "..\build-log.txt" & pause & exit /b 1
echo BUILD OK>> "..\build-log.txt"
if not exist "..\release" mkdir "..\release"
"%WINDIR%\System32\tar.exe" -a -c -f "..\release\Ticksy.zip" -C ".." Ticksy.exe "Read me.txt"
if errorlevel 1 echo ZIP FAILED>> "..\build-log.txt"
start "" "..\Ticksy.exe"
