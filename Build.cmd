@echo off
setlocal
cd /d "%~dp0"
set "CSC=%SystemRoot%\Microsoft.NET\Framework64\v4.0.30319\csc.exe"
set "ARGS=/nologo /target:winexe /platform:x64 /optimize+ /codepage:65001 /win32icon:ComprClip.ico /r:System.Windows.Forms.dll /r:System.Drawing.dll"
"%CSC%" %ARGS% /out:ComprClip.exe /r:System.Web.Extensions.dll Core.cs App.cs Updates.cs || exit /b 1
"%CSC%" %ARGS% /out:Uninstall.exe /define:REMOVE /r:System.IO.Compression.dll Setup.cs || exit /b 1
for %%F in (bin\ffmpeg.exe bin\ffprobe.exe bin\ffplay.exe) do if not exist %%F exit /b 1
if not exist *.AppxBundle exit /b 1
powershell.exe -NoProfile -Command "$ErrorActionPreference='Stop'; Compress-Archive -Path bin,fonts,*.AppxBundle,ComprClip.ico,README.txt,ComprClip.exe,Uninstall.exe -DestinationPath payload.zip -Force" || exit /b 1
"%CSC%" %ARGS% /out:ComprClip-Setup.exe /r:System.IO.Compression.dll /r:Microsoft.CSharp.dll /resource:payload.zip,payload Setup.cs || exit /b 1
del payload.zip
echo Ready: ComprClip-Setup.exe
