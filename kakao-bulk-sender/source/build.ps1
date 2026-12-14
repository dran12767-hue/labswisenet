# 카톡 단체발송 빌드
# dist/카톡 단체발송/ 폴더와 dist/Kakao-Bulk-Sender.zip 을 만들어요.
# 필요한 것: Python 3.12 (python 명령이 되는 상태)
$ErrorActionPreference = "Stop"
$src  = $PSScriptRoot
$root = Split-Path $src -Parent
$dist = Join-Path $root "dist"
$work = Join-Path $root "build"
$name = "카톡 단체발송"

python -m pip install --quiet -r (Join-Path $src "requirements.txt") pyinstaller
if ($LASTEXITCODE) { throw "pip install 실패" }

python -m PyInstaller --noconfirm --windowed --name $name `
    --icon (Join-Path $src "icon.ico") `
    --add-data "$(Join-Path $src 'icon.ico');." `
    --collect-all tkinterdnd2 `
    --distpath $dist --workpath $work --specpath $work `
    (Join-Path $src "kakao_sender.pyw")
if ($LASTEXITCODE) { throw "PyInstaller 실패" }

Copy-Item (Join-Path $src "명단_샘플.xlsx") (Join-Path $dist $name) -Force
$zip = Join-Path $dist "Kakao-Bulk-Sender.zip"
if (Test-Path $zip) { Remove-Item $zip }
Compress-Archive -Path (Join-Path $dist $name) -DestinationPath $zip
Write-Host "완료: $zip"
