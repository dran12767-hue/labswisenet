# -*- coding: utf-8 -*-
"""리플렛 / 브로셔 / 카탈로그 (A4 PDF)
HTML로 디자인한 뒤 Windows에 기본 설치된 Microsoft Edge로 PDF 변환합니다.
"""
import html
import os
import re
import shutil
import subprocess
import tempfile
import time
from datetime import datetime

E = lambda s: html.escape(str(s if s is not None else ""))

EDGE_PATHS = [
    r"C:\Program Files (x86)\Microsoft\Edge\Application\msedge.exe",
    r"C:\Program Files\Microsoft\Edge\Application\msedge.exe",
    os.path.expandvars(r"%LOCALAPPDATA%\Microsoft\Edge\Application\msedge.exe"),
]

# 상품구분별 포인트 색 (진한색, 연한 배경, 중간)
ACCENT = {
    "건강기능식품": ("#3182F6", "#EAF3FF", "#9CC4FF"),
    "일반식품": ("#0EA371", "#E6F7EF", "#8FDDBF"),
    "해외구매대행": ("#7B4DFF", "#F1ECFF", "#C2AEFF"),
    "화장품": ("#F2547D", "#FFEDF2", "#FFB3C6"),
    "소모품": ("#F08C00", "#FFF4E2", "#FFD08A"),
    "기타상품": ("#4E5968", "#F2F4F6", "#C5CCD4"),
    "묶음상품": ("#00A3BF", "#E3F8FB", "#93E1EE"),
    "미지정": ("#4E5968", "#F2F4F6", "#C5CCD4"),
}


def acc(seg):
    return ACCENT.get(seg or "", ACCENT["미지정"])


# 간단한 선 아이콘 (SVG)
ICON = {
    "pill": '<path d="M10.5 3.5a5 5 0 0 1 7 7l-7 7a5 5 0 0 1-7-7z"/><path d="m8.5 8.5 7 7"/>',
    "clock": '<circle cx="12" cy="12" r="9"/><path d="M12 7v5l3 2"/>',
    "box": '<path d="M3 7.5 12 3l9 4.5v9L12 21l-9-4.5z"/><path d="M3 7.5 12 12l9-4.5M12 12v9"/>',
    "alert": '<path d="M12 3 2 20h20z"/><path d="M12 10v4M12 17h.01"/>',
    "leaf": '<path d="M5 19c0-8 5-13 15-14-1 10-6 15-14 15"/><path d="M5 19 13 11"/>',
    "shield": '<path d="M12 3 4 6v6c0 4.5 3.4 8.3 8 9 4.6-.7 8-4.5 8-9V6z"/><path d="m9 12 2 2 4-4"/>',
    "info": '<circle cx="12" cy="12" r="9"/><path d="M12 11v6M12 7.5h.01"/>',
    "star": '<path d="m12 3 2.7 5.6 6.1.9-4.4 4.3 1 6.1L12 17l-5.4 2.9 1-6.1-4.4-4.3 6.1-.9z"/>',
}


def icon(name, color="#fff", size="4.2mm", sw=2):
    return (f'<svg width="{size}" height="{size}" viewBox="0 0 24 24" fill="none" stroke="{color}" '
            f'stroke-width="{sw}" stroke-linecap="round" stroke-linejoin="round">{ICON[name]}</svg>')


FONT = ('<link rel="stylesheet" href="https://cdn.jsdelivr.net/gh/orioncactus/pretendard@v1.3.9/dist/web/'
        'variable/pretendardvariable-dynamic-subset.min.css">')

BASE_CSS = """
@page { size: A4; margin: 0; }
* { box-sizing: border-box; margin: 0; padding: 0; }
html, body { font-family: "Pretendard Variable", Pretendard, "Malgun Gothic", sans-serif; color: #191F28;
  -webkit-print-color-adjust: exact; print-color-adjust: exact; letter-spacing: -0.015em; }
.page { width: 210mm; height: 297mm; position: relative; overflow: hidden; page-break-after: always; background: #fff; }
.page:last-child { page-break-after: auto; }
img { display: block; }
.pill { display: inline-flex; align-items: center; font-size: 8pt; font-weight: 700; padding: 1.1mm 2.6mm;
  border-radius: 10mm; margin: 0 1.2mm 1.4mm 0; white-space: nowrap; }
.seg { display: inline-flex; align-items: center; gap: 1.2mm; font-size: 7.5pt; font-weight: 800; letter-spacing: .02em;
  padding: 1mm 2.4mm; border-radius: 10mm; color: #fff; }
.foot { position: absolute; left: 14mm; right: 14mm; bottom: 8mm; display: flex; justify-content: space-between;
  align-items: center; font-size: 7.5pt; color: #8B95A1; font-weight: 600; }
.foot .dot { display: inline-block; width: 1.6mm; height: 1.6mm; border-radius: 50%; background: #3182F6; margin-right: 2mm; vertical-align: middle; }
.blob { position: absolute; border-radius: 50%; }
"""


def find_edge():
    for p in EDGE_PATHS:
        if os.path.exists(p):
            return p
    return None


def html_to_pdf(html_path, pdf_path):
    edge = find_edge()
    if not edge:
        return False
    url = "file:///" + os.path.abspath(html_path).replace("\\", "/")
    profile = tempfile.mkdtemp(prefix="edgepdf_")      # 켜져 있는 Edge와 섞이지 않게 따로 실행
    try:
        subprocess.run([edge, "--headless=new", "--disable-gpu", "--no-pdf-header-footer",
                        f"--user-data-dir={profile}", "--no-first-run",
                        "--run-all-compositor-stages-before-draw", "--virtual-time-budget=10000",
                        f"--print-to-pdf={os.path.abspath(pdf_path)}", url],
                       timeout=180, stdout=subprocess.DEVNULL, stderr=subprocess.DEVNULL,
                       creationflags=getattr(subprocess, "CREATE_NO_WINDOW", 0))
        # Edge가 PDF를 다 쓰기 전에 먼저 끝났다고 알리는 경우가 있어, 파일이 완성될 때까지 기다림
        last, end = -1, time.time() + 60
        while time.time() < end:
            size = os.path.getsize(pdf_path) if os.path.exists(pdf_path) else 0
            if size and size == last:
                with open(pdf_path, "rb") as f:
                    f.seek(max(0, size - 1024))
                    if b"%%EOF" in f.read():
                        return True
            last = size
            time.sleep(0.4)
        return False
    except Exception:
        return False
    finally:
        shutil.rmtree(profile, ignore_errors=True)


def _img(src, cls="", style=""):
    if not src:
        return f'<div class="{cls} noimg" style="{style}"></div>'
    return f'<img class="{cls}" style="{style}" src="{E(src)}">'


def _price(r, show):
    if not show or r.get("판매가") in (None, ""):
        return ""
    try:
        return f"{int(r['판매가']):,}<small>원</small>"
    except Exception:
        return E(r.get("판매가"))


def _lines(s):
    return [x.strip() for x in str(s or "").split("\n") if x.strip()]


def _clean(s, n=None):
    s = str(s or "").replace("**", "").strip()
    return s if n is None or len(s) <= n else s[:n].rstrip() + "…"


def _doc(title, css, body):
    return (f"<!DOCTYPE html><html lang='ko'><head><meta charset='utf-8'><title>{E(title)}</title>{FONT}"
            f"<style>{BASE_CSS}{css}</style></head><body>{body}</body></html>")


def _foot(title, page, total, dark=False):
    c = "color:rgba(255,255,255,.6)" if dark else ""
    return f"<div class='foot' style='{c}'><span><span class='dot'></span>{E(title)}</span><span>{page} / {total}</span></div>"


# ================================================================== 리플렛
def leaflet_html(products, title, show_price):
    date = datetime.now().strftime("%Y. %m. %d")
    css = """
    .hero { height: 74mm; background: linear-gradient(125deg, #1B64DA 0%, #3182F6 55%, #5BA4FF 100%); color: #fff;
      position: relative; overflow: hidden; padding: 16mm 14mm 0; }
    .hero .k { font-size: 8.5pt; font-weight: 800; letter-spacing: .18em; opacity: .8; }
    .hero h1 { font-size: 32pt; font-weight: 800; line-height: 1.15; margin-top: 4mm; word-break: keep-all; max-width: 130mm; }
    .hero .s { font-size: 10pt; font-weight: 600; opacity: .85; margin-top: 4mm; }
    .hero .cnt { position: absolute; right: 14mm; top: 16mm; text-align: right; }
    .hero .cnt b { display: block; font-size: 38pt; font-weight: 800; line-height: 1; }
    .hero .cnt span { font-size: 9pt; font-weight: 700; opacity: .8; }
    .strip { height: 20mm; background: #F2F4F6; display: flex; align-items: center; padding: 0 14mm; gap: 3mm; }
    .strip h2 { font-size: 13pt; font-weight: 800; }
    .strip span { font-size: 9pt; color: #8B95A1; font-weight: 600; }
    .grid { display: grid; grid-template-columns: 1fr 1fr; gap: 4.5mm; padding: 7mm 14mm 0; }
    .card { border-radius: 5mm; background: #fff; box-shadow: 0 .6mm 3mm rgba(0,30,80,.10); border: .25mm solid #EEF0F3;
      display: flex; overflow: hidden; height: 61mm; }
    .card .ib { width: 40mm; flex: none; display: flex; align-items: center; justify-content: center; position: relative; }
    .card .ib img { width: 33mm; height: 33mm; object-fit: contain; border-radius: 3mm; background: #fff; padding: 1.5mm;
      box-shadow: 0 .6mm 2.5mm rgba(0,0,0,.08); }
    .card .ib .noimg { width: 33mm; height: 33mm; border-radius: 3mm; background: rgba(255,255,255,.7); }
    .card .ib .no { position: absolute; left: 3mm; top: 3mm; font-size: 8pt; font-weight: 800; opacity: .55; }
    .card .tx { flex: 1; min-width: 0; padding: 4.5mm 4.5mm 4mm; display: flex; flex-direction: column; }
    .card .br { font-size: 7.5pt; color: #8B95A1; font-weight: 700; margin-top: 2mm; }
    .card .nm { font-size: 12pt; font-weight: 800; line-height: 1.25; margin-top: .6mm; word-break: keep-all;
      display: -webkit-box; -webkit-line-clamp: 2; -webkit-box-orient: vertical; overflow: hidden; }
    .card .pk { font-size: 8pt; color: #6B7684; margin: 1mm 0 2.2mm; }
    .card .ings { flex: 1; overflow: hidden; }
    .card .pr { display: flex; justify-content: flex-end; }
    .card .pr span { font-size: 13pt; font-weight: 800; }
    .card .pr small { font-size: 8.5pt; font-weight: 700; margin-left: .4mm; }
    """
    first, rest = products[:6], products[6:]
    chunks = [first] + [rest[i:i + 8] for i in range(0, len(rest), 8)]
    total = len(chunks)
    pages, n = [], 0
    for pi, chunk in enumerate(chunks):
        cards = []
        for p in chunk:
            n += 1
            r = p["row"]
            c, light, mid = acc(r.get("상품구분"))
            ings = _lines(r.get("주요 성분"))[:3]
            cards.append(f"""<div class="card"><div class="ib" style="background:linear-gradient(160deg,{light},{mid}55)">
                <span class="no" style="color:{c}">{n:02d}</span>{_img(p.get('img'))}</div>
              <div class="tx"><div><span class="seg" style="background:{c}">{E(r.get('상품구분'))}</span></div>
                <div class="br">{E(r.get('브랜드'))}</div><div class="nm">{E(r.get('제품명'))}</div>
                <div class="pk">{E(r.get('구성'))}</div>
                <div class="ings">{''.join(f'<span class="pill" style="background:{light};color:{c}">{E(i)}</span>' for i in ings)}</div>
                <div class="pr"><span style="color:{c}">{_price(r, show_price)}</span></div></div></div>""")
        if pi == 0:
            head = f"""<div class="hero"><div class="blob" style="width:90mm;height:90mm;right:-22mm;top:-30mm;background:rgba(255,255,255,.10)"></div>
              <div class="blob" style="width:46mm;height:46mm;right:48mm;bottom:-26mm;background:rgba(255,255,255,.08)"></div>
              <div class="k">RECOMMENDED PRODUCTS</div><h1>{E(title)}</h1><div class="s">{date}</div>
              <div class="cnt"><b>{len(products)}</b><span>PRODUCTS</span></div></div>"""
        else:
            head = f"<div class='strip'><h2>{E(title)}</h2><span>계속</span></div>"
        pages.append(f"<section class='page'>{head}<div class='grid'>{''.join(cards)}</div>{_foot(title, pi + 1, total)}</section>")
    return _doc(title, css, "".join(pages))


# ================================================================== 브로셔
def _ing_block(ings, color, light):
    if not ings:
        return "<p class='muted'>등록된 성분 정보가 없습니다.</p>"
    has_pct = any(isinstance(x.get("기준치 대비(%)"), (int, float)) for x in ings)
    out = []
    for x in ings[:9]:
        amt = f"{E(x.get('함량'))}{E(x.get('단위') or '')}" if x.get("함량") not in (None, "") else ""
        pct = x.get("기준치 대비(%)")
        if has_pct and isinstance(pct, (int, float)):
            w = max(4, min(100, pct))
            bar = (f"<div class='bar'><i style='width:{w}%;background:{color}'></i></div>"
                   f"<span class='pc' style='color:{color}'>{pct:g}%</span>")
        elif has_pct:
            bar = "<div class='bar'></div><span class='pc'>-</span>"
        else:
            bar = ""
        fn = E(_clean(x.get("기능성"), 60))
        out.append(f"<div class='ing'><div class='in'><b>{E(x.get('성분명'))}</b><span>{amt}</span></div>{bar}"
                   f"{f'<div class=fn>{fn}</div>' if fn else ''}</div>")
    note = "<div class='note'>막대: 1일 영양성분 기준치 대비 함량(%)</div>" if has_pct else ""
    return f"<div class='ings {'g2' if not has_pct else ''}'>{''.join(out)}</div>{note}"


def brochure_html(products, title, show_price):
    date = datetime.now().strftime("%Y. %m. %d")
    css = """
    .cover { background: linear-gradient(150deg, #0F4CB8 0%, #3182F6 60%, #6DB0FF 100%); color: #fff; padding: 24mm 18mm; }
    .cover .k { font-size: 9pt; font-weight: 800; letter-spacing: .2em; opacity: .8; }
    .cover h1 { font-size: 44pt; font-weight: 800; line-height: 1.12; margin: 7mm 0 5mm; word-break: keep-all; max-width: 150mm; }
    .cover .d { font-size: 11pt; font-weight: 600; opacity: .85; }
    .cover .col { position: absolute; left: 18mm; right: 18mm; bottom: 30mm; height: 120mm; }
    .cover .tile { position: absolute; background: #fff; border-radius: 6mm; box-shadow: 0 2mm 8mm rgba(0,20,70,.25);
      display: flex; align-items: center; justify-content: center; padding: 4mm; }
    .cover .tile img { max-width: 100%; max-height: 100%; object-fit: contain; }
    .cover .bt { position: absolute; left: 18mm; bottom: 16mm; font-size: 9pt; font-weight: 700; opacity: .75; }
    .top { height: 122mm; position: relative; overflow: hidden; padding: 16mm 14mm 0; display: flex; gap: 8mm; }
    .top .num { position: absolute; right: 10mm; bottom: -14mm; font-size: 120pt; font-weight: 900; opacity: .07; line-height: 1; }
    .top .lt { flex: 1; min-width: 0; padding-top: 4mm; position: relative; z-index: 1; }
    .top .br { font-size: 10pt; font-weight: 700; color: #4E5968; margin-top: 5mm; }
    .top h2 { font-size: 27pt; font-weight: 800; line-height: 1.18; margin: 1.5mm 0 2mm; word-break: keep-all; }
    .top .en { font-size: 10pt; color: #6B7684; font-weight: 500; }
    .top .meta { margin-top: 6mm; }
    .top .meta span { display: inline-block; font-size: 8.5pt; font-weight: 700; background: rgba(255,255,255,.85);
      color: #333D4B; border-radius: 2mm; padding: 1.6mm 3mm; margin: 0 1.5mm 1.5mm 0; }
    .top .pr { margin-top: 6mm; font-size: 24pt; font-weight: 800; }
    .top .pr small { font-size: 12pt; margin-left: .6mm; }
    .top .pic { width: 84mm; height: 84mm; flex: none; background: #fff; border-radius: 8mm; padding: 5mm; position: relative; z-index: 1;
      box-shadow: 0 2mm 9mm rgba(0,30,80,.14); display: flex; align-items: center; justify-content: center; margin-top: 4mm; }
    .top .pic img { max-width: 100%; max-height: 100%; object-fit: contain; }
    .body { padding: 8mm 14mm 0; }
    .h3 { display: flex; align-items: center; gap: 2.4mm; font-size: 11.5pt; font-weight: 800; margin-bottom: 3mm; }
    .h3 .ic { width: 7mm; height: 7mm; border-radius: 2mm; display: flex; align-items: center; justify-content: center; }
    .ings { display: grid; grid-template-columns: 1fr; gap: 2.2mm; }
    .ings.g2 { grid-template-columns: 1fr 1fr; gap: 2.2mm 6mm; }
    .ing { display: grid; grid-template-columns: 52mm 1fr 14mm; align-items: center; gap: 0 3mm; }
    .ings.g2 .ing { grid-template-columns: 1fr; background: #F9FAFB; border-radius: 2.5mm; padding: 2.4mm 3.2mm; }
    .ing .in { display: flex; justify-content: space-between; gap: 2mm; font-size: 9.5pt; }
    .ing .in b { font-weight: 700; } .ing .in span { color: #4E5968; font-weight: 600; white-space: nowrap; }
    .ing .bar { height: 2.4mm; background: #F2F4F6; border-radius: 2mm; overflow: hidden; }
    .ing .bar i { display: block; height: 100%; border-radius: 2mm; }
    .ing .pc { font-size: 8.5pt; font-weight: 800; text-align: right; color: #8B95A1; }
    .ing .fn { grid-column: 1 / -1; font-size: 7.8pt; color: #8B95A1; margin-top: .4mm; }
    .note { font-size: 7pt; color: #B0B8C1; margin-top: 2mm; text-align: right; }
    .cards { display: grid; grid-template-columns: repeat(3, 1fr); gap: 3.5mm; margin-top: 7mm; }
    .ic-card { border-radius: 4mm; padding: 4mm; min-height: 30mm; }
    .ic-card .t { display: flex; align-items: center; gap: 2mm; font-size: 9pt; font-weight: 800; margin-bottom: 2mm; }
    .ic-card .t i { width: 6mm; height: 6mm; border-radius: 50%; display: flex; align-items: center; justify-content: center; }
    .ic-card p { font-size: 8.3pt; line-height: 1.55; color: #4E5968; }
    .two { display: grid; grid-template-columns: 1.15fr 1fr; gap: 7mm; margin-top: 7mm; }
    .two ul { list-style: none; } .two li { font-size: 8.3pt; line-height: 1.55; color: #4E5968; padding-left: 3.5mm; position: relative; margin-bottom: 1mm; }
    .two li::before { content: ""; position: absolute; left: 0; top: 2mm; width: 1.4mm; height: 1.4mm; border-radius: 50%; background: #C5CCD4; }
    .two p { font-size: 8.3pt; line-height: 1.6; color: #4E5968; }
    .info { position: absolute; left: 14mm; right: 14mm; bottom: 17mm; display: flex; gap: 0; border-top: .3mm solid #E5E8EB; padding-top: 3.5mm; }
    .info div { flex: 1; font-size: 7.5pt; color: #4E5968; line-height: 1.5; padding-right: 3mm; }
    .info b { display: block; font-size: 7pt; color: #8B95A1; font-weight: 700; margin-bottom: .4mm; }
    .muted { color: #8B95A1; font-size: 9pt; }
    .back { background: #191F28; color: #fff; display: flex; flex-direction: column; justify-content: center; align-items: center; text-align: center; }
    .back h2 { font-size: 22pt; font-weight: 800; margin-top: 6mm; }
    .back p { font-size: 10pt; color: #8B95A1; margin-top: 3mm; }
    .back .lg { width: 18mm; height: 18mm; border-radius: 5mm; background: #3182F6; display: flex; align-items: center; justify-content: center; }
    """
    total = len(products) + 2
    # 표지 콜라주
    spots = [(0, 18, 62, 62, -6), (54, 0, 70, 70, 4), (112, 30, 60, 60, -3), (24, 66, 56, 56, 3), (86, 72, 52, 52, -5), (132, 0, 42, 42, 6)]
    tiles = ""
    for (x, y, w, h, rot), p in zip(spots, [p for p in products if p.get("img")][:6]):
        tiles += (f"<div class='tile' style='left:{x}mm;top:{y}mm;width:{w}mm;height:{h}mm;transform:rotate({rot}deg)'>"
                  f"<img src='{E(p['img'])}'></div>")
    pages = [f"""<section class="page cover">
        <div class="blob" style="width:150mm;height:150mm;right:-60mm;top:-50mm;background:rgba(255,255,255,.08)"></div>
        <div class="blob" style="width:70mm;height:70mm;left:-25mm;top:95mm;background:rgba(255,255,255,.06)"></div>
        <div class="k">PRODUCT BROCHURE</div><h1>{E(title)}</h1><div class="d">{date} · {len(products)}종의 제품 소개</div>
        <div class="col">{tiles}</div><div class="bt">{E(title)}</div></section>"""]

    for i, p in enumerate(products, 1):
        r = p["row"]
        c, light, mid = acc(r.get("상품구분"))
        meta = [x for x in (r.get("구성"), r.get("카테고리"), r.get("총 내용량") and f"총 {r.get('총 내용량')}") if x]
        cautions = [_clean(x.lstrip("·ㆍ- ")) for x in _lines(r.get("주의사항"))][:6]
        cards = []
        for ic, label, val in (("clock", "섭취 방법", r.get("섭취방법")), ("box", "보관 방법", _clean(r.get("보관방법"), 110)),
                               ("shield", "알레르기", r.get("알레르기") or "해당 정보 없음")):
            cards.append(f"<div class='ic-card' style='background:{light}'><div class='t'><i style='background:{c}'>{icon(ic, size='3.4mm')}</i>{label}</div>"
                         f"<p>{E(_clean(val) or '-').replace(chr(10), '<br>')}</p></div>")
        left = (f"<div class='h3'><span class='ic' style='background:{light}'>{icon('alert', c)}</span>주의 사항</div>"
                "<ul>" + "".join(f"<li>{E(x)}</li>" for x in cautions) + "</ul>") if cautions else ""
        right = (f"<div class='h3'><span class='ic' style='background:{light}'>{icon('leaf', c)}</span>원재료</div>"
                 f"<p>{E(_clean(r.get('원재료'), 360))}</p>") if r.get("원재료") else ""
        info = [(k, r.get(k)) for k in ("제조사", "유통사", "고객센터", "바코드") if r.get(k)]
        pages.append(f"""<section class="page">
          <div class="top" style="background:linear-gradient(165deg,{light} 0%,{light} 55%,#fff 100%)">
            <div class="blob" style="width:110mm;height:110mm;left:-40mm;top:-50mm;background:{mid}33"></div>
            <div class="num" style="color:{c}">{i:02d}</div>
            <div class="lt"><span class="seg" style="background:{c}">{E(r.get('상품구분'))}</span>
              <div class="br">{E(r.get('브랜드'))}</div><h2>{E(r.get('제품명'))}</h2><div class="en">{E(r.get('영문 제품명'))}</div>
              <div class="meta">{''.join(f'<span>{E(m)}</span>' for m in meta)}</div>
              <div class="pr" style="color:{c}">{_price(r, show_price)}</div></div>
            <div class="pic">{_img(p.get('img'))}</div>
          </div>
          <div class="body">
            <div class="h3"><span class="ic" style="background:{c}">{icon('pill')}</span>핵심 성분</div>
            {_ing_block(p.get('ings') or [], c, light)}
            <div class="cards">{''.join(cards)}</div>
            <div class="two"><div>{left}</div><div>{right}</div></div>
          </div>
          <div class="info">{''.join(f'<div><b>{E(k)}</b>{E(_clean(v, 60))}</div>' for k, v in info)}</div>
          {_foot(title, i + 1, total)}
        </section>""")
    pages.append(f"""<section class="page back"><div class="lg">{icon('star', size='9mm')}</div>
        <h2>{E(title)}</h2><p>{date} · 제품 {len(products)}종</p></section>""")
    return _doc(title, css, "".join(pages))


# ================================================================== 브로셔 (가로 펼침면)
def _segbar(pct, c, light, cells=5):
    on = 0 if not isinstance(pct, (int, float)) else max(1, min(cells, -(-int(min(pct, 100)) // (100 // cells))))
    return "".join(f"<i style='background:{c if k < on else light}'></i>" for k in range(cells))


def _ornament(c, size="7mm"):
    return (f"<span class='orn' style='width:{size};height:{size};background:{c}1A'>"
            f"{icon('star', c, '3.6mm', 2.2)}</span>")


def brochure_spread_html(products, title, show_price):
    date = datetime.now().strftime("%Y. %m. %d")
    css = """
    @page { size: A4 landscape; margin: 0; }
    .sp { width: 297mm; height: 210mm; position: relative; overflow: hidden; page-break-after: always; display: flex; }
    .sp:last-child { page-break-after: auto; }
    .half { width: 148.5mm; height: 210mm; position: relative; overflow: hidden; }
    .orn { display: inline-flex; align-items: center; justify-content: center; border-radius: 2.4mm; }
    .lab { display: flex; align-items: center; gap: 2.4mm; font-size: 10pt; font-weight: 800; letter-spacing: .06em; margin-bottom: 4mm; }
    /* 표지 */
    .back { background: linear-gradient(160deg, #1B64DA, #1452B8); color: #fff; }
    .frame { position: absolute; inset: 8mm; border: .35mm solid rgba(255,255,255,.35); border-radius: 6mm; }
    .back .in { position: absolute; inset: 8mm; display: flex; flex-direction: column; align-items: center; padding: 12mm 14mm; text-align: center; }
    .back .k { font-size: 9pt; font-weight: 800; letter-spacing: .2em; opacity: .85; }
    .back .toc { margin-top: 10mm; width: 100%; text-align: left; }
    .back .toc h4 { text-align: center; font-size: 10pt; font-weight: 800; letter-spacing: .14em; margin-bottom: 4mm; opacity: .9; }
    .back .toc div { display: flex; font-size: 9pt; padding: 1.5mm 0; border-bottom: .2mm solid rgba(255,255,255,.18); }
    .back .toc div b { width: 9mm; opacity: .7; font-weight: 800; } .back .toc div span { flex: 1; font-weight: 600; }
    .back .toc div em { font-style: normal; opacity: .7; font-weight: 700; }
    .back .box { position: absolute; left: 14mm; right: 14mm; bottom: 14mm; background: rgba(255,255,255,.14); border-radius: 4mm;
      display: flex; justify-content: space-around; padding: 4.5mm 2mm; }
    .back .box div { text-align: center; font-size: 8pt; font-weight: 600; line-height: 1.45; }
    .back .box .ci { width: 8mm; height: 8mm; border-radius: 50%; background: rgba(255,255,255,.9); margin: 0 auto 1.6mm;
      display: flex; align-items: center; justify-content: center; }
    .front { background: linear-gradient(170deg, #F4F9FF 0%, #E3EFFF 55%, #CFE3FF 100%); }
    .front .tag { position: absolute; top: 12mm; left: 0; right: 0; text-align: center; font-size: 9pt; font-weight: 700; color: #4E7DCC;
      display: flex; align-items: center; justify-content: center; gap: 2.4mm; }
    .front .col { position: absolute; left: 0; right: 0; top: 30mm; height: 96mm; }
    .front .tile { position: absolute; background: #fff; border-radius: 7mm; box-shadow: 0 3mm 10mm rgba(27,100,218,.18);
      display: flex; align-items: center; justify-content: center; padding: 5mm; }
    .front .tile img { max-width: 100%; max-height: 100%; object-fit: contain; }
    .front .ti { position: absolute; left: 0; right: 0; bottom: 22mm; text-align: center; }
    .front .ti h1 { font-size: 30pt; font-weight: 800; color: #191F28; line-height: 1.2; word-break: keep-all; padding: 0 12mm; }
    .front .ti p { font-size: 9.5pt; color: #6B7684; font-weight: 600; margin-top: 3mm; }
    .wave { position: absolute; border-radius: 50%; border: .4mm solid; }
    /* 제품 펼침면 */
    .L { padding: 16mm 0 0 16mm; }
    .L .br { font-size: 9.5pt; font-weight: 700; color: #6B7684; }
    .L h2 { font-size: 22pt; font-weight: 800; line-height: 1.22; margin: 1.2mm 0 1mm; max-width: 112mm; word-break: keep-all; }
    .L .en { font-size: 9pt; color: #8B95A1; font-weight: 500; }
    .L .pr { display: inline-block; margin-top: 3.5mm; font-size: 13pt; font-weight: 800; color: #fff; padding: 1.6mm 4mm; border-radius: 10mm; }
    .L .pr small { font-size: 8.5pt; margin-left: .3mm; }
    .L .story { margin-top: 6mm; width: 62mm; font-size: 9pt; line-height: 1.75; color: #4E5968; }
    .L .story p + p { margin-top: 2.5mm; }
    .R .ben { margin-top: 5.5mm; }
    .R .ben ul { list-style: none; display: grid; grid-template-columns: 1fr 1fr; gap: 2.2mm 6mm; }
    .R .ben li { display: flex; gap: 2mm; font-size: 8.4pt; line-height: 1.45; color: #4E5968; font-weight: 500; }
    .R .ben li i { flex: none; width: 4.4mm; height: 4.4mm; border-radius: 50%; display: flex; align-items: center; justify-content: center; margin-top: .2mm; }
    .R .inf { display: grid; grid-template-columns: 1fr 1fr; gap: 2mm; }
    .R .inf div { border-radius: 2.6mm; padding: 2.2mm 3mm; font-size: 8.2pt; color: #333D4B; font-weight: 600; line-height: 1.35; }
    .R .inf b { display: block; font-size: 7pt; font-weight: 800; margin-bottom: .4mm; }
    .pic { position: absolute; left: 82mm; top: 66mm; width: 88mm; height: 88mm; background: #fff; border-radius: 9mm; z-index: 3;
      box-shadow: 0 3mm 12mm rgba(0,40,100,.16); display: flex; align-items: center; justify-content: center; padding: 6mm; }
    .pic img { max-width: 100%; max-height: 100%; object-fit: contain; }
    .L .badges { position: absolute; left: 14mm; bottom: 14mm; display: flex; gap: 3mm; }
    .L .bd { width: 22mm; height: 22mm; border-radius: 50%; display: flex; flex-direction: column; align-items: center; justify-content: center;
      text-align: center; font-size: 7.2pt; font-weight: 700; line-height: 1.3; padding: 2mm; }
    .L .bd b { font-size: 7pt; font-weight: 800; border-bottom: .3mm solid; margin-bottom: 1mm; padding-bottom: .2mm; }
    .R { padding: 16mm 14mm 0 28mm; background: #fff; }
    .R .bars { display: grid; grid-template-columns: minmax(0, 1fr) minmax(0, 1fr); gap: 3mm 7mm; }
    .R .bar { display: flex; align-items: center; justify-content: space-between; gap: 2mm; }
    .R .bar .nm { font-size: 8.2pt; font-weight: 700; color: #333D4B; flex: 1; min-width: 0; white-space: nowrap; overflow: hidden; text-overflow: ellipsis; }
    .R .bar .nm span { color: #8B95A1; font-weight: 600; margin-left: 1mm; }
    .R .bar .cells { display: flex; gap: .6mm; flex: none; }
    .R .bar .cells i { width: 2.8mm; height: 3.2mm; border-radius: .9mm; }
    .R .chips span { display: inline-block; font-size: 8.4pt; font-weight: 700; border-radius: 10mm; padding: 1.4mm 3mm; margin: 0 1.5mm 1.8mm 0; }
    .R .note { font-size: 6.8pt; color: #B0B8C1; margin-top: 2.4mm; }
    .R .how { position: absolute; left: 28mm; right: 14mm; top: 101mm; }
    .R .band { position: absolute; left: 0; right: 0; bottom: 0; height: 74mm; }
    .R .circles { position: absolute; left: 22mm; right: 8mm; top: 113mm; display: flex; justify-content: space-around; z-index: 2; }
    .R .ci { width: 32mm; text-align: center; }
    .R .ci .o { width: 30mm; height: 30mm; border-radius: 50%; background: #fff; margin: 0 auto; display: flex; flex-direction: column;
      align-items: center; justify-content: center; box-shadow: 0 2mm 6mm rgba(0,30,80,.15); border: 1.6mm solid; }
    .R .ci .o .v { font-size: 8.4pt; font-weight: 800; color: #191F28; margin-top: 1.4mm; line-height: 1.3; padding: 0 2mm; }
    .R .ci .t { font-size: 8pt; color: #fff; font-weight: 700; margin-top: 2.6mm; opacity: .95; }
    .R .tip { position: absolute; left: 28mm; right: 14mm; bottom: 16mm; display: flex; align-items: center; gap: 3mm; color: #fff;
      font-size: 8.2pt; line-height: 1.5; font-weight: 500; }
    .R .tip b { flex: none; background: rgba(255,255,255,.22); border-radius: 10mm; padding: 1mm 3mm; font-size: 7.6pt; font-weight: 800; }
    .R .meta { position: absolute; left: 28mm; right: 14mm; bottom: 7mm; font-size: 6.8pt; color: rgba(255,255,255,.7); display: flex; gap: 5mm; }
    .pn { position: absolute; bottom: 7mm; left: 16mm; font-size: 7.5pt; color: #8B95A1; font-weight: 700; z-index: 4; }
    """
    spreads = []
    total = len(products) + 1
    # ---- 표지 펼침면 (왼쪽: 뒷면, 오른쪽: 앞면)
    toc = "".join(f"<div><b>{i:02d}</b><span>{E(_clean(p['row'].get('제품명'), 26))}</span><em>p.{i + 1}</em></div>"
                  for i, p in enumerate(products[:14], 1))
    if len(products) > 14:
        toc += f"<div><b>··</b><span>외 {len(products) - 14}종</span><em></em></div>"
    groups = {}
    for p in products:
        groups.setdefault(p["row"].get("상품구분") or "미지정", 0)
        groups[p["row"].get("상품구분") or "미지정"] += 1
    box = "".join(f"<div><div class='ci'>{icon('pill', acc(g)[0], '4.4mm')}</div>{E(g)}<br><b>{n}종</b></div>"
                  for g, n in list(groups.items())[:4])
    imgs = [p for p in products if p.get("img")][:3]
    spots = {1: [(34, 4, 80, 80, 0)], 2: [(18, 10, 66, 66, -5), (64, 2, 70, 70, 4)],
             3: [(10, 16, 58, 58, -6), (45, 0, 64, 64, 0), (86, 18, 54, 54, 6)]}.get(len(imgs), [])
    tiles = "".join(f"<div class='tile' style='left:{x}mm;top:{y}mm;width:{w}mm;height:{h}mm;transform:rotate({r}deg)'><img src='{E(p['img'])}'></div>"
                    for (x, y, w, h, r), p in zip(spots, imgs))
    spreads.append(f"""<section class="sp">
      <div class="half back"><div class="frame"></div><div class="in">
        <div class="k">PRODUCT BROCHURE</div><div style="margin-top:8mm">{_ornament('#FFFFFF', '9mm')}</div>
        <div class="toc"><h4>CONTENTS</h4>{toc}</div></div>
        <div class="box">{box}</div></div>
      <div class="half front">
        <div class="wave" style="width:150mm;height:150mm;left:-20mm;bottom:-100mm;border-color:#3182F622"></div>
        <div class="wave" style="width:190mm;height:190mm;left:-40mm;bottom:-130mm;border-color:#3182F618"></div>
        <div class="tag">{icon('star', '#3182F6', '3.2mm')} {E(date)} · 제품 {len(products)}종 {icon('star', '#3182F6', '3.2mm')}</div>
        <div class="col">{tiles}</div>
        <div class="ti"><h1>{E(title)}</h1><p>PRODUCT BROCHURE</p></div></div>
    </section>""")

    # ---- 제품 펼침면
    for i, p in enumerate(products, 1):
        r = p["row"]
        c, light, mid = acc(r.get("상품구분"))
        ings = p.get("ings") or []
        funcs = []
        for f in _lines(r.get("기능성")):
            t = f.split("] ", 1)[-1]
            for s in t.split(" / "):
                s = s.strip()
                if s and s not in funcs:
                    funcs.append(s)
        story = []
        if r.get("상품 설명"):
            story.append(_clean(r.get("상품 설명"), 160))
        else:
            names = [x.get("성분명") for x in ings[:3] if x.get("성분명")]
            if names:
                story.append(f"{_clean(r.get('브랜드'))}의 {_clean(r.get('제품명'))}은(는) "
                             f"{', '.join(names)}{' 등' if len(ings) > 3 else ''}을(를) 담은 {r.get('상품구분') or '제품'}입니다.")
        # 원재료 문구에는 부형제와 숨김 성분이 섞여 있어 문서에 넣지 않음
        if not story:
            story.append(f"{_clean(r.get('브랜드'))}의 {_clean(r.get('제품명'))}입니다.")
        import re as _re
        take = [t.strip() for t in _re.split(r",\s*(?![^()]*\))", str(r.get("섭취방법") or "")) if t.strip()]
        badges = [("01", r.get("구성")), ("02", f"핵심 성분<br>{len(ings)}종" if ings else E(r.get("카테고리") or "")),
                  ("03", E(take[0]) if take else E(r.get("총 내용량") or ""))]
        badges_html = "".join(f"<div class='bd' style='background:{light};color:{c}'><b>{n}</b>{v if n != '01' else E(v)}</div>"
                              for n, v in badges if v)
        # 성분
        has_pct = any(isinstance(x.get("기준치 대비(%)"), (int, float)) for x in ings)
        hid = [x for x in ings if x.get("구분") == "세부정보"]
        if hid:      # 세부정보를 켠 경우: 세부정보는 칩, 나머지는 막대 (자리가 모자라면 '외 N종')
            chip = lambda t: f"<span style='background:{light};color:{c}'>{E(t)}</span>"
            rest = [x for x in ings if x.get("구분") != "세부정보"]
            bars = [x for x in rest if isinstance(x.get("기준치 대비(%)"), (int, float))][:4]
            txt = [_clean(f"{x.get('성분명')} {x['함량'] if x.get('함량') is not None else ''}{x.get('단위') or ''}".strip(), 30)
                   for x in hid + [x for x in rest if x not in bars]]
            more = len(txt) - 8
            if len(txt) > 3:
                funcs = funcs[:4]      # 아래 HOW TO TAKE 와 겹치지 않게
            ing_html = "<div class='chips'>" + "".join(chip(t) for t in txt[:8]) + (chip(f"외 {more}종") if more > 0 else "") + "</div>"
            if bars:
                ing_html += "<div class='bars'>" + "".join(
                    f"<div class='bar'><div class='nm'>{E(x.get('성분명'))}<span>{E(x.get('함량'))}{E(x.get('단위') or '')}</span></div>"
                    f"<div class='cells'>{_segbar(x.get('기준치 대비(%)'), c, light)}</div></div>" for x in bars) + \
                    "</div><div class='note'>칸 하나 = 1일 영양성분 기준치의 20% (5칸 = 100% 이상)</div>"
        elif ings and has_pct:
            ing_html = "<div class='bars'>" + "".join(
                f"<div class='bar'><div class='nm'>{E(x.get('성분명'))}<span>{E(x.get('함량'))}{E(x.get('단위') or '')}</span></div>"
                f"<div class='cells'>{_segbar(x.get('기준치 대비(%)'), c, light)}</div></div>" for x in ings[:10]) + \
                "</div><div class='note'>칸 하나 = 1일 영양성분 기준치의 20% (5칸 = 100% 이상)</div>"
        elif ings:
            ing_html = "<div class='chips'>" + "".join(
                f"<span style='background:{light};color:{c}'>{E(x.get('성분명'))} {E(x.get('함량') or '')}{E(x.get('단위') or '')}</span>" for x in ings[:12]) + "</div>"
        else:
            ing_html = f"<div class='chips'><span style='background:{light};color:{c}'>{E(r.get('카테고리') or '성분 정보 없음')}</span></div>"
        timing = next((t for t in take if "식" in t or "취침" in t or "공복" in t), take[-1] if len(take) > 2 else "")
        once = next((t for t in take if t.startswith("1회")), "")
        perday = next((t for t in take if t.startswith("1일")), "")
        st_all = str(r.get("보관방법") or "")
        store = ("냉장 보관" if "냉장" in st_all else "냉동 보관" if "냉동" in st_all
                 else "서늘한 곳 보관" if any(k in st_all for k in ("서늘", "직사광선", "고온다습", "건냉")) else
                 (_clean((_lines(st_all) or ["-"])[0].lstrip("·ㆍ- "), 12)))
        if timing:
            circ = [("clock", "섭취 시점", timing), ("pill", "섭취량", " · ".join(x for x in (perday, once) if x) or "-"),
                    ("box", "보관", store)]
        else:
            circ = [("clock", "하루 섭취", perday or "-"), ("pill", "1회 섭취량", once or "-"), ("box", "보관", store)]
        circles = "".join(f"<div class='ci'><div class='o' style='border-color:{light}'>{icon(ic, c, '6mm')}<div class='v'>{E(v)}</div></div>"
                          f"<div class='t'>{t}</div></div>" for ic, t, v in circ)
        tip = _clean(((_lines(r.get("주의사항")) or [""])[0]).lstrip("·ㆍ- "), 90) or (f"알레르기 정보: {r.get('알레르기')}" if r.get("알레르기") else "")
        meta = [f"{k} {_clean(r.get(k), 26)}" for k in ("제조사", "고객센터", "바코드") if r.get(k)]
        price = f"<div class='pr' style='background:{c}'>{_price(r, show_price)}</div>" if show_price and r.get("판매가") else ""
        chk = icon("shield", "#fff", "2.8mm", 2.6).replace(ICON["shield"], '<path d="m5 12.5 4.5 4.5L19 7.5"/>')
        benefits = (f"<div class='ben'><div class='lab' style='color:{c}'>{_ornament(c)} BENEFITS</div><ul>"
                    + "".join(f"<li><i style='background:{c}'>{chk}</i>{E(_clean(f, 40))}</li>" for f in funcs[:6])
                    + "</ul></div>") if funcs else ""
        if not funcs:
            infos = [(k, r.get(k)) for k in ("구성", "총 내용량", "식품유형", "알레르기", "제조사", "해외 판매가($)") if r.get(k)][:4]
            if infos:
                benefits = (f"<div class='ben'><div class='lab' style='color:{c}'>{_ornament(c)} PRODUCT INFO</div><div class='inf'>"
                            + "".join(f"<div style='background:{light}'><b style='color:{c}'>{E(k)}</b>{E(_clean(v, 34))}</div>" for k, v in infos)
                            + "</div></div>")
        spreads.append(f"""<section class="sp">
          <div class="half L" style="background:linear-gradient(165deg,{light} 0%,#fff 75%)">
            <div class="wave" style="width:140mm;height:140mm;left:40mm;top:70mm;border-color:{c}1F"></div>
            <div class="wave" style="width:180mm;height:180mm;left:20mm;top:50mm;border-color:{c}14"></div>
            <div class="lab" style="color:{c}">{_ornament(c)} PRODUCT STORY</div>
            <div class="br">{E(r.get('브랜드'))} · {E(r.get('상품구분'))}</div><h2>{E(r.get('제품명'))}</h2><div class="en">{E(r.get('영문 제품명'))}</div>
            {price}
            <div class="story">{''.join(f'<p>{E(s)}</p>' for s in story[:2])}</div>
            <div class="badges">{badges_html}</div>
          </div>
          <div class="pic">{_img(p.get('img'))}</div>
          <div class="half R">
            <div class="lab" style="color:{c}">{_ornament(c)} KEY INGREDIENTS</div>
            {ing_html}
            {benefits}
            <div class="how"><div class="lab" style="color:{c}">{_ornament(c)} HOW TO TAKE</div></div>
            <div class="band" style="background:linear-gradient(120deg,{c},{mid})"></div>
            <div class="circles">{circles}</div>
            {f"<div class='tip'><b>Tip.</b>{E(tip)}</div>" if tip else ""}
            <div class="meta">{''.join(f'<span>{E(m)}</span>' for m in meta)}</div>
          </div>
          <div class="pn">{i + 1} / {total}</div>
        </section>""")
    return _doc(title, css, "".join(spreads))


# ================================================================== 카탈로그
def catalog_html(products, title, show_price):
    date = datetime.now().strftime("%Y. %m. %d")
    css = """
    .cover { background: #191F28; color: #fff; padding: 24mm 18mm; }
    .cover .k { font-size: 9pt; font-weight: 800; letter-spacing: .2em; color: #3182F6; }
    .cover h1 { font-size: 44pt; font-weight: 800; line-height: 1.12; margin: 7mm 0 5mm; word-break: keep-all; max-width: 150mm; }
    .cover .d { font-size: 11pt; color: #B0B8C1; font-weight: 600; }
    .cover .mos { position: absolute; left: 18mm; right: 18mm; bottom: 34mm; display: grid; grid-template-columns: repeat(5, 1fr); gap: 3mm; }
    .cover .mos div { aspect-ratio: 1; background: #fff; border-radius: 3.5mm; display: flex; align-items: center; justify-content: center; padding: 2.5mm; }
    .cover .mos img { max-width: 100%; max-height: 100%; object-fit: contain; }
    .cover .segs { margin-top: 12mm; display: flex; flex-wrap: wrap; gap: 2mm; }
    .cover .segs span { font-size: 9pt; font-weight: 700; padding: 1.6mm 3.4mm; border-radius: 10mm; background: rgba(255,255,255,.08); }
    .cover .segs i { display: inline-block; width: 2mm; height: 2mm; border-radius: 50%; margin-right: 1.6mm; vertical-align: middle; }
    .idx { padding: 18mm 14mm 0; }
    .idx h2 { font-size: 22pt; font-weight: 800; margin-bottom: 2mm; }
    .idx .sub { font-size: 9pt; color: #8B95A1; margin-bottom: 7mm; }
    .idx .g { margin-top: 5mm; font-size: 10pt; font-weight: 800; display: flex; align-items: center; gap: 2mm; padding-bottom: 1.6mm; }
    .idx .g i { width: 2.4mm; height: 2.4mm; border-radius: 50%; }
    .idx .it { display: flex; align-items: baseline; font-size: 9pt; padding: 1.3mm 0; border-bottom: .2mm solid #F2F4F6; }
    .idx .it .n { flex: 1; font-weight: 600; } .idx .it .b { color: #8B95A1; width: 34mm; }
    .idx .it .p { width: 24mm; text-align: right; font-weight: 700; } .idx .it .pg { width: 12mm; text-align: right; color: #8B95A1; font-weight: 700; }
    .band { height: 30mm; padding: 0 14mm; display: flex; align-items: center; justify-content: space-between; color: #fff; position: relative; overflow: hidden; }
    .band h2 { font-size: 20pt; font-weight: 800; position: relative; }
    .band span { font-size: 10pt; font-weight: 700; opacity: .85; position: relative; }
    .grid { display: grid; grid-template-columns: 1fr 1fr; gap: 5mm; padding: 7mm 14mm 0; }
    .card { border: .25mm solid #E5E8EB; border-radius: 4.5mm; overflow: hidden; height: 76mm; display: flex; flex-direction: column; }
    .card .ib { height: 34mm; display: flex; align-items: center; justify-content: center; position: relative; }
    .card .ib img { height: 28mm; max-width: 60mm; object-fit: contain; border-radius: 2mm; }
    .card .ib .noimg { height: 28mm; width: 28mm; border-radius: 2mm; background: rgba(255,255,255,.6); }
    .card .ib .tag { position: absolute; right: 3mm; top: 3mm; font-size: 11pt; font-weight: 800; background: #fff; border-radius: 2.5mm;
      padding: 1.2mm 2.6mm; box-shadow: 0 .5mm 2mm rgba(0,0,0,.08); }
    .card .ib .tag small { font-size: 7.5pt; margin-left: .3mm; }
    .card .tx { padding: 3.2mm 4mm 3mm; flex: 1; display: flex; flex-direction: column; min-height: 0; }
    .card .br { font-size: 7.5pt; color: #8B95A1; font-weight: 700; }
    .card .nm { font-size: 11pt; font-weight: 800; line-height: 1.25; margin: .6mm 0 1.6mm; white-space: nowrap; overflow: hidden; text-overflow: ellipsis; }
    .card table { width: 100%; border-collapse: collapse; font-size: 7.6pt; margin-bottom: 1.8mm; }
    .card td { padding: .5mm 0; color: #4E5968; } .card td:first-child { color: #8B95A1; width: 13mm; font-weight: 600; }
    .card .ings { overflow: hidden; flex: 1; }
    .card .pill { font-size: 7.3pt; padding: .8mm 2.2mm; }
    """
    groups = {}
    for p in products:
        groups.setdefault(p["row"].get("상품구분") or "미지정", []).append(p)

    # 페이지 계산: 1 표지, 2~ 목차, 이후 구분별 (첫 페이지 4개 + 띠, 다음부터 6개)
    idx_rows = len(products) + len(groups) * 2
    idx_pages = max(1, -(-idx_rows // 34))
    page_no = 1 + idx_pages
    plan = []
    for g, items in groups.items():
        chunks = [items[:4]] + [items[i:i + 6] for i in range(4, len(items), 6)]
        for ci, ch in enumerate(chunks):
            page_no += 1
            plan.append((g, ci, ch, page_no, len(items)))
    total = page_no
    pg_of = {}
    for g, ci, ch, pn, _ in plan:
        for p in ch:
            pg_of[id(p)] = pn

    mos = "".join(f"<div><img src='{E(p['img'])}'></div>" for p in [p for p in products if p.get("img")][:10])
    segs = "".join(f"<span><i style='background:{acc(g)[0]}'></i>{E(g)} {len(v)}</span>" for g, v in groups.items())
    pages = [f"""<section class="page cover">
        <div class="blob" style="width:120mm;height:120mm;right:-40mm;top:-40mm;background:#3182F622"></div>
        <div class="k">PRODUCT CATALOG</div><h1>{E(title)}</h1><div class="d">{date} · 제품 {len(products)}종</div>
        <div class="segs">{segs}</div><div class="mos">{mos}</div>{_foot(title, 1, total, dark=True)}</section>"""]

    # 목차
    lines = []
    for g, items in groups.items():
        lines.append(f"<div class='g'><i style='background:{acc(g)[0]}'></i>{E(g)}</div>")
        for p in items:
            r = p["row"]
            pr = f"{int(r['판매가']):,}원" if show_price and isinstance(r.get("판매가"), (int, float)) else ""
            lines.append(f"<div class='it'><span class='n'>{E(r.get('제품명'))}</span><span class='b'>{E(_clean(r.get('브랜드'), 14))}</span>"
                         f"<span class='p'>{pr}</span><span class='pg'>{pg_of.get(id(p), '')}</span></div>")
    per = 34
    for k in range(idx_pages):
        chunk = lines[k * per:(k + 1) * per]
        head = f"<h2>목차</h2><div class='sub'>상품구분별 제품 목록 · 오른쪽 숫자는 페이지</div>" if k == 0 else ""
        pages.append(f"<section class='page'><div class='idx'>{head}{''.join(chunk)}</div>{_foot(title, 2 + k, total)}</section>")

    for g, ci, ch, pn, cnt in plan:
        c, light, mid = acc(g)
        cards = []
        for p in ch:
            r = p["row"]
            ings = _lines(r.get("주요 성분"))[:5]
            spec = [(k, r.get(k)) for k in ("구성", "총 내용량", "섭취방법", "바코드") if r.get(k)]
            tag = f"<div class='tag' style='color:{c}'>{_price(r, show_price)}</div>" if show_price and r.get("판매가") else ""
            cards.append(f"""<div class="card"><div class="ib" style="background:linear-gradient(160deg,{light},{mid}66)">{_img(p.get('img'))}{tag}</div>
              <div class="tx"><div class="br">{E(r.get('브랜드'))}</div><div class="nm">{E(r.get('제품명'))}</div>
              <table>{''.join(f'<tr><td>{E(k.replace("섭취방법", "섭취"))}</td><td>{E(_clean(v, 34))}</td></tr>' for k, v in spec)}</table>
              <div class="ings">{''.join(f'<span class="pill" style="background:{light};color:{c}">{E(i)}</span>' for i in ings)}</div></div></div>""")
        band = (f"<div class='band' style='background:linear-gradient(120deg,{c},{mid})'>"
                f"<div class='blob' style='width:60mm;height:60mm;right:-10mm;top:-25mm;background:rgba(255,255,255,.15)'></div>"
                f"<h2>{E(g)}</h2><span>{cnt}종</span></div>") if ci == 0 else \
               (f"<div class='band' style='height:16mm;background:{light};color:{c}'><h2 style='font-size:13pt'>{E(g)}</h2><span>계속</span></div>")
        pages.append(f"<section class='page'>{band}<div class='grid'>{''.join(cards)}</div>{_foot(title, pn, total)}</section>")
    return _doc(title, css, "".join(pages))


# ================================================================== 가로 펼침면 공통
SPREAD_CSS = """
@page { size: A4 landscape; margin: 0; }
.sp { width: 297mm; height: 210mm; position: relative; overflow: hidden; page-break-after: always; display: flex; background: #fff; }
.sp:last-child { page-break-after: auto; }
.half { width: 148.5mm; height: 210mm; position: relative; overflow: hidden; }
.orn { display: inline-flex; align-items: center; justify-content: center; border-radius: 2.4mm; }
.lab { display: flex; align-items: center; gap: 2.4mm; font-size: 9.5pt; font-weight: 800; letter-spacing: .08em; }
.wave { position: absolute; border-radius: 50%; border: .4mm solid; }
.frame { position: absolute; inset: 8mm; border: .35mm solid rgba(255,255,255,.3); border-radius: 6mm; }
.sfoot { position: absolute; left: 14mm; right: 14mm; bottom: 6.5mm; display: flex; justify-content: space-between;
  font-size: 7.3pt; color: #8B95A1; font-weight: 700; z-index: 5; }
.tile { position: absolute; background: #fff; border-radius: 6mm; box-shadow: 0 3mm 10mm rgba(0,40,110,.2);
  display: flex; align-items: center; justify-content: center; padding: 4mm; }
.tile img { max-width: 100%; max-height: 100%; object-fit: contain; }
/* 제품 카드 (세로형) */
.pc { border-radius: 5mm; background: #fff; border: .25mm solid #E9ECEF; box-shadow: 0 1mm 4mm rgba(0,30,80,.07);
  overflow: hidden; display: flex; flex-direction: column; }
.pc .ib { position: relative; display: flex; align-items: center; justify-content: center; flex: none; }
.pc .ib img { object-fit: contain; background: #fff; border-radius: 3mm; padding: 1.4mm; box-shadow: 0 .8mm 3mm rgba(0,0,0,.08); }
.pc .ib .noimg { border-radius: 3mm; background: rgba(255,255,255,.7); }
.pc .ib .no { position: absolute; left: 3mm; top: 2.6mm; font-size: 7.5pt; font-weight: 800; opacity: .6; }
.pc .ib .tag { position: absolute; right: 2.6mm; top: 2.6mm; background: #fff; border-radius: 10mm; padding: 1mm 2.6mm;
  font-size: 9.5pt; font-weight: 800; box-shadow: 0 .6mm 2mm rgba(0,0,0,.08); }
.pc .ib .tag small { font-size: 7pt; margin-left: .3mm; }
.pc .tx { padding: 3mm 3.6mm 3mm; flex: 1; min-height: 0; display: flex; flex-direction: column; }
.pc .br { font-size: 7.2pt; color: #8B95A1; font-weight: 700; margin-top: 1.4mm; }
.pc .nm { font-size: 10.5pt; font-weight: 800; line-height: 1.25; margin-top: .4mm; word-break: keep-all;
  display: -webkit-box; -webkit-line-clamp: 2; -webkit-box-orient: vertical; overflow: hidden; }
.pc .pk { font-size: 7.6pt; color: #6B7684; margin: .8mm 0 1.6mm; }
.pc .ings { overflow: hidden; flex: 1; }
.pc .pill { font-size: 7pt; padding: .8mm 2.2mm; margin: 0 1mm 1.1mm 0; }
.pc table { width: 100%; border-collapse: collapse; font-size: 7.2pt; margin-bottom: 1.6mm; }
.pc td { padding: .35mm 0; color: #4E5968; vertical-align: top; }
.pc td:first-child { color: #8B95A1; width: 11mm; font-weight: 600; }
"""


def _card(p, n, show_price, img_mm, ib_h, spec=False, pills=3):
    r = p["row"]
    c, light, mid = acc(r.get("상품구분"))
    ings = _lines(r.get("주요 성분"))
    if (r.get("기타 함유 성분") or r.get("세부정보(엑셀)")) and len(ings) > pills:
        ings = [_clean(x, 26) for x in ings[:pills]] + [f"외 {len(ings) - pills}종"]
    else:
        ings = ings[:pills]
    tag = f"<div class='tag' style='color:{c}'>{_price(r, show_price)}</div>" if show_price and r.get("판매가") else ""
    no = f"<span class='no' style='color:{c}'>{n:02d}</span>" if n else ""
    st = f"width:{img_mm}mm;height:{img_mm}mm"
    body = f"<div class='pk'>{E(r.get('구성'))}</div>"
    if spec:
        rows_ = [(k, r.get(k)) for k in ("구성", "총 내용량", "섭취방법") if r.get(k)]
        body = "<table>" + "".join(f"<tr><td>{E(k.replace('섭취방법', '섭취'))}</td><td>{E(_clean(v, 30))}</td></tr>" for k, v in rows_) + "</table>"
    return (f"<div class='pc'><div class='ib' style='height:{ib_h}mm;background:linear-gradient(160deg,{light},{mid}66)'>{no}"
            f"{_img(p.get('img'), '', st)}{tag}</div><div class='tx'><div><span class='seg' style='background:{c}'>{E(r.get('상품구분'))}</span></div>"
            f"<div class='br'>{E(r.get('브랜드'))}</div><div class='nm'>{E(r.get('제품명'))}</div>{body}"
            f"<div class='ings'>{''.join(f'<span class=pill style=background:{light};color:{c}>{E(i)}</span>' for i in ings)}</div></div></div>")


def _seg_counts(products):
    g = {}
    for p in products:
        k = p["row"].get("상품구분") or "미지정"
        g[k] = g.get(k, 0) + 1
    return g


# ================================================================== 리플렛 (가로)
def leaflet_spread_html(products, title, show_price):
    date = datetime.now().strftime("%Y. %m. %d")
    css = SPREAD_CSS + """
    .hero { background: linear-gradient(140deg, #1452B8 0%, #3182F6 60%, #5BA4FF 100%); color: #fff; padding: 18mm 16mm; }
    .hero .lab { color: #fff; opacity: .9; }
    .hero h1 { font-size: 30pt; font-weight: 800; line-height: 1.18; margin-top: 7mm; word-break: keep-all; max-width: 112mm; }
    .hero .d { font-size: 10pt; font-weight: 600; opacity: .85; margin-top: 4mm; }
    .hero .cnt { margin-top: 8mm; display: flex; align-items: baseline; gap: 2mm; }
    .hero .cnt b { font-size: 46pt; font-weight: 800; line-height: 1; } .hero .cnt span { font-size: 10pt; font-weight: 800; opacity: .8; letter-spacing: .1em; }
    .hero .col { position: absolute; right: 10mm; bottom: 38mm; width: 74mm; height: 70mm; }
    .hero .box { position: absolute; left: 14mm; right: 14mm; bottom: 13mm; background: rgba(255,255,255,.15); border-radius: 4mm;
      display: flex; justify-content: space-around; padding: 3.4mm 2mm; }
    .hero .box div { text-align: center; font-size: 7.8pt; font-weight: 600; line-height: 1.4; }
    .hero .box i { display: block; width: 2.4mm; height: 2.4mm; border-radius: 50%; margin: 0 auto 1.2mm; }
    .cards { padding: 12mm 12mm 16mm; display: grid; grid-template-columns: 1fr 1fr; grid-template-rows: 1fr 1fr; gap: 5mm; height: 210mm; }
    .cards.alt { background: #F7F9FC; }
    """
    first, rest = products[:4], products[4:]
    pages_items = [rest[i:i + 8] for i in range(0, len(rest), 8)]
    total = 1 + len(pages_items)
    n = 0

    def panel(items, alt=False):
        nonlocal n
        cs = []
        for p in items:
            n += 1
            cs.append(_card(p, n, show_price, 30, 40))
        return f"<div class='half cards{' alt' if alt else ''}'>{''.join(cs)}</div>"

    imgs = [p for p in products if p.get("img")][:3]
    spots = [(0, 14, 44, 44, -6), (28, 0, 46, 46, 5), (22, 30, 40, 40, 0)]
    tiles = "".join(f"<div class='tile' style='left:{x}mm;top:{y}mm;width:{w}mm;height:{h}mm;transform:rotate({rt}deg)'><img src='{E(p['img'])}'></div>"
                    for (x, y, w, h, rt), p in zip(spots, imgs))
    box = "".join(f"<div><i style='background:{acc(g)[2]}'></i>{E(g)}<br><b>{k}종</b></div>" for g, k in list(_seg_counts(products).items())[:5])
    out = [f"""<section class="sp"><div class="half hero">
        <div class="wave" style="width:120mm;height:120mm;right:-40mm;top:-40mm;border-color:rgba(255,255,255,.18)"></div>
        <div class="wave" style="width:170mm;height:170mm;right:-65mm;top:-65mm;border-color:rgba(255,255,255,.1)"></div>
        <div class="lab">{_ornament('#FFFFFF')} RECOMMENDED PRODUCTS</div><h1>{E(title)}</h1><div class="d">{date}</div>
        <div class="cnt"><b>{len(products)}</b><span>PRODUCTS</span></div>
        <div class="col">{tiles}</div><div class="box">{box}</div></div>
        {panel(first)}<div class="sfoot"><span></span><span>1 / {total}</span></div></section>"""]
    outro = (f"<div class='half hero' style='display:flex;flex-direction:column;justify-content:center;align-items:center;text-align:center'>"
             f"<div class='wave' style='width:120mm;height:120mm;left:-40mm;bottom:-50mm;border-color:rgba(255,255,255,.18)'></div>"
             f"{_ornament('#FFFFFF', '10mm')}<h1 style='font-size:22pt;margin-top:6mm'>{E(title)}</h1>"
             f"<div class='d'>{date} · 제품 {len(products)}종</div>"
             f"<div class='box' style='position:static;margin-top:12mm;width:100%'>{box}</div></div>")
    for k, items in enumerate(pages_items):
        right = panel(items[4:], True) if items[4:] else outro
        out.append(f"<section class='sp'>{panel(items[:4])}{right}"
                   f"<div class='sfoot'><span>{E(title)}</span><span>{k + 2} / {total}</span></div></section>")
    return _doc(title, css, "".join(out))


# ================================================================== 카탈로그 (가로)
def catalog_spread_html(products, title, show_price):
    date = datetime.now().strftime("%Y. %m. %d")
    css = SPREAD_CSS + """
    .navy { background: #191F28; color: #fff; }
    .navy .in { position: absolute; inset: 8mm; padding: 11mm 12mm; }
    .navy .lab { color: #5BA4FF; justify-content: center; }
    .navy h4 { text-align: center; font-size: 10pt; font-weight: 800; letter-spacing: .16em; margin: 6mm 0 3mm; }
    .toc { columns: 2; column-gap: 8mm; }
    .toc .g { break-inside: avoid; font-size: 8pt; font-weight: 800; margin: 2.4mm 0 1mm; display: flex; align-items: center; gap: 1.6mm; }
    .toc .g i { width: 2mm; height: 2mm; border-radius: 50%; }
    .toc .it { break-inside: avoid; display: flex; font-size: 7.4pt; padding: .9mm 0; border-bottom: .2mm solid rgba(255,255,255,.12); }
    .toc .it span { flex: 1; white-space: nowrap; overflow: hidden; text-overflow: ellipsis; color: #D1D6DB; padding-right: 2mm; }
    .toc .it em { font-style: normal; color: #8B95A1; font-weight: 700; }
    .front { background: linear-gradient(170deg, #F4F9FF 0%, #E3EFFF 55%, #CFE3FF 100%); }
    .front .mos { position: absolute; left: 16mm; right: 16mm; top: 22mm; display: grid; grid-template-columns: repeat(3, 1fr); gap: 4mm; }
    .front .mos div { aspect-ratio: 1; background: #fff; border-radius: 5mm; display: flex; align-items: center; justify-content: center;
      padding: 3mm; box-shadow: 0 1.6mm 6mm rgba(27,100,218,.14); }
    .front .mos img { max-width: 100%; max-height: 100%; object-fit: contain; }
    .front .ti { position: absolute; left: 16mm; right: 16mm; bottom: 16mm; }
    .front .ti .lab { color: #3182F6; }
    .front .ti h1 { font-size: 28pt; font-weight: 800; line-height: 1.18; margin: 3mm 0 2mm; word-break: keep-all; }
    .front .ti p { font-size: 9pt; color: #6B7684; font-weight: 600; }
    .side { width: 64mm; height: 210mm; position: relative; overflow: hidden; color: #fff; padding: 16mm 10mm; flex: none; }
    .side .k { font-size: 8pt; font-weight: 800; letter-spacing: .16em; opacity: .85; margin-top: 6mm; }
    .side h2 { font-size: 22pt; font-weight: 800; line-height: 1.2; margin-top: 2mm; word-break: keep-all; }
    .side .n { margin-top: 5mm; font-size: 9pt; font-weight: 700; opacity: .9; }
    .side .n b { font-size: 26pt; font-weight: 800; margin-right: 1mm; }
    .side .cont { position: absolute; left: 10mm; bottom: 16mm; font-size: 8pt; font-weight: 700; opacity: .8; }
    .main { flex: 1; padding: 12mm 12mm 16mm; display: grid; grid-template-columns: repeat(3, 1fr); grid-template-rows: 1fr 1fr; gap: 5mm; }
    .main.alt { background: #F7F9FC; }
    """
    groups = {}
    for p in products:
        groups.setdefault(p["row"].get("상품구분") or "미지정", []).append(p)
    per = 6
    plan, pg = [], 1
    for g, items in groups.items():
        for ci in range(0, len(items), per):
            pg += 1
            plan.append((g, ci // per, items[ci:ci + per], pg, len(items)))
    total = pg
    page_of = {}
    for g, ci, ch, pn, _ in plan:
        for p in ch:
            page_of[id(p)] = pn

    # 목차 (표지 왼쪽, 넘치면 생략 표시)
    lines, used = [], 0
    for g, items in groups.items():
        if used > 46:
            break
        lines.append(f"<div class='g'><i style='background:{acc(g)[0]}'></i>{E(g)} · {len(items)}</div>")
        used += 2
        for p in items:
            if used > 48:
                lines.append(f"<div class='it'><span>외 다수</span><em></em></div>")
                break
            lines.append(f"<div class='it'><span>{E(p['row'].get('제품명'))}</span><em>p.{page_of[id(p)]}</em></div>")
            used += 1
    mos = "".join(f"<div><img src='{E(p['img'])}'></div>" for p in [p for p in products if p.get("img")][:6])
    out = [f"""<section class="sp">
      <div class="half navy"><div class="frame"></div><div class="in">
        <div class="lab">{_ornament('#5BA4FF')} PRODUCT CATALOG</div><h4>CONTENTS</h4><div class="toc">{''.join(lines)}</div></div></div>
      <div class="half front">
        <div class="wave" style="width:160mm;height:160mm;left:-30mm;bottom:-110mm;border-color:#3182F622"></div>
        <div class="mos">{mos}</div>
        <div class="ti"><div class="lab">{_ornament('#3182F6')} {date} · 제품 {len(products)}종</div><h1>{E(title)}</h1>
          <p>상품구분별 전체 제품 카탈로그</p></div></div>
    </section>"""]

    for g, ci, ch, pn, cnt in plan:
        c, light, mid = acc(g)
        cards = "".join(_card(p, 0, show_price, 30, 42, spec=True, pills=4) for p in ch)
        side = (f"<div class='side' style='background:linear-gradient(165deg,{c},{mid})'>"
                f"<div class='wave' style='width:90mm;height:90mm;left:-30mm;bottom:-40mm;border-color:rgba(255,255,255,.25)'></div>"
                f"<div class='wave' style='width:130mm;height:130mm;left:-50mm;bottom:-60mm;border-color:rgba(255,255,255,.14)'></div>"
                f"{_ornament('#FFFFFF', '9mm')}<div class='k'>CATEGORY</div><h2>{E(g)}</h2>"
                f"<div class='n'><b>{cnt}</b>종</div>{'<div class=cont>계속 →</div>' if ci else ''}</div>")
        out.append(f"<section class='sp'>{side}<div class='main{' alt' if ci % 2 else ''}'>{cards}</div>"
                   f"<div class='sfoot' style='left:76mm'><span>{E(title)}</span><span>{pn} / {total}</span></div></section>")
    return _doc(title, css, "".join(out))


# ================================================================== 제품 비교표 (가로)
def compare_html(products, title, show_price):
    per, max_ing = 4, 11
    css = """
    @page { size: A4 landscape; margin: 0; }
    .sp { width: 297mm; height: 210mm; position: relative; overflow: hidden; page-break-after: always; padding: 12mm 12mm 0; background: #fff; }
    .sp:last-child { page-break-after: auto; }
    .ch { height: 24mm; } .ch h1 { font-size: 20pt; font-weight: 800; line-height: 1.2; color: #191F28; word-break: keep-all; max-width: 190mm; }
    .ch .cust { margin-top: 1mm; } .ch p { font-size: 8.5pt; color: #8B95A1; font-weight: 600; margin-top: 1mm; }
    table.cm { border-collapse: separate; border-spacing: 0; width: 100%; table-layout: fixed; }
    .cm td, .cm th { font-size: 8.2pt; text-align: center; padding: 1.35mm 2mm; border-bottom: .2mm solid #E5E8EB; color: #333D4B; line-height: 1.3; font-weight: 600;
      overflow: hidden; word-break: keep-all; overflow-wrap: anywhere; }
    .cm th { width: 34mm; text-align: left; color: #6B7684; font-weight: 700; background: #F7F9FC; }
    .cm .hd td { border-bottom: .5mm solid #3182F6; vertical-align: bottom; padding-bottom: 2mm; } .cm .hd th { border-bottom: .5mm solid #3182F6; background: #fff; }
    .cm .hd img { display: block; margin: 0 auto 1mm; height: 25mm; max-width: 40mm; object-fit: contain; } .cm .hd .br { font-size: 7.4pt; color: #8B95A1; }
    .cm .hd .nm { font-size: 9.6pt; font-weight: 800; color: #191F28; max-height: 9mm; overflow: hidden; }
    .cm .pr td { font-size: 10.5pt; font-weight: 800; color: #191F28; }
    .cm .sec th { background: #EAF3FF; color: #3182F6; font-weight: 800; padding: 1.1mm 2mm; width: auto; }
    .cm td small { color: #8B95A1; font-weight: 600; } .cm td.top { color: #1B64DA; font-weight: 800; } .cm td.no { color: #C5CCD4; }
    .cm .etc td { font-size: 7pt; color: #6B7684; line-height: 1.35; }
    .cf { position: absolute; left: 12mm; right: 12mm; bottom: 5mm; display: flex; justify-content: space-between; font-size: 7pt; color: #8B95A1; font-weight: 600; }
    """
    # 마지막 쪽에 제품이 하나만 남지 않도록 고르게 나눔 (5개 → 3+2)
    cnt = -(-len(products) // per)
    size, more = divmod(len(products), cnt)
    pages, at = [], 0
    for i in range(cnt):
        n = size + (1 if i < more else 0)
        pages.append(products[at:at + n])
        at += n
    out = []
    for pn, ps in enumerate(pages, 1):
        cs = [p["cmp"] for p in ps]
        row = lambda label, vals, cls="": (f"<tr class='{cls}'><th>{E(label)}</th>" + "".join(f"<td>{E(v) if v else '-'}</td>" for v in vals) + "</tr>")
        body = "<tr class='hd'><th></th>" + "".join(
            f"<td>{_img(p.get('img'))}<div class='br'>{E(x['brand'])}</div><div class='nm'>{E(x['name'])}</div></td>" for p, x in zip(ps, cs)) + "</tr>"
        won = lambda v, pre="": f"{pre}{int(v):,}원" if v else ""
        if show_price:
            body += row("판매가", [won(x["price"]) for x in cs], "pr")
            if any(x["day_cost"] for x in cs):
                body += row("하루 비용", [won(x["day_cost"], "약 ") for x in cs])
        for label, k in (("용량", "pkg"), ("용법", "use"), ("개월수", "months")):
            body += row(label, [x[k] for x in cs])
        # 여러 제품에 함께 들어간 성분부터
        order, names = {}, {}
        for x in cs:
            for g in x["ings"]:
                order[g["key"]] = order.get(g["key"], 0) + 1
                names.setdefault(g["key"], g["name"])
        keys = sorted(order, key=lambda k: -order[k])
        body += f"<tr class='sec'><th colspan='{len(cs) + 1}'>성분 함량</th></tr>"
        for k in keys[:max_ing]:
            got = [next((g for g in x["ings"] if g["key"] == k), None) for x in cs]
            nums = [g["base"] for g in got if g and g["base"]]
            top = max(nums) if len(nums) > 1 and max(nums) > min(nums) else None
            body += f"<tr><th>{E(_clean(names[k], 26))}</th>"
            for g in got:
                if not g:
                    body += "<td class='no'>–</td>"
                    continue
                pct = f" <small>{g['pct']:g}%</small>" if isinstance(g["pct"], (int, float)) else ""
                body += f"<td class='{'top' if top and g['base'] == top else ''}'>{E(g['amt'] or '함유')}{pct}</td>"
            body += "</tr>"
        if not keys:
            body += row("성분", ["등록된 정보 없음"] * len(cs))
        if len(keys) > max_ing:
            rest = set(keys[max_ing:])
            cells = []
            for x in cs:
                a = [g["name"] for g in x["ings"] if g["key"] in rest]
                cells.append(_clean(", ".join(a[:6]), 70) + (f" 외 {len(a) - 6}종" if len(a) > 6 else ""))
            body += row("그 외 성분", cells, "etc")
        out.append(f"<section class=\"sp\"><div class='ch'><h1>{E(title)}</h1><p>제품 비교표 · {datetime.now().strftime('%Y. %m. %d')}</p></div>"
                   f"<table class='cm'>{body}</table><div class='cf'><span>성분 옆 %는 1일 영양성분 기준치 대비 비율이에요. 파란색은 함량이 가장 높은 제품이에요."
                   f"{' 하루 비용은 판매가를 섭취 일수로 나눈 값이에요.' if show_price else ''}</span><span>{pn} / {len(pages)}</span></div></section>")
    # 글이 길어 쪽을 넘치면 그 표만 줄임
    fit = """<script>document.querySelectorAll('.sp').forEach(function(s){var t=s.querySelector('table'),f=s.querySelector('.cf');
      for(var z=1;z>.6&&t.getBoundingClientRect().bottom>f.getBoundingClientRect().top-4;){z-=.03;t.style.zoom=z}})</script>"""
    return _doc(title, css, "".join(out) + fit)


# ================================================================== 담당자 연락처·명함
def apply_contact(kind, html_, contact, card_src=None):
    """contact: {name, title, phone, email, company, customer}. 모든 쪽 오른쪽 위에 연락처, 표지 위쪽에 명함"""
    if not contact:
        return html_
    who = " ".join(x for x in (contact.get("company"), contact.get("name"), contact.get("title")) if x)
    bits = [x for x in (who, contact.get("phone"), contact.get("email")) if x]
    css = """
    .ctc { position: absolute; top: 4mm; right: 6mm; z-index: 9; background: rgba(255,255,255,.94); color: #333D4B; border-radius: 10mm; padding: .9mm 3mm;
      font-size: 7.4pt; font-weight: 700; white-space: nowrap; border: .2mm solid #E5E8EB; }
    .ctc b { color: #3182F6; margin-right: 1.2mm; }
    .cust { font-size: 12pt; font-weight: 800; margin: 2mm 0; }
    .bcard { position: absolute; z-index: 8; display: flex; }
    .bcard img { max-width: 100%; max-height: 100%; object-fit: contain; border-radius: 1.6mm; box-shadow: 0 1.2mm 5mm rgba(0,30,80,.25); background: #fff; }
    """
    if card_src:
        css += {
            "leaflet": ".hero > .bcard{top:13mm;right:10mm;width:54mm;height:36mm;justify-content:flex-end;align-items:flex-start}"
                       ".sp:first-child .hero h1{font-size:21pt;max-width:62mm}",
            "brochure": ".front .bcard{top:11mm;left:0;right:0;height:30mm;justify-content:center}.front .tag{top:auto!important;bottom:11mm}"
                        ".front .col{top:46mm!important}",
            "catalog": ".front .bcard{top:11mm;left:16mm;right:16mm;height:30mm;justify-content:flex-start}.front .mos{top:46mm!important}",
            "compare": ".bcard{top:11mm;right:12mm;width:44mm;height:23mm;justify-content:flex-end}.sp:first-child .ch h1{max-width:170mm}",
        }.get(kind, "")
        anchor = {"leaflet": '<div class="half hero">', "brochure": '<div class="half front">', "catalog": '<div class="half front">',
                  "compare": '<section class="sp">'}.get(kind)
        html_ = html_.replace(anchor, anchor + f"<div class='bcard'><img src='{E(card_src)}'></div>", 1)
    if contact.get("customer"):
        html_ = html_.replace("</h1>", f"</h1><div class='cust'>{E(contact['customer'])} 귀중</div>", 1)
    if bits:
        tag = f"<div class='ctc'><b>담당</b>{E(' · '.join(bits))}</div>"
        html_ = re.sub(r"<section class=(['\"])sp\1>", lambda m: m.group(0) + tag, html_)
    return html_.replace("</head>", f"<style>{css}</style></head>", 1)


DOC_KINDS = {"leaflet": ("리플렛", leaflet_spread_html), "brochure": ("브로셔", brochure_spread_html),
             "catalog": ("카탈로그", catalog_spread_html), "compare": ("제품비교표", compare_html)}


PREVIEW_CSS = """
<style>
@media screen {
  html, body { background: #E9ECEF !important; }
  body { padding: 24px 0 40px; }
  .page, .sp { margin: 0 auto 22px; box-shadow: 0 6px 24px rgba(0,0,0,.12); border-radius: 6px; zoom: var(--z, 1); }
}
</style>
<script>
function fit(){ const w = document.documentElement.clientWidth - 48;
  const pg = document.querySelector('.sp, .page'); if(!pg) return;
  const pw = pg.offsetWidth; document.documentElement.style.setProperty('--z', Math.min(1, w / pw)); }
addEventListener('load', fit); addEventListener('resize', fit);
</script>
"""


def preview_html(kind, products, title, show_price, contact=None, card_src=None):
    """앱 안 미리보기용 HTML (사진은 인터넷 주소 그대로 사용)"""
    _, maker = DOC_KINDS[kind]
    return apply_contact(kind, maker(products, title, show_price), contact, card_src).replace("</head>", PREVIEW_CSS + "</head>", 1)


def excel_preview_html(rows, show_doc_price=False):
    """실제 엑셀과 같은 열·순서·색으로 보여주는 미리보기"""
    cols = ["브랜드", "제품명", "형태", "용량", "용법", "개월수", "성분", "의사전용몰 가격 (개당)", "판매가"]
    if not show_doc_price:
        cols.remove("의사전용몰 가격 (개당)")
    head = "".join(f"<th>{E(c)}</th>" for c in ["제품사진"] + cols)
    body = ""
    for i, r in enumerate(rows):
        end = i == len(rows) - 1 or rows[i + 1]["브랜드"] != r["브랜드"]
        tds = ""
        for c in cols:
            v = r.get(c)
            if isinstance(v, (int, float)):
                v = f"{v:,}"
            tds += f"<td{' class=ing' if c == '성분' else ''}>{E(v).replace(chr(10), '<br>')}</td>"
        img = f"<img src='{E(r['img'])}'>" if r.get("img") else ""
        body += f"<tr{' class=end' if end else ''}><td>{img}</td>{tds}</tr>"
    css = """body{margin:0;padding:20px;background:#E9ECEF;font-family:'Malgun Gothic',sans-serif;color:#000}
    table{border-collapse:collapse;width:100%;min-width:1080px;font-size:12px;background:#fff;border:2px solid #000}
    th{background:#FFF2CC;font-weight:400;padding:5px 8px;border:1px solid #000;border-bottom:2px solid #000;white-space:nowrap}
    td{padding:6px 8px;border:1px solid #000;text-align:center;vertical-align:middle;word-break:keep-all}
    td.ing{min-width:280px;word-break:normal}tr.end td{border-bottom:2px solid #000}td img{width:96px;height:96px;object-fit:contain}"""
    return (f"<!DOCTYPE html><html lang='ko'><head><meta charset='utf-8'><style>{css}</style></head><body>"
            f"<table><tr>{head}</tr>{body}</table></body></html>")


def make_doc(kind, products, out_dir, base_name, title, show_price, contact=None, card_src=None):
    """kind: 'leaflet' | 'brochure' | 'catalog'. PDF 경로(실패 시 HTML 경로)와 PDF 여부 반환"""
    label, maker = DOC_KINDS[kind]
    html_path = os.path.join(out_dir, f"{label}_{base_name}.html")
    pdf_path = os.path.join(out_dir, f"{label}_{base_name}.pdf")
    with open(html_path, "w", encoding="utf-8") as f:
        f.write(apply_contact(kind, maker(products, title, show_price), contact, card_src))
    if html_to_pdf(html_path, pdf_path):
        return pdf_path, True
    return html_path, False
