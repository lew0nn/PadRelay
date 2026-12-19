@echo off
"%WINDIR%\Microsoft.NET\Framework64\v4.0.30319\csc.exe" /nologo /optimize /target:winexe /out:"%~dp0PadRelay.exe" /r:System.Windows.Forms.dll /r:System.Drawing.dll /r:System.Core.dll /win32icon:"%~dp0padrelay.ico" "%~dp0PadRelay.cs"
