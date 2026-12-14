# Build "QR poster maker"
#  - ..\index.html, ..\icon.png : web version (served by GitHub Pages)
#  - ..\dist\<name>.exe        : Windows program (uploaded to Releases)
# Run: powershell -ExecutionPolicy Bypass -File build.ps1
$src = $PSScriptRoot
$app = Split-Path $src -Parent
$csc = "C:\Windows\Microsoft.NET\Framework64\v4.0.30319\csc.exe"
# exe name in Korean, written as char codes so this file's encoding never matters
$exeName = "QR" + (-join ([char[]](0xD3EC, 0xC2A4, 0xD130, 0xB9CC, 0xB4E4, 0xAE30))) + ".exe"
$utf8 = New-Object System.Text.UTF8Encoding $false

# 1) Web page with Pretendard embedded, so it looks the same offline
$weights = @{ Regular = 400; Medium = 500; Bold = 700; ExtraBold = 800 }
$css = foreach ($k in 'Regular', 'Medium', 'Bold', 'ExtraBold') {
    $b64 = [Convert]::ToBase64String([IO.File]::ReadAllBytes("$src\fonts\Pretendard-$k.woff2"))
    "@font-face{font-family:'Pretendard';font-weight:$($weights[$k]);font-style:normal;font-display:block;src:url(data:font/woff2;base64,$b64) format('woff2');}"
}
$html = [IO.File]::ReadAllText("$src\qr-poster.html", $utf8)
$html = $html.Replace('/*EMBEDDED_FONTS*/', ($css -join "`n"))
$html = [regex]::Replace($html, '<link rel="stylesheet" id="cdn-pretendard"[^>]*>', '')
[IO.File]::WriteAllText("$app\index.html", $html, $utf8)
Copy-Item "$src\icon.png" "$app\icon.png" -Force
"web: index.html"

# 2) Windows program
New-Item -ItemType Directory -Force "$app\dist" | Out-Null
$tmpOut = "$app\dist\build-tmp.exe"
& $csc /nologo /target:winexe /codepage:65001 `
    /out:"$tmpOut" `
    /win32icon:"$src\app.ico" `
    /resource:"$app\index.html",index.html `
    /resource:"$src\icon.png",icon.png `
    /reference:System.Windows.Forms.dll `
    "$src\Launcher.cs"
if ($LASTEXITCODE -eq 0) {
    Move-Item -Force $tmpOut (Join-Path "$app\dist" $exeName)
    "exe: dist\$exeName"
}
