# 바탕화면에 '제품 정리 도우미' 바로가기를 만듭니다.
# 프로그램 폴더를 다른 곳으로 옮긴 뒤에는 이 파일을 마우스 오른쪽 클릭 → 'PowerShell에서 실행' 하면 바로가기가 새 위치로 바뀝니다.
$ErrorActionPreference = 'Stop'
$here = Split-Path -Parent $MyInvocation.MyCommand.Path
$exe = Join-Path $here '제품정리도우미.exe'
$desktop = [Environment]::GetFolderPath('Desktop')
$lnk = Join-Path $desktop '제품 정리 도우미.lnk'
$ws = New-Object -ComObject WScript.Shell
$sc = $ws.CreateShortcut($lnk)
$sc.TargetPath = $exe
$sc.WorkingDirectory = $here
$sc.IconLocation = "$exe,0"
$sc.Description = '케어톡 제품 검색 · 선택 · 엑셀/리플렛/브로셔/카탈로그 내보내기'
$sc.Save()
Write-Output "바로가기를 만들었습니다: $lnk"
