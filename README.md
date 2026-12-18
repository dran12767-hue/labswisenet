# 업무 도구 모음

업무에 쓰는 작은 프로그램들을 모아 둔 저장소예요. 프로그램마다 폴더가 하나씩 있어요.

| 프로그램 | 설명 | 폴더 |
|---|---|---|
| **통합 실행기** | 아래 프로그램을 골라 설치·실행·업데이트해요 (윈도우 전용) | [launcher](launcher/) |
| QR 포스터 만들기 | QR 이미지와 문구로 안내 포스터 PNG 만들기 | [qr-poster](qr-poster/) |
| QR 명함 만들기 | QR·이미지를 끌어다 놓고 명함 앞·뒷면 시안 이미지와 인쇄용 AI·PDF 만들기 (윈도우 전용) | [qr-card](qr-card/) |
| 굿밸런스 데일리 자동화 | 추적이력, 현금영수증을 자동으로 발급해줘요 (윈도우 전용) | [daily-automation](daily-automation/) |
| 카톡 단체발송 | 엑셀·CSV 명단의 거래처에게 카카오톡으로 사진과 문구를 한 명씩 보내줘요 (윈도우 전용) | [kakao-bulk-sender](kakao-bulk-sender/) |
| 제품 정리 도우미 | 케어톡 어드민 제품을 검색·선택해 엑셀·리플렛·브로셔·카탈로그로 내보내요 (윈도우 전용) | [product-helper](product-helper/) |
| 이미지 업스케일러 | 이미지를 끌어다 놓으면 AI로 선명하게 키우고, 원본과 비교한 뒤 저장해요 (윈도우 전용) | [image-upscaler](image-upscaler/) |

## 링크

- **전체 목록 페이지**: GitHub Pages 주소 (`https://<아이디>.github.io/<저장소>/`)
- **프로그램별 웹 버전**: `https://<아이디>.github.io/<저장소>/<폴더>/`
- **윈도우 프로그램**: 저장소의 Releases 페이지

## 새 프로그램 추가하기

1. 새 폴더를 만들고 `icon.png`를 넣어요. 웹 버전이 있으면 `index.html`도 넣어요.
2. 윈도우 프로그램을 `<폴더>-v<버전>` 태그로 Releases에 올려요.
3. `programs.json`에 항목을 추가하고 `python tools/update_programs.py <폴더> <버전>`을 실행해요. 주소·크기·해시가 채워져요.
4. 이 README 표에도 한 줄 추가해요.

목록 페이지와 통합 실행기가 모두 `programs.json`을 읽어서 양쪽에 같이 나타나요.

## 새 버전 올리기

1. 그 프로그램 파일만 새 태그로 Releases에 올려요. 다른 프로그램 파일은 함께 넣지 않아도 돼요.
2. `python tools/update_programs.py <폴더> <버전>`을 실행하고 `programs.json`을 커밋해요. 이때부터 실행기에 업데이트가 보여요.

이미 올린 릴리스의 파일을 바꿨다면 꼭 2번을 다시 해 주세요. 해시가 다르면 실행기가 설치하지 않아요.
