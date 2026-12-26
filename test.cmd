@echo off
rem Without an argument both parts run. "test.cmd core" or "test.cmd ui" runs only one of them.
setlocal
cd /d "%~dp0"
set FX=%WINDIR%\Microsoft.NET\Framework64\v4.0.30319
set CORE=src\SystemAccess.cs src\Operations.cs src\DnsProbe.cs src\Engine.cs src\Actions.cs src\Catalog.cs
if "%1"=="ui" goto ui
if not exist bin mkdir bin
"%FX%\csc.exe" /nologo /codepage:65001 /target:exe /platform:x64 /out:bin\Tests.exe ^
  /r:System.Web.Extensions.dll /r:System.ServiceProcess.dll %CORE% tests\Tests.cs
if errorlevel 1 exit /b 1
bin\Tests.exe
if errorlevel 1 exit /b 1
if "%1"=="core" exit /b 0
:ui
if not exist bin\ui mkdir bin\ui
"%FX%\csc.exe" /nologo /codepage:65001 /target:exe /platform:x64 /out:bin\ui\Taktwerk.exe /main:Taktwerk.Tests.UiProgram ^
  /win32manifest:src\app.manifest /resource:src\MainWindow.xaml,MainWindow.xaml ^
  /r:"%FX%\WPF\PresentationFramework.dll" /r:"%FX%\WPF\PresentationCore.dll" /r:"%FX%\WPF\WindowsBase.dll" ^
  /r:"%FX%\WPF\UIAutomationProvider.dll" /r:"%FX%\WPF\UIAutomationTypes.dll" ^
  /r:"%FX%\System.Xaml.dll" /r:System.Web.Extensions.dll /r:System.ServiceProcess.dll ^
  %CORE% src\ViewModels.cs src\Program.cs tests\Tests.cs tests\UiTests.cs
if errorlevel 1 exit /b 1
bin\ui\Taktwerk.exe
