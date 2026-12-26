@echo off
setlocal
cd /d "%~dp0"
set FX=%WINDIR%\Microsoft.NET\Framework64\v4.0.30319
if not exist bin mkdir bin
"%FX%\csc.exe" /nologo /codepage:65001 /optimize+ /target:winexe /platform:x64 /out:bin\Taktwerk.exe ^
  /win32manifest:src\app.manifest /win32icon:src\Taktwerk.ico /resource:src\MainWindow.xaml,MainWindow.xaml ^
  /r:"%FX%\WPF\PresentationFramework.dll" /r:"%FX%\WPF\PresentationCore.dll" /r:"%FX%\WPF\WindowsBase.dll" ^
  /r:"%FX%\System.Xaml.dll" /r:System.Web.Extensions.dll /r:System.ServiceProcess.dll ^
  src\SystemAccess.cs src\Operations.cs src\DnsProbe.cs src\Engine.cs src\Actions.cs src\Catalog.cs src\ViewModels.cs src\Program.cs
if errorlevel 1 exit /b 1
echo Done: bin\Taktwerk.exe
