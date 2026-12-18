# 통합 실행기 (업무 도구 모음)

실행기 하나만 받아서 필요한 프로그램을 설치하고, 실행하고, 업데이트해요. (윈도우 전용)

- `Work-Tools.exe`를 처음 실행하면 바탕화면과 시작 메뉴에 "업무 도구 모음" 바로가기가 생겨요.
- 실행기로 설치한 프로그램은 바로가기를 따로 만들지 않아요.
- 업데이트하거나 삭제해도 설정과 기록은 남아요. 이미 쓰던 프로그램의 설정이 있으면 설치할 때 복사해 와요.
- 받은 파일이 `programs.json`의 해시와 다르면 설치하지 않아요.

설치 위치: `%LOCALAPPDATA%\Programs\WorkTools` (프로그램은 그 안의 `apps` 폴더)

## programs.json 항목

| 이름 | 뜻 |
|---|---|
| `version`, `tag`, `file` | 버전, 릴리스 태그, 릴리스에 올린 파일 이름 |
| `url`, `size`, `sha256` | `tools/update_programs.py`가 채워요 |
| `exe`, `args` | 실행할 파일과 실행 옵션 |
| `data` | 업데이트·삭제 때 건드리지 않을 설정과 기록 |
| `seed` | 프로그램이 자기 바로가기를 만들지 않게 미리 두는 표시 파일 |

## 고치는 방법 (개발용)

- `source/App.cs`, `source/ui.xaml`: 화면
- `source/Core.cs`: 설치·업데이트·삭제·실행
- 빌드: `powershell -ExecutionPolicy Bypass -File source/build.ps1` (윈도우에 있는 컴파일러만 써요)
- 테스트: `Work-Tools.exe --root <빈 폴더> --source <저장소 폴더>`로 실제 설치 폴더를 건드리지 않고 열 수 있어요.
- 새 버전을 올릴 때는 `App.cs`의 `AssemblyVersion`과 `programs.json`의 버전을 똑같이 맞춰 주세요.
