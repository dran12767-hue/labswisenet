# QR 포스터 만들기

QR 이미지를 끌어다 놓고 문구만 입력하면 세로형 안내 포스터를 PNG로 만들어 주는 프로그램이에요.

## 쓰는 방법

1. QR 이미지를 창 아무 곳에나 끌어다 놓아요. QR 바깥의 흰 여백은 자동으로 잘라내요.
2. 큰 제목 두 줄, 작은 안내 문구, 아래 프로그램 이름을 입력해요. 굵게 쓸 부분은 `**이렇게**` 감싸요.
3. 글꼴, 위쪽 배경색 또는 배경 이미지, 저장 크기를 골라요.
4. **PNG로 저장하기**를 눌러요.

### 권장 이미지 크기 (인쇄용 1500px 기준)

| 이미지 | 권장 크기 |
|---|---|
| QR | 880 × 880px 이상, 정사각형 |
| 배경 | 1500 × 1254px (비율이 다르면 가운데 기준으로 잘려요) |

## 받는 곳

- **바로 쓰기 (웹)**: 이 폴더의 `index.html`이 GitHub Pages로 열려요.
- **윈도우 프로그램**: 저장소의 Releases에서 `QR-Poster-Maker.exe`를 받아요.
  처음 실행하면 `AppData\Local\Programs\QRPosterMaker`에 설치되고 바탕화면·시작 메뉴에 바로가기가 생겨요.
  화면은 윈도우에 기본으로 있는 Microsoft Edge로 띄워요.

## 고치는 방법 (개발용)

- 화면과 포스터 그리는 코드: `source/qr-poster.html`
- 윈도우 실행 파일: `source/Launcher.cs`
- 아이콘 만들기: `source/MakeIcon.cs` → `app.ico`, `icon.png`
- 빌드: `powershell -ExecutionPolicy Bypass -File source/build.ps1`
  - `index.html` (글꼴을 넣은 웹 버전)과 `dist/` 아래 exe가 만들어져요.
  - 윈도우에 기본으로 있는 .NET Framework 컴파일러만 써서 따로 설치할 게 없어요.

## 글꼴

[Pretendard](https://github.com/orioncactus/pretendard) © Kil Hyung-jin, SIL Open Font License 1.1 (`source/fonts/LICENSE-Pretendard.txt`).
