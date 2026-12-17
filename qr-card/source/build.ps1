# Build "QR card maker"
#  - ..\dist\<name>.exe : Windows program (uploaded to Releases as QR-Card-Maker.exe)
#  - ..\icon.png        : icon for the program list page
# Run: powershell -ExecutionPolicy Bypass -File build.ps1
$src = $PSScriptRoot
$app = Split-Path $src -Parent
$csc = "C:\Windows\Microsoft.NET\Framework64\v4.0.30319\csc.exe"
# exe name in Korean, written as char codes so this file's encoding never matters
$exeName = "QR" + (-join ([char[]](0xBA85, 0xD568, 0xB9CC, 0xB4E4, 0xAE30))) + ".exe"

# 1) Icon (app.ico + icon.png)
if (-not (Test-Path "$src\app.ico")) {
    & powershell -NoProfile -ExecutionPolicy Bypass -File "$src\make-icon.ps1" -Out "$src\app.ico"
}
Copy-Item "$src\icon.png" "$app\icon.png" -Force

# 2) Windows program
New-Item -ItemType Directory -Force "$app\dist" | Out-Null
$tmpOut = "$app\dist\build-tmp.exe"
& $csc /nologo /target:winexe /optimize /codepage:65001 `
    /out:"$tmpOut" `
    /win32icon:"$src\app.ico" `
    /resource:"$src\to-ai.jsx",to-ai.jsx `
    /reference:System.Windows.Forms.dll /reference:System.Drawing.dll `
    /reference:System.Xml.dll /reference:System.Core.dll `
    "$src\QRCard.cs"
if ($LASTEXITCODE -eq 0) {
    Move-Item -Force $tmpOut (Join-Path "$app\dist" $exeName)
    "exe: dist\$exeName"
}
