# QR 포스터 만들기

QR 이미지를 끌어다 놓고 문구만 입력하면 세로형 안내 포스터를 PNG로 만들어 주는 프로그램이에요.

## 템플릿

| 템플릿 | 모양 |
|---|---|
| 남색 기본 | 위쪽 남색 배경, 흰 글씨 제목 2줄 + 안내 문구 1줄 |
| 단계 안내 | 베이지 배경, 제목 3줄, 노란 말풍선 배지, 아래 안내 단계 3줄 |
| 원장님 추천 | 베이지 배경, 굵은 제목 2줄, 큰 QR |

템플릿마다 문구와 색상이 따로 저장돼요.

## 쓰는 방법

1. 템플릿을 골라요.
2. QR 이미지를 창 아무 곳에나 끌어다 놓아요. QR 바깥의 흰 여백은 자동으로 잘라내요.
3. 제목, 안내 문구, 아래 이름을 입력해요. 줄은 Enter로 바꾸고, 굵게 쓸 부분은 `**이렇게**` 감싸요.
4. 글꼴, 색상, 배경 이미지, 크기를 골라요.
5. **PNG로 저장하기** 또는 **인쇄하기**를 눌러요.

### 크기

| 크기 | 저장되는 그림 (300dpi) |
|---|---|
| 64 × 91mm | 756 × 1075px |
| A6 (105 × 148mm) | 1240 × 1748px |
| A5 (148 × 210mm) | 1748 × 2480px |
| A4 (210 × 297mm) | 2480 × 3508px |
| 화면용 | 가로 1500px |

용지 크기 PNG에는 300dpi 정보가 들어 있어서 인쇄 프로그램이 실제 크기로 알아봐요.
인쇄할 때는 배율을 **실제 크기(100%)**로 해 주세요. 용지 비율이 포스터와 조금 다르면 가장자리가 살짝 잘려요.
QR과 배경 이미지의 권장 크기는 고른 템플릿과 크기에 맞춰 화면에 바로 보여 줘요.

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
