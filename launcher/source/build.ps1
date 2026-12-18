# Builds ..\dist\Work-Tools.exe with the C# compiler that ships with Windows.
# Run: powershell -ExecutionPolicy Bypass -File build.ps1
$ErrorActionPreference = "Stop"
$src = $PSScriptRoot
$dist = Join-Path (Split-Path $src -Parent) "dist"
$fw = "C:\Windows\Microsoft.NET\Framework64\v4.0.30319"
New-Item -ItemType Directory -Force $dist | Out-Null
& "$fw\csc.exe" /nologo /target:winexe /optimize /codepage:65001 "/out:$dist\Work-Tools.exe" "/win32icon:$src\app.ico" `
    "/resource:$src\ui.xaml,ui.xaml" "/resource:$src\app.ico,app.ico" "/lib:$fw\WPF" `
    /r:PresentationCore.dll /r:PresentationFramework.dll /r:WindowsBase.dll /r:System.Xaml.dll /r:System.Core.dll `
    /r:Microsoft.CSharp.dll /r:System.Web.Extensions.dll /r:System.IO.Compression.dll /r:System.IO.Compression.FileSystem.dll `
    "$src\App.cs" "$src\Core.cs"
if ($LASTEXITCODE) { throw "build failed" }
Write-Host "done: $dist\Work-Tools.exe"
