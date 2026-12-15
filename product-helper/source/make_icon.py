# 앱 아이콘(assets/icon.ico, icon.png)을 만듭니다.
import os
from PIL import Image, ImageDraw

BASE = os.path.dirname(os.path.abspath(__file__))
OUT = os.path.join(BASE, "assets")
os.makedirs(OUT, exist_ok=True)

S = 1024
img = Image.new("RGBA", (S, S), (0, 0, 0, 0))
d = ImageDraw.Draw(img)

# 파란 둥근 사각형 배경 (위→아래 살짝 그라데이션)
grad = Image.new("RGBA", (S, S))
gd = ImageDraw.Draw(grad)
top, bot = (66, 145, 255), (27, 100, 218)
for y in range(S):
    t = y / (S - 1)
    gd.line([(0, y), (S, y)], fill=tuple(int(top[i] + (bot[i] - top[i]) * t) for i in range(3)) + (255,))
mask = Image.new("L", (S, S), 0)
ImageDraw.Draw(mask).rounded_rectangle([40, 40, S - 40, S - 40], radius=230, fill=255)
img.paste(grad, (0, 0), mask)

# 흰 카드(제품 목록) 두 장
d.rounded_rectangle([220, 250, 700, 330], radius=40, fill=(255, 255, 255, 150))
d.rounded_rectangle([220, 380, 600, 460], radius=40, fill=(255, 255, 255, 150))
d.rounded_rectangle([220, 510, 520, 590], radius=40, fill=(255, 255, 255, 150))

# 돋보기
cx, cy, r = 610, 560, 165
d.ellipse([cx - r, cy - r, cx + r, cy + r], fill=(255, 255, 255, 255))
d.ellipse([cx - r + 52, cy - r + 52, cx + r - 52, cy + r - 52], fill=(49, 130, 246, 255))
d.line([(cx + 112, cy + 112), (cx + 250, cy + 250)], fill=(255, 255, 255, 255), width=92)
d.ellipse([cx + 250 - 46, cy + 250 - 46, cx + 250 + 46, cy + 250 + 46], fill=(255, 255, 255, 255))
# 돋보기 안의 체크
d.line([(cx - 58, cy + 2), (cx - 14, cy + 46), (cx + 62, cy - 40)], fill=(255, 255, 255, 255), width=34, joint="curve")

img.resize((256, 256), Image.LANCZOS).save(os.path.join(OUT, "icon.png"))
img.save(os.path.join(OUT, "icon.ico"), sizes=[(16, 16), (24, 24), (32, 32), (48, 48), (64, 64), (128, 128), (256, 256)])
print("아이콘 생성 완료:", OUT)
