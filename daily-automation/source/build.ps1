$ErrorActionPreference = 'Stop'
# 결과: daily-automation\dist\굿밸런스 데일리 자동화\ (exe + 양식) 와 dist\GoodBalance-Daily.zip
$dist = Join-Path (Split-Path -Parent $PSScriptRoot) 'dist'
$out = Join-Path $dist '굿밸런스 데일리 자동화'
New-Item -ItemType Directory -Force $out, (Join-Path $out '양식') | Out-Null
$csc = 'C:\Windows\Microsoft.NET\Framework64\v4.0.30319\csc.exe'
# 경로가 길면 컴파일러가 임시 파일을 못 만들어서, 짧은 임시 폴더에서 빌드한 뒤 옮겨요.
$tmpExe = Join-Path $env:TEMP 'gb-daily-build.exe'
& $csc /nologo /target:winexe /optimize+ /codepage:65001 "/out:$tmpExe" "/win32icon:$PSScriptRoot\app.ico" /reference:System.dll /reference:System.Core.dll /reference:System.Data.dll /reference:System.Drawing.dll /reference:System.Windows.Forms.dll /reference:System.Xml.dll /reference:System.IO.Compression.dll /reference:System.IO.Compression.FileSystem.dll /reference:Microsoft.VisualBasic.dll /reference:System.Security.dll /reference:System.Web.Extensions.dll "/resource:$PSScriptRoot\foodtrace.js,foodtrace.js" "$PSScriptRoot\Core.cs" "$PSScriptRoot\App.cs" "$PSScriptRoot\Foodtrace.cs"
if ($LASTEXITCODE -ne 0) { throw 'Build failed' }
Move-Item $tmpExe (Join-Path $out '굿밸런스 데일리 자동화.exe') -Force
Copy-Item (Join-Path $PSScriptRoot 'templates\*.xlsx') (Join-Path $out '양식') -Force
Copy-Item (Join-Path $PSScriptRoot 'app.ico') (Join-Path $out '아이콘.ico') -Force
$zip = Join-Path $dist 'GoodBalance-Daily.zip'
if (Test-Path $zip) { Remove-Item $zip }
Add-Type -AssemblyName System.IO.Compression.FileSystem
[IO.Compression.ZipFile]::CreateFromDirectory($out, $zip, 'Optimal', $true)
'BUILD OK'
