@echo off
rem Builds TaskbarDimmer.exe with the C# compiler that already ships with Windows 10/11
rem (.NET Framework 4.x). Nothing has to be installed.
setlocal
set CSC=%WINDIR%\Microsoft.NET\Framework64\v4.0.30319\csc.exe
"%CSC%" /nologo /codepage:65001 /target:winexe /optimize+ /platform:anycpu ^
  /out:"%~dp0TaskbarDimmer.exe" ^
  /r:System.Windows.Forms.dll /r:System.Drawing.dll ^
  "%~dp0src\*.cs"
exit /b %ERRORLEVEL%
