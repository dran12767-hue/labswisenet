# 이미지 업스케일러

이미지를 끌어다 놓으면 AI(Real-ESRGAN)로 선명하게 키워 줘요. (윈도우 전용)

- 여러 장이나 폴더째 넣을 수 있어요. PNG, JPG, WEBP, BMP, TIFF를 열 수 있어요.
- **크기 선택**: 2배·3배·4배, 또는 가로·세로 픽셀 직접 입력(비율 유지, 원본의 8배까지).
- **비교 미리보기**: 손잡이를 끌어 원본과 결과를 비교하고, 휠로 확대해서 볼 수 있어요.
- PNG, JPG, WEBP로 한 장씩 또는 한꺼번에 저장해요.
- 이미지는 PC 안에서만 처리하고 어디에도 올리지 않아요.

## 받는 곳

- **윈도우 프로그램**: 저장소의 Releases에서 `Image-Upscaler.exe`를 받아 실행해요. 설치는 필요 없어요.
  처음 실행하면 바탕화면과 시작 메뉴에 바로가기가 생겨요. 파일을 옮겼다면 옮긴 곳에서 한 번 실행하면 바로가기도 바뀌어요.
- 웹 버전은 없어요.

## 쓰기 전에

- Vulkan을 지원하는 그래픽카드가 필요해요. 오류가 나면 그래픽 드라이버를 업데이트해 보세요.
- GTX 1060에서 1280×720을 4배로 키우는 데 사진은 약 18초, 일러스트는 약 7초 걸렸어요.
- AI가 없는 디테일을 그려 넣는 방식이라 작은 얼굴이나 글자는 원본과 달라질 수 있어요. 저장하기 전에 비교해 보세요.

## 고치는 방법 (개발용)

- `source/upscaler.pyw`: 화면
- `source/engine.py`: 업스케일 처리와 저장
- `source/make_shortcut.py`: 바로가기 만들기
- 빌드: `powershell -ExecutionPolicy Bypass -File source/build.ps1`
  - Python 3.12가 필요해요. AI 엔진을 자동으로 받고 `dist/Image-Upscaler.exe`를 만들어요.
- 실행 옵션: `--no-install`(바로가기를 만들지 않음), `--check 입력 출력`(화면 없이 2배로 키워 확인)

## 사용한 오픈소스

[Real-ESRGAN](https://github.com/xinntao/Real-ESRGAN)(BSD-3-Clause), [Real-ESRGAN-ncnn-vulkan](https://github.com/xinntao/Real-ESRGAN-ncnn-vulkan)(MIT), [ncnn](https://github.com/Tencent/ncnn)(BSD-3-Clause), [PySide6/Qt](https://doc.qt.io/qtforpython-6/)(LGPL-3.0), [Pillow](https://github.com/python-pillow/Pillow)(MIT-CMU). 라이선스 전문은 [source/licenses](source/licenses/)에 있어요.
