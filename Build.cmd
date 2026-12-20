@echo off
setlocal
cd /d "%~dp0"
set "CSC=%SystemRoot%\Microsoft.NET\Framework64\v4.0.30319\csc.exe"
set "WPF=%SystemRoot%\Microsoft.NET\Framework64\v4.0.30319\WPF"
set "ARGS=/nologo /platform:x64 /optimize+ /codepage:65001 /lib:%WPF% /r:System.Xaml.dll /r:PresentationCore.dll /r:PresentationFramework.dll /r:WindowsBase.dll /r:WindowsFormsIntegration.dll /r:System.Windows.Forms.dll /r:System.Drawing.dll /r:System.Web.Extensions.dll /r:Microsoft.VisualBasic.dll /r:Microsoft.CSharp.dll /r:System.IO.Compression.dll"
set "GUI=/target:winexe /win32icon:ComprClip.ico /resource:ComprClip.ico,Icon /resource:Theme.xaml,Theme"
"%CSC%" %ARGS% %GUI% /resource:Main.xaml,Main /out:ComprClip.exe Core.cs Forecast.cs Performance.cs LivePacing.cs WorkerLifetime.cs WindowsIdentity.cs Tree.cs Ui.cs App.cs ThumbnailCache.cs Updates.cs VlcPlayer.cs LivePlayer.cs PreviewControls.cs PreviewWindow.cs || exit /b 1
"%CSC%" %ARGS% %GUI% /out:Uninstall.exe /define:REMOVE Setup.cs Ui.cs InstallFiles.cs WindowsIdentity.cs || exit /b 1
if /I "%1"=="test" (
 "%CSC%" %ARGS% /out:TreeTest.exe Core.cs Forecast.cs Performance.cs LivePacing.cs WorkerLifetime.cs Tree.cs tests\TreeTest.cs || exit /b 1
 TreeTest.exe || exit /b 1
 "%CSC%" %ARGS% /out:SmokeTest.exe /r:ComprClip.exe tests\SmokeTest.cs tests\CaptionTest.cs || exit /b 1
 SmokeTest.exe || exit /b 1
 "%CSC%" %ARGS% /out:InstallTest.exe InstallFiles.cs tests\InstallTest.cs || exit /b 1
 InstallTest.exe || exit /b 1
)
for %%F in (bin\ffmpeg.exe bin\ffprobe.exe bin\ffplay.exe bin\LICENSE bin\vlc\libvlc.dll bin\vlc\libvlccore.dll bin\vlc\plugins) do if not exist %%F exit /b 1
powershell.exe -NoProfile -Command "$ErrorActionPreference='Stop'; Compress-Archive -Path bin,ComprClip.ico,README.txt,ComprClip.exe,Uninstall.exe -DestinationPath payload.zip -Force" || exit /b 1
"%CSC%" %ARGS% %GUI% /out:ComprClip-Setup.exe /resource:payload.zip,payload Setup.cs Ui.cs InstallFiles.cs WindowsIdentity.cs || exit /b 1
del payload.zip
if /I "%1"=="test" (
 "%CSC%" %ARGS% /out:SetupWindowTest.exe tests\CaptionTest.cs tests\SetupWindowTest.cs || exit /b 1
 SetupWindowTest.exe || exit /b 1
 "%CSC%" %ARGS% /out:PlaybackTest.exe /r:ComprClip.exe tests\PlaybackTest.cs || exit /b 1
)
echo Ready: ComprClip-Setup.exe
