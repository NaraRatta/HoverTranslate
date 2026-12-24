@echo off
rem Build the app, then pack it into installer\HoverTranslate-Setup.exe
setlocal
cd /d "%~dp0"
call "%~dp0build.cmd" || exit /b 1
set FW=%WINDIR%\Microsoft.NET\Framework64\v4.0.30319
set PACK=%TEMP%\HoverTranslate-pack-%RANDOM%%RANDOM%
mkdir "%PACK%\files\ocr" "%PACK%\files\basic" || exit /b 1
copy /y HoverTranslate.exe "%PACK%\files" >nul && copy /y ocr\*.* "%PACK%\files\ocr" >nul && copy /y basic\*.txt "%PACK%\files\basic" >nul || exit /b 1
powershell -NoProfile -Command "Add-Type -A System.IO.Compression.FileSystem; [IO.Compression.ZipFile]::CreateFromDirectory('%PACK%\files','%PACK%\app.zip')" || exit /b 1
"%FW%\csc.exe" /nologo /codepage:65001 /optimize /target:winexe /platform:x64 /win32manifest:installer\setup.manifest /win32icon:app.ico /out:installer\HoverTranslate-Setup.exe ^
 /resource:"%PACK%\app.zip",app.zip /r:System.Windows.Forms.dll /r:System.Drawing.dll /r:System.IO.Compression.dll /r:System.Net.Http.dll /r:System.Web.Extensions.dll installer\Setup.cs Installed.cs Latest.cs Version.cs
set RESULT=%ERRORLEVEL%
rmdir /s /q "%PACK%"
if not %RESULT%==0 (echo SETUP BUILD FAILED & exit /b 1)
echo SETUP BUILD OK
