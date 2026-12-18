# 이미지 업스케일러 빌드: dist/Image-Upscaler.exe 를 만들어요.
# 필요한 것: Python 3.12 (python 명령이 되는 상태)
$ErrorActionPreference = "Stop"
$src  = $PSScriptRoot
$root = Split-Path $src -Parent
$dist = Join-Path $root "dist"
$work = Join-Path $root "build"
$engine = Join-Path $src "engine"

# AI 엔진은 용량이 커서 저장소에 넣지 않고 공식 릴리스에서 받아요.
if (-not (Test-Path (Join-Path $engine "realesrgan-ncnn-vulkan.exe"))) {
    New-Item -ItemType Directory -Force $work, (Join-Path $engine "models") | Out-Null
    $zip = Join-Path $work "engine.zip"
    [Net.ServicePointManager]::SecurityProtocol = "Tls12"
    $ProgressPreference = "SilentlyContinue"
    Invoke-WebRequest -UseBasicParsing -OutFile $zip "https://github.com/xinntao/Real-ESRGAN/releases/download/v0.2.5.0/realesrgan-ncnn-vulkan-20220424-windows.zip"
    if ((Get-FileHash $zip).Hash -ne "abc02804e17982a3be33675e4d471e91ea374e65b70167abc09e31acb412802d") { throw "엔진 파일이 예상과 달라요" }
    $tmp = Join-Path $work "engine"
    Expand-Archive $zip $tmp -Force
    Copy-Item (Join-Path $tmp "models\realesrgan-x4plus*") (Join-Path $engine "models")
    Copy-Item (Join-Path $tmp "vcomp140.dll"), (Join-Path $tmp "realesrgan-ncnn-vulkan.exe") $engine
}

python -m pip install --quiet --disable-pip-version-check -r (Join-Path $src "requirements.txt") pyinstaller
if ($LASTEXITCODE) { throw "pip install 실패" }

python -m PyInstaller --noconfirm --clean --onefile --windowed --name "Image-Upscaler" `
    --icon (Join-Path $src "icon.ico") `
    --add-data "$(Join-Path $src 'icon.ico');." `
    --add-data "$engine;engine" `
    --add-data "$(Join-Path $src 'licenses');licenses" `
    --exclude-module numpy --exclude-module tkinter `
    --distpath $dist --workpath $work --specpath $work `
    (Join-Path $src "upscaler.pyw")
if ($LASTEXITCODE) { throw "PyInstaller 실패" }
Write-Host "완료: $(Join-Path $dist 'Image-Upscaler.exe')"
