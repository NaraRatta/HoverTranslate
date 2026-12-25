@echo off
rem Rebuild HoverTranslate.exe with the compiler included in Windows.
setlocal
cd /d "%~dp0"
set FW=%WINDIR%\Microsoft.NET\Framework64\v4.0.30319
set MD=%WINDIR%\System32\WinMetadata
"%FW%\csc.exe" /nologo /codepage:65001 /optimize /target:winexe /platform:x64 /win32manifest:app.manifest /win32icon:app.ico /out:HoverTranslate.exe ^
 /r:"%FW%\System.Runtime.dll" /r:"%FW%\System.Runtime.InteropServices.WindowsRuntime.dll" /r:"%FW%\System.Runtime.WindowsRuntime.dll" ^
 /r:"%FW%\System.Threading.Tasks.dll" /r:System.Net.Http.dll /r:System.Web.Extensions.dll /r:System.Windows.Forms.dll /r:System.Drawing.dll /r:System.IO.Compression.dll ^
 /r:"%FW%\WPF\UIAutomationClient.dll" /r:"%FW%\WPF\UIAutomationTypes.dll" /r:"%FW%\WPF\WindowsBase.dll" /r:"%MD%\Windows.Foundation.winmd" /r:"%MD%\Windows.Media.winmd" /r:"%MD%\Windows.Graphics.winmd" /r:"%MD%\Windows.Globalization.winmd" /r:"%MD%\Windows.Storage.winmd" /r:"%MD%\Windows.Data.winmd" /r:"%MD%\Windows.UI.winmd" ^
 HoverTranslate.cs BarPanel.cs SettingsForm.cs PinnedForm.cs SetupForm.cs DelayBox.cs Notice.cs Engine.cs Languages.cs MenuWords.cs Mixed.cs PaddleOcr.cs MouseGuard.cs MotionGuard.cs Store.cs Packs.cs Library.cs Topics.cs Suggest.cs AreaPicker.cs Pages.cs Updater.cs Latest.cs LineBox.cs Marks.cs Overlay.cs Hotkeys.cs SecondMouse.cs Compose.cs Installed.cs Version.cs
if errorlevel 1 (echo BUILD FAILED & exit /b 1)
echo BUILD OK
