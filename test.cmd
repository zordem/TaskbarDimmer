@echo off
rem Builds the tests and runs them. They use registry names of their own (TaskbarDimmerTest)
rem and ask GitHub once for the newest release. See test\Tests.cs.
setlocal
set CSC=%WINDIR%\Microsoft.NET\Framework64\v4.0.30319\csc.exe
"%CSC%" /nologo /codepage:65001 /define:TEST /target:exe ^
  /out:"%~dp0test\Tests.exe" ^
  /r:System.Windows.Forms.dll ^
  "%~dp0test\Tests.cs" "%~dp0src\Settings.cs" "%~dp0src\Releases.cs"
if errorlevel 1 exit /b 1
"%~dp0test\Tests.exe"
exit /b %ERRORLEVEL%
