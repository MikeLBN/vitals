@echo off
rem Builds Vitals.exe with the C# compiler that ships with Windows (.NET Framework 4.8). No SDK needed.
rem   build.bat        builds Vitals.exe
rem   build.bat test   also builds tests\Tests.exe and runs the tests (what GitHub runs)
setlocal
cd /d "%~dp0"
set FW=%WINDIR%\Microsoft.NET\Framework64\v4.0.30319
if not exist "%FW%\csc.exe" set FW=%WINDIR%\Microsoft.NET\Framework\v4.0.30319
set CSC=%FW%\csc.exe
set REFS=/r:System.dll /r:System.Core.dll /r:System.Drawing.dll /r:System.Windows.Forms.dll /r:System.Security.dll /r:System.IO.Compression.dll /r:System.IO.Compression.FileSystem.dll
rem Version info: CI sets VITALS_VERSION (1.0.N), VITALS_COMMIT and VITALS_REPO; a local build is 0.0.0
if "%VITALS_VERSION%"=="" set VITALS_VERSION=0.0.0
if "%VITALS_COMMIT%"=="" set VITALS_COMMIT=local
if "%VITALS_REPO%"=="" set VITALS_REPO=MikeLBN/vitals
set VERFILE=%TEMP%\vitals_version.cs
> "%VERFILE%" echo [assembly: System.Reflection.AssemblyTitle("Vitals")]
>> "%VERFILE%" echo [assembly: System.Reflection.AssemblyProduct("Vitals")]
>> "%VERFILE%" echo [assembly: System.Reflection.AssemblyDescription("Dashboard for Libre Hardware Monitor and Windows performance data")]
>> "%VERFILE%" echo [assembly: System.Reflection.AssemblyVersion("%VITALS_VERSION%.0")]
>> "%VERFILE%" echo [assembly: System.Reflection.AssemblyFileVersion("%VITALS_VERSION%.0")]
>> "%VERFILE%" echo namespace Vitals { static class BuildInfo { public const string Version = "%VITALS_VERSION%"; public const string Commit = "%VITALS_COMMIT%"; public const string Repo = "%VITALS_REPO%"; } }

"%CSC%" /nologo /target:winexe /optimize+ /platform:anycpu /out:Vitals.exe /win32icon:src\Vitals.ico /win32manifest:src\app.manifest /resource:src\web.html,web.html %REFS% src\*.cs "%VERFILE%" || goto :fail
echo Built Vitals.exe %VITALS_VERSION%
if /i not "%~1"=="test" exit /b 0

if not exist tests\bin mkdir tests\bin
xcopy /y /q /s /i tests\data tests\bin\data >nul
"%CSC%" /nologo /target:exe /platform:anycpu /out:tests\bin\Tests.exe /main:Vitals.TestMain /win32manifest:src\app.manifest /resource:src\web.html,web.html %REFS% src\*.cs tests\*.cs "%VERFILE%" || goto :fail
tests\bin\Tests.exe || goto :fail
exit /b 0

:fail
echo.
echo Build failed.
if not defined CI pause
exit /b 1
