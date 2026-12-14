# Pretendard 글꼴 설치 (현재 사용자용, 관리자 권한 필요 없음)
# 출처: https://github.com/orioncactus/pretendard (SIL Open Font License 1.1)
# 프로그램(WinForms/GDI+)은 OTF(CFF)를 못 쓰므로 TrueType(.ttf) 판을 설치하고, 먼저 깔린 OTF 등록은 정리함
$ErrorActionPreference = 'Stop'
$version = '1.3.9'
$url = "https://github.com/orioncactus/pretendard/releases/download/v$version/Pretendard-$version.zip"
$work = Join-Path $env:TEMP "pretendard-install"
$zip = Join-Path $work "Pretendard-$version.zip"
$fontDir = Join-Path $env:LOCALAPPDATA 'Microsoft\Windows\Fonts'
$regPath = 'HKCU:\Software\Microsoft\Windows NT\CurrentVersion\Fonts'

if (Test-Path $work) { Remove-Item $work -Recurse -Force }
New-Item -ItemType Directory -Force $work, $fontDir | Out-Null

Write-Host "내려받는 중: $url"
[Net.ServicePointManager]::SecurityProtocol = [Net.SecurityProtocolType]::Tls12
Invoke-WebRequest -Uri $url -OutFile $zip -UseBasicParsing
Write-Host ("받은 파일 크기: {0:N1} MB" -f ((Get-Item $zip).Length / 1MB))

Add-Type -AssemblyName System.IO.Compression.FileSystem
$extract = Join-Path $work 'files'
[IO.Compression.ZipFile]::ExtractToDirectory($zip, $extract)

$fonts = Get-ChildItem $extract -Recurse -Filter 'Pretendard-*.ttf' | Where-Object { $_.DirectoryName -match '\\public\\static\\alternative$' }
if ($fonts.Count -eq 0) { throw 'zip 안에서 public\static\alternative\Pretendard-*.ttf 파일을 찾지 못했어요.' }

$sig = @'
[DllImport("gdi32.dll", CharSet = CharSet.Unicode)] public static extern int AddFontResource(string file);
[DllImport("gdi32.dll", CharSet = CharSet.Unicode)] public static extern bool RemoveFontResource(string file);
'@
$gdi = Add-Type -MemberDefinition $sig -Name Gdi2 -Namespace FontInstall -PassThru

# 1) 예전에 넣은 OTF 등록 정리
$props = (Get-ItemProperty -Path $regPath).PSObject.Properties | Where-Object { $_.Name -like 'Pretendard * (OpenType)' }
foreach ($p in $props) {
    $file = [string]$p.Value
    [void]$gdi::RemoveFontResource($file)
    Remove-ItemProperty -Path $regPath -Name $p.Name
    try { Remove-Item $file -Force -ErrorAction Stop } catch { Write-Host "OTF 파일은 사용 중이라 다시 시작하면 정리돼도 괜찮아요: $file" }
    Write-Host "OTF 등록 해제: $($p.Name)"
}

# 2) TTF 설치
foreach ($f in $fonts) {
    $target = Join-Path $fontDir $f.Name
    if (-not (Test-Path $target)) { Copy-Item $f.FullName $target }
    $weight = $f.BaseName -replace '^Pretendard-', ''
    Set-ItemProperty -Path $regPath -Name "Pretendard $weight (TrueType)" -Value $target
    [void]$gdi::AddFontResource($target)
    Write-Host "설치: $($f.Name)"
}

Remove-Item $work -Recurse -Force
Write-Host "PRETENDARD_INSTALL_OK ($($fonts.Count)개)"
