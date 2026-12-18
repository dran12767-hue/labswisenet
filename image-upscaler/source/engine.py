"""업스케일 처리. engine 폴더에 Real-ESRGAN이 있으면 AI로, 없으면 일반 확대로 처리합니다."""
import os
import re
import subprocess
import tempfile
import threading

from PIL import Image, ImageFilter, ImageOps

APP_DIR = os.path.dirname(os.path.abspath(__file__))
ENGINE_DIR = os.path.join(APP_DIR, "engine")
ENGINE_EXE = os.path.join(ENGINE_DIR, "realesrgan-ncnn-vulkan.exe")
NO_WINDOW = getattr(subprocess, "CREATE_NO_WINDOW", 0)

SUPPORTED = (".png", ".jpg", ".jpeg", ".webp", ".bmp", ".tif", ".tiff")
MODELS = {"photo": "realesrgan-x4plus", "anime": "realesrgan-x4plus-anime"}
NATIVE = 4  # 두 모델 모두 4배 고정
MAX_SCALE = 8
MAX_PIXELS = 120_000_000


class Cancelled(Exception):
    pass


def available():
    return os.path.isfile(ENGINE_EXE)


def load_image(path):
    """회전 정보를 적용하고 RGB 또는 RGBA로 통일해서 엽니다."""
    with Image.open(path) as im:
        im = ImageOps.exif_transpose(im)
        alpha = "A" in im.getbands() or "transparency" in im.info
        return im.convert("RGBA" if alpha else "RGB")


def check_size(src, dst):
    """문제가 있으면 안내 문구를, 없으면 None을 돌려줍니다."""
    if dst[0] < src[0] or dst[1] < src[1]:
        return "원본보다 작은 크기예요"
    if dst[0] > src[0] * MAX_SCALE + 1:
        return f"원본의 {MAX_SCALE}배까지만 키울 수 있어요"
    if dst[0] * dst[1] > MAX_PIXELS:
        return "결과가 너무 커요 (최대 1억 2천만 화소)"
    return None


def _run(src, dst, model, progress, cancel):
    proc = subprocess.Popen(
        [ENGINE_EXE, "-i", src, "-o", dst, "-n", model, "-s", str(NATIVE), "-f", "png"],
        cwd=ENGINE_DIR, stdout=subprocess.PIPE, stderr=subprocess.STDOUT,
        creationflags=NO_WINDOW, text=True, encoding="utf-8", errors="replace",
    )
    log = []

    def watch():  # 엔진이 출력을 내지 않는 동안에도 취소가 바로 먹히게 함
        while proc.poll() is None:
            if cancel.wait(0.1):
                proc.kill()
                return

    threading.Thread(target=watch, daemon=True).start()
    try:
        for line in proc.stdout:
            m = re.match(r"\s*([\d.]+)%", line)
            if m:
                progress(float(m.group(1)) / 100)
            elif line.strip():
                log.append(line.strip())
    finally:
        proc.stdout.close()
        proc.wait()
    if cancel.is_set():
        raise Cancelled
    if proc.returncode or not os.path.isfile(dst):
        raise RuntimeError("AI 엔진 오류\n" + "\n".join(log[-6:]))


def upscale(img, target, kind, progress, cancel):
    if not available():
        progress(0.3)
        out = img.resize(target, Image.LANCZOS)
        out = out.filter(ImageFilter.UnsharpMask(radius=1.2, percent=60, threshold=2))
        if cancel.is_set():
            raise Cancelled
        return out

    passes = 2 if target[0] > img.width * NATIVE + 1 else 1
    with tempfile.TemporaryDirectory(prefix="upscaler_") as tmp:
        for i in range(passes):
            src, dst = os.path.join(tmp, f"in{i}.png"), os.path.join(tmp, f"out{i}.png")
            img.save(src, compress_level=1)
            _run(src, dst, MODELS[kind], lambda p, i=i: progress((i + p) / passes), cancel)
            with Image.open(dst) as r:
                img = r.convert("RGBA" if "A" in r.getbands() else "RGB")
            if i < passes - 1:  # 두 번째 단계가 정확히 목표 크기가 되도록 줄임
                img = img.resize((-(-target[0] // NATIVE), -(-target[1] // NATIVE)), Image.LANCZOS)
    return img if img.size == target else img.resize(target, Image.LANCZOS)


def save_image(img, path):
    ext = os.path.splitext(path)[1].lower()
    if ext in (".jpg", ".jpeg"):
        if img.mode == "RGBA":
            bg = Image.new("RGB", img.size, "white")
            bg.paste(img, mask=img.getchannel("A"))
            img = bg
        img.save(path, quality=95, subsampling=0)
    elif ext == ".webp":
        if max(img.size) > 16383:
            raise ValueError("WEBP는 한 변이 16,383px까지만 돼요. PNG나 JPG로 저장해 주세요.")
        img.save(path, quality=95)
    else:
        img.save(path)
