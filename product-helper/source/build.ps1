# 제품 정리 도우미 빌드
# dist/제품정리도우미/ 폴더와 dist/Product-Helper.zip 을 만들어요.
# 필요한 것: Python 3.12 (python 명령이 되는 상태), Microsoft Edge (PDF 만들 때 사용)
$ErrorActionPreference = "Stop"
$src  = $PSScriptRoot
$root = Split-Path $src -Parent
$dist = Join-Path $root "dist"
$work = Join-Path $root "build"
$name = "제품정리도우미"

python -m pip install --quiet -r (Join-Path $src "requirements.txt") pyinstaller
if ($LASTEXITCODE) { throw "pip install 실패" }

python -m PyInstaller --noconfirm --clean --noconsole --onedir --name $name `
    --icon (Join-Path $src "assets\icon.ico") `
    --add-data "$(Join-Path $src 'ui.html');." `
    --add-data "$(Join-Path $src 'assets');assets" `
    --collect-all webview --collect-all clr_loader --collect-all pythonnet --hidden-import clr `
    --distpath $dist --workpath $work --specpath $work `
    (Join-Path $src "caretoc_app.py")
if ($LASTEXITCODE) { throw "PyInstaller 실패" }

# 빈 로그인 설정 파일과 안내 파일을 같이 넣어요
foreach ($f in "config.ini", "사용방법.txt", "바탕화면_바로가기_만들기.ps1") {
    Copy-Item (Join-Path $src $f) (Join-Path $dist $name) -Force
}
# 인터넷에서 받은 파일이어도 프로그램 창이 열리게 하는 설정
Copy-Item (Join-Path $src "assets\app.config") (Join-Path $dist "$name\$name.exe.config") -Force
$zip = Join-Path $dist "Product-Helper.zip"
if (Test-Path $zip) { Remove-Item $zip }
Compress-Archive -Path (Join-Path $dist $name) -DestinationPath $zip
Write-Host "완료: $zip"
