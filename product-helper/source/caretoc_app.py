# -*- coding: utf-8 -*-
"""
케어톡 제품 정리 도우미
- config.ini 의 아이디/비밀번호로 케어톡 어드민 API에 로그인
- 전체 제품 + 상세정보(성분 포함)를 불러와 로컬에 저장(캐시)
- 브라우저 화면에서 제품명/브랜드/성분으로 검색, 원하는 제품만 선택
- 선택한 제품을 엑셀(사진 포함)로 내보내고, 사진을 제품별 폴더에 저장
표준 라이브러리 + openpyxl + Pillow 만 사용합니다.
"""
import configparser
import io
import json
import os
import re
import socket
import sys
import threading
import time
import traceback
import urllib.error
import urllib.request
import webbrowser
from concurrent.futures import ThreadPoolExecutor
from datetime import datetime
from http.server import BaseHTTPRequestHandler, ThreadingHTTPServer
from urllib.parse import urlparse, parse_qs

FROZEN = getattr(sys, "frozen", False)
# BASE_DIR: 설정/데이터/내보내기가 저장되는 곳 (exe 옆), RES_DIR: 화면·아이콘 파일이 있는 곳
BASE_DIR = os.path.dirname(sys.executable) if FROZEN else os.path.dirname(os.path.abspath(__file__))
RES_DIR = getattr(sys, "_MEIPASS", BASE_DIR)
CONFIG_PATH = os.path.join(BASE_DIR, "config.ini")
DATA_DIR = os.path.join(BASE_DIR, "data")
CACHE_PATH = os.path.join(DATA_DIR, "products_cache.json")
OUTPUT_DIR = os.path.join(BASE_DIR, "내보내기")
UI_PATH = os.path.join(RES_DIR, "ui.html")
ICON_PNG = os.path.join(RES_DIR, "assets", "icon.png")
ICON_ICO = os.path.join(RES_DIR, "assets", "icon.ico")
LOG_PATH = os.path.join(DATA_DIR, "app.log")
APP_TITLE = "제품 정리 도우미"
VERSION = "1.1.1"
# 새 버전 확인: 공개 저장소의 버전 파일만 읽음 (보내는 정보 없음)
VERSION_URL = "https://raw.githubusercontent.com/dran12767-hue/labswisenet/main/product-helper/version.json"
DOWNLOAD_URL = "https://dran12767-hue.github.io/labswisenet/"

DEFAULT_CONFIG = """; 케어톡 어드민 로그인 정보
; 아래 = 뒤에 아이디와 비밀번호를 직접 입력하고 저장하세요. (따옴표 없이)
; 이 파일은 다른 사람에게 보내거나 공유하지 마세요.

[login]
id =
password =

[server]
; 어드민 서버 주소 (담당자에게 받은 주소. 프로그램의 [로그인 설정]에서도 입력할 수 있어요)
api_url =

[options]
; 프로그램 내부 주소의 포트 번호 (보통 바꿀 필요 없음)
port = 8765
; 상세정보를 동시에 몇 개씩 가져올지 (너무 크게 하지 마세요)
workers = 6
"""
if not os.path.exists(CONFIG_PATH):
    with open(CONFIG_PATH, "w", encoding="utf-8") as _f:
        _f.write(DEFAULT_CONFIG)

UA = "Mozilla/5.0 (Windows NT 10.0; Win64; x64) ProductHelper/1.0"

SEGMENT_KO = {
    "health_supplement": "건강기능식품",
    "general": "일반식품",
    "overseas": "해외구매대행",
    "cosmetics": "화장품",
    "consumables": "소모품",
    "etc": "기타상품",
    "bundle": "묶음상품",
    None: "미지정",
    "": "미지정",
}
STATUS_KO = {"completed": "상세등록완료", "ready": "임시저장", "default": "기본값"}
TIMING_KO = {"after_meal": "식후", "before_meal": "식전", "with_meal": "식사 중", "anytime": "상관없음"}

os.makedirs(DATA_DIR, exist_ok=True)


def log(*a):
    msg = time.strftime("[%Y-%m-%d %H:%M:%S] ") + " ".join(str(x) for x in a)
    try:
        with open(LOG_PATH, "a", encoding="utf-8") as f:
            f.write(msg + "\n")
    except Exception:
        pass
    try:
        print(msg)
    except Exception:
        pass


# ---------------------------------------------------------------- 설정
def read_api_url():
    cp = configparser.RawConfigParser()
    cp.read(CONFIG_PATH, encoding="utf-8-sig")
    return cp.get("server", "api_url", fallback="").strip().rstrip("/")


def write_login(uid, pw, api_url=None):
    """config.ini 의 로그인 정보만 바꿔서 저장 (나머지 설정은 유지)"""
    _, _, port, workers = read_config()
    api_url = (api_url or read_api_url()).strip().rstrip("/")
    text = DEFAULT_CONFIG.replace("id =\n", f"id = {uid}\n", 1).replace("password =\n", f"password = {pw}\n", 1)
    text = text.replace("api_url =\n", f"api_url = {api_url}\n", 1)
    text = text.replace("port = 8765", f"port = {port}").replace("workers = 6", f"workers = {workers}")
    tmp = CONFIG_PATH + ".tmp"
    with open(tmp, "w", encoding="utf-8") as f:
        f.write(text)
    os.replace(tmp, CONFIG_PATH)


def read_config():
    cp = configparser.RawConfigParser()
    cp.read(CONFIG_PATH, encoding="utf-8-sig")
    uid = cp.get("login", "id", fallback="").strip()
    pw = cp.get("login", "password", fallback="").strip()
    port = cp.getint("options", "port", fallback=8765)
    workers = max(1, min(12, cp.getint("options", "workers", fallback=6)))
    return uid, pw, port, workers


# ---------------------------------------------------------------- API
class ApiError(Exception):
    pass


class Client:
    def __init__(self):
        self.token = None
        self.lock = threading.Lock()
        self.base = None          # 로그인 확인 중에만 임시로 쓰는 주소

    def _req(self, method, path, body=None, auth=True):
        base = self.base or read_api_url()
        if not base:
            raise ApiError("오른쪽 위 [로그인 설정]에서 서버 주소를 입력해주세요.")
        data = json.dumps(body).encode("utf-8") if body is not None else None
        req = urllib.request.Request(base + path, data=data, method=method)
        req.add_header("Content-Type", "application/json")
        req.add_header("User-Agent", UA)
        if auth and self.token:
            req.add_header("Authorization", "Bearer " + self.token)
        try:
            with urllib.request.urlopen(req, timeout=30) as r:
                return json.loads(r.read().decode("utf-8"))
        except urllib.error.HTTPError as e:
            try:
                return json.loads(e.read().decode("utf-8"))
            except Exception:
                raise ApiError(f"서버 오류 ({e.code})")
        except urllib.error.URLError as e:
            raise ApiError(f"인터넷 연결을 확인해주세요 ({e.reason})")

    def login(self, uid=None, pw=None):
        if uid is None:
            uid, pw, _, _ = read_config()
        if not uid or not pw:
            raise ApiError("오른쪽 위 [로그인 설정]에서 아이디와 비밀번호를 입력해주세요.")
        res = self._req("POST", "/auth/login", {"id": uid, "password": pw}, auth=False)
        if res.get("Code") != 200:
            raise ApiError("로그인 실패: " + str(res.get("Message") or "아이디/비밀번호를 확인해주세요."))
        data = res.get("Data") or {}
        tok = data.get("token")
        if not tok:
            raise ApiError("로그인 응답에 토큰이 없습니다.")
        self.token = tok
        log("로그인 성공")

    def get(self, path):
        with self.lock:
            if not self.token:
                self.login()
        res = self._req("GET", path)
        if res.get("Code") == 401:
            with self.lock:
                self.login()
            res = self._req("GET", path)
        if res.get("Code") != 200:
            raise ApiError(str(res.get("Message") or f"요청 실패 ({res.get('Code')})"))
        return res.get("Data")


client = Client()


# ---------------------------------------------------------------- 데이터
def num(v):
    if v is None or v == "":
        return None
    try:
        f = float(v)
        return int(f) if f == int(f) else round(f, 3)
    except Exception:
        return v


def ingredient_line(ing):
    name = (ing.get("display_name") or ing.get("mfds_name") or ing.get("nutrient_name")
            or ing.get("ingredient_name") or ing.get("label") or "")
    amt = num(ing.get("amount"))
    unit = ing.get("nutrient_detail_unit") or ing.get("unit") or ing.get("nutrient_detail_sub_unit") or ""
    s = name
    if amt is not None:
        s += f" {amt}{unit}"
    return s.strip()


def section(d):
    """제품 종류별 상세 섹션 (건기식: product_detail / 일반식품: product_general / 구매대행: product_overseas)"""
    return d.get("product_detail") or d.get("product_general") or d.get("product_overseas") or {}


def all_ingredients(d):
    """주요 성분 목록. 건기식은 ingredient_main, 그 외는 ingredient_hidden / extra_info 사용"""
    main = d.get("ingredient_main") or []
    if main:
        return main
    hidden = d.get("ingredient_hidden") or []
    if hidden:
        return hidden
    return d.get("extra_info") or []


def image_urls(d, list_item=None):
    imgs = [t.get("url") for t in sorted(d.get("thumbnail_images") or [], key=lambda x: x.get("sort_order") or 0) if t.get("url")]
    thumb = (list_item or {}).get("thumbnail_url")
    if thumb and thumb not in imgs:
        imgs.insert(0, thumb)
    return imgs


def summarize(list_item, detail):
    """화면/검색용 요약"""
    d = detail or {}
    ings = all_ingredients(d)
    pd = section(d)
    ing_names = []
    pool = (d.get("ingredient_main") or []) + (d.get("ingredient_hidden") or []) + \
           (d.get("extra_info") or []) + (d.get("survey_nutrients") or [])
    for ing in pool:
        for k in ("display_name", "mfds_name", "nutrient_name", "nutrient_detail_main_name",
                  "nutrient_detail_main_name_eng", "nutrient_detail_sub_name", "ingredient_name",
                  "sub_name", "label", "name", "name_eng"):
            v = ing.get(k)
            if v and v not in ing_names:
                ing_names.append(v)
    imgs = image_urls(d, list_item)
    thumb = list_item.get("thumbnail_url") or (imgs[0] if imgs else None)
    seg = list_item.get("segment")
    return {
        "id": list_item.get("product_id"),
        "name": list_item.get("name") or "",
        "name_eng": list_item.get("name_eng") or "",
        "brand": list_item.get("brand_name") or "",
        "brand_eng": list_item.get("brand_name_eng") or "",
        "segment": SEGMENT_KO.get(seg, seg or "미지정"),
        "status": STATUS_KO.get(list_item.get("status"), list_item.get("status") or ""),
        "selling": bool(list_item.get("is_display")),
        "overseas": bool(list_item.get("is_overseas_agency")),
        "categories": list_item.get("categories") or "",
        "package": list_item.get("product_package") or "",
        "price": list_item.get("base_price"),
        "thumb": thumb,
        "image_count": len(imgs) + (1 if d.get("detail_img_url") else 0),
        "ingredients": [ingredient_line(i) for i in ings],
        "ingredient_keywords": ing_names,
        "other_ingredients": pd.get("other_ingredients") or pd.get("ingredients") or "",
        "has_detail": detail is not None,
    }


CHANGES_PATH = os.path.join(DATA_DIR, "changes.json")


def save_changes(old, new):
    """지난번과 달라진 제품 (새 제품·가격·판매상태·없어진 제품)"""
    out = []
    won = lambda v: f"{v:,}원" if isinstance(v, (int, float)) else "없음"
    for pid, v in new.items():
        li = v["list"]
        if pid not in old:
            out.append({"id": pid, "name": li.get("name"), "text": "새 제품"})
            continue
        o, t = old[pid]["list"], []
        if o.get("base_price") != li.get("base_price"):
            t.append(f"가격 {won(o.get('base_price'))} → {won(li.get('base_price'))}")
        if bool(o.get("is_display")) != bool(li.get("is_display")):
            t.append("판매중지 → 판매중" if li.get("is_display") else "판매중 → 판매중지")
        if t:
            out.append({"id": pid, "name": li.get("name"), "text": ", ".join(t)})
    out += [{"id": pid, "name": v["list"].get("name"), "text": "사이트에서 없어짐"} for pid, v in old.items() if pid not in new]
    if out:
        write_json(CHANGES_PATH, {"at": datetime.now().strftime("%Y-%m-%d %H:%M:%S"), "items": out})


class Store:
    def __init__(self):
        self.lock = threading.Lock()
        self.items = {}      # id -> {"list": .., "detail": ..}
        self.updated = None
        self.loading = False
        self.progress = (0, 0)
        self.error = None
        self.load_cache()

    def load_cache(self):
        if os.path.exists(CACHE_PATH):
            try:
                with open(CACHE_PATH, encoding="utf-8") as f:
                    c = json.load(f)
                self.items = {int(k): v for k, v in c.get("items", {}).items()}
                self.updated = c.get("updated")
                log(f"저장된 데이터 불러옴: {len(self.items)}개")
            except Exception as e:
                log("캐시 읽기 실패", e)

    def save_cache(self):
        tmp = CACHE_PATH + ".tmp"
        with open(tmp, "w", encoding="utf-8") as f:
            json.dump({"updated": self.updated, "items": self.items}, f, ensure_ascii=False)
        os.replace(tmp, CACHE_PATH)

    def refresh_async(self):
        with self.lock:
            if self.loading:
                return False
            self.loading = True
            self.error = None
            self.progress = (0, 0)
        threading.Thread(target=self._refresh, daemon=True).start()
        return True

    def _refresh(self):
        try:
            _, _, _, workers = read_config()
            lst = client.get("/product") or []
            total = len(lst)
            self.progress = (0, total)
            new_items = {}
            done = [0]

            def fetch(item):
                pid = item.get("product_id")
                detail = None
                for attempt in range(3):
                    try:
                        detail = client.get(f"/product/{pid}")
                        break
                    except ApiError as e:
                        if attempt == 2:
                            log(f"상세 실패 {pid}: {e}")
                        time.sleep(0.6)
                with self.lock:
                    new_items[pid] = {"list": item, "detail": detail}
                    done[0] += 1
                    self.progress = (done[0], total)

            with ThreadPoolExecutor(max_workers=workers) as ex:
                list(ex.map(fetch, lst))
            if not new_items:
                raise ApiError("서버에서 받은 제품이 없어요. 예전 정보를 그대로 둘게요.")
            with self.lock:
                old = self.items
                for pid, v in new_items.items():
                    if v["detail"] is None and pid in old:
                        v["detail"] = old[pid].get("detail")      # 상세를 못 받은 제품은 예전 상세 유지
                self.items = new_items
                self.updated = datetime.now().strftime("%Y-%m-%d %H:%M")
            self.save_cache()
            if old:
                save_changes(old, new_items)
            log(f"새로고침 완료: {total}개")
        except Exception as e:
            self.error = str(e)
            log("새로고침 실패", e, traceback.format_exc())
        finally:
            self.loading = False

    def summaries(self):
        with self.lock:
            items = list(self.items.values())
        out = [summarize(v["list"], v.get("detail")) for v in items]
        pm = priv.by_pid()
        mine = read_details()
        refs = nutrient_refs(items)
        for s in out:
            e = self.items.get(s["id"])
            if e:
                s["match"] = match_items(e.get("detail") or {}, pm.get(s["id"]), refs)
                s["hidden"] = [f"{x['성분명']} {x['함량'] if x['함량'] is not None else ''}{x['단위'] or ''}".strip()
                               for x in build_rows(e, True, pm.get(s["id"]))[1] if x["구분"] == "세부정보"]
            extra = pm.get(s["id"])
            if extra:
                s["ingredient_keywords"] = s["ingredient_keywords"] + extra
                s["has_private"] = True
            s["mine"] = str(s["id"]) in mine
        out.sort(key=lambda x: x["id"] or 0)
        return out


store = Store()


# ---------------------------------------------------------------- 세부정보 (사용자 엑셀)
PRIV_PATH = os.path.join(DATA_DIR, "private_ingredients.json")


def _norm(s):
    return re.sub(r"[^0-9a-z가-힣]", "", str(s or "").lower())


# 엑셀의 영어 표기와 사이트의 한글 표기를 같은 성분으로 보기 위한 표
ING_ALIAS = {
    "calcium": "칼슘", "magnesium": "마그네슘", "zinc": "아연", "selenium": "셀레늄", "셀렌": "셀레늄", "copper": "구리",
    "manganese": "망간", "망가니즈": "망간", "chromium": "크롬", "크로뮴": "크롬", "iodine": "요오드", "아이오딘": "요오드",
    "iron": "철", "철분": "철", "potassium": "칼륨", "molybdenum": "몰리브덴", "몰리브데넘": "몰리브덴",
    "folate": "엽산", "folicacid": "엽산", "biotin": "비오틴", "바이오틴": "비오틴",
    "niacin": "나이아신", "비타민b3": "나이아신", "pantothenicacid": "판토텐산", "비타민b5": "판토텐산",
    "lutein": "루테인", "비타민d3": "비타민d",
    "alphalipoicacid": "알파리포산", "코큐텐": "코엔자임q10", "transresveratrol활성형": "활성형레스베라트롤",
    "tocotrienol": "비타민e토코트리에놀", "ginkgobilobaextract": "은행나무잎추출물", "nacetylltyrosine": "n아세틸l티로신",
    "curcumalongarootextract": "울금뿌리강황추출물", "betaine": "베타인", "turmeric": "강황", "bilberryextract": "빌베리추출물",
    "rutin": "루틴", "blackpeperfruitextract": "흑후추열매추출물", "boron": "붕소", "media": "media배지", "hawthonberry": "산사나무추출물",
}


def _ing_key(s):
    """'비타민C 1,000mg' → '비타민c', 'B12 500mcg' → 'b12' (함량만 떼고 이름의 숫자는 유지)"""
    s = re.sub(r"^\s*(부원료|주원료|원료|기타)\s*[:：]\s*", "", str(s or ""))
    name = re.sub(r"\s*\d[\d,.]*\s*(mg|mcg|μg|µg|ug|g|iu|cfu|ml|kcal|억|만|%).*$", "", s, flags=re.I | re.S)
    name = re.sub(r"^\s*vit(amin)?[.\s]*", "비타민", name, flags=re.I)
    k = _norm(name) or _norm(s) or s.strip()
    if re.fullmatch(r"[acdek]\d?|b\d{1,2}", k):
        k = "비타민" + k
    return ING_ALIAS.get(k, k)


def num_or_none(v):
    try:
        f = float(str(v).replace(",", "").replace("원", "").strip())
        return int(f) if f == int(f) else f
    except ValueError:
        return None


def split_private(text):
    """엑셀 성분 칸을 항목 단위로 나눔 (괄호 안 쉼표는 유지)"""
    out = []
    for line in str(text or "").replace("\r", "").split("\n"):
        line = re.sub(r"^\s*(부원료|주원료|원료)\s*[:：]\s*", "", line.strip())
        # 1,000 같은 숫자 안 쉼표와 괄호 안 쉼표에서는 나누지 않음
        for part in re.split(r"(?:(?<!\d),|,(?!\d{3}(?!\d)))(?![^()]*\))\s*", line):
            part = part.strip(" ,·-")
            if part and part not in out:
                out.append(part)
    return out


# ---------------------------------------------------------------- 성분 검색 기준
# 기준치(%)가 없는 기능성 원료는 식약처가 인정한 1일 섭취량의 최소값(mg)을 기준으로 함
MIN_DAILY_MG = {"루테인": 10, "코엔자임q10": 90, "coq10": 90, "실리마린": 130, "밀크씨슬": 130, "밀크씨슬추출물": 130, "milkthistle": 130,
                "l테아닌": 200, "테아닌": 200, "ltheanine": 200, "아스타잔틴": 4, "msm": 1500, "optimsm": 1500, "엠에스엠": 1500,
                "감마리놀렌산": 240, "글루코사민": 1500, "프락토올리고당": 3000}
STD_PCT = 30      # 비타민·무기질은 1일 기준치의 30% 이상이어야 기능성을 표시할 수 있음


def _unit(u):
    u = str(u or "").lower().replace("mcg", "μg").replace("ug", "μg").replace("µg", "μg")
    m = re.match(r"\s*(μg|mg|g|iu)", u)
    return m.group(1) if m else None


def _vkey(name):
    k = _ing_key(re.sub(r"\(.*?\)", "", str(name or "")))
    return "비타민" + k if re.fullmatch(r"b\d{1,2}", k) else k


def nutrient_refs(items):
    """사이트의 함량과 기준치 %에서 성분별 1일 기준치(μg)를 거꾸로 계산"""
    got = {}
    for v in items:
        for i in (v.get("detail") or {}).get("ingredient_main") or []:
            amt, pct, u = num_or_none(i.get("amount")), num_or_none(i.get("ingredient_pct")), _unit(i.get("nutrient_detail_unit"))
            if amt and pct and pct >= 10 and u in ("μg", "mg", "g"):
                got.setdefault(_vkey(i.get("display_name")), []).append(amt * {"μg": 1, "mg": 1e3, "g": 1e6}[u] * 100 / pct)
    got.setdefault("칼륨", [3500e3])               # 사이트 값이 너무 작아 계산이 안 되는 성분
    return {k: sorted(v)[len(v) // 2] for k, v in got.items() if k}


def _ref_key(name):
    """기준치 표에서 찾을 이름: '비타민 K2 (MK-7)' → 비타민k, '비타민 E / 토코페롤' → 비타민e"""
    k = _vkey(str(name or "").split("/")[0])
    return re.sub(r"^(비타민[kd])\d$", r"\1", k)


def _calc_pct(key, amt, unit, refs):
    u = _unit(unit)
    if not amt or key not in refs or not u:
        return None
    f = {"μg": 1, "mg": 1e3, "g": 1e6}.get(u)
    if u == "iu":
        f = {"비타민d": 0.025, "비타민a": 0.3, "비타민e": 670}.get(key)
    return round(amt * f * 100 / refs[key]) if f else None


def match_items(d, private, refs):
    """검색용 성분 목록. ok=True: 기준 이상 (기준치 30% 이상, 또는 기준치가 없는 성분은 함량이 적힌 것)"""
    out, have = [], set()
    compounds = [r for r in refs if len(r) > 1] + [a for a, b in ING_ALIAS.items() if b in refs and len(a) > 3]

    def add(names, amt, unit, pct, text, main=False):
        names = [str(n) for n in names if n]
        if not names:
            return
        key = _vkey(names[0])
        if main:
            # 요오드칼륨, 판토텐산칼슘처럼 원료명에 다른 영양소가 들어간 이름은 그 영양소로 검색되지 않게 뺌
            names = names[:1] + [n for n in names[1:] if not any(
                r in _norm(n) and ING_ALIAS.get(r, r) not in key for r in compounds)]
        if pct is None:
            pct = _calc_pct(_ref_key(names[0]), amt, unit, refs)
        if pct is not None:
            ok = pct >= STD_PCT
        elif main:
            ok = True                            # 프로바이오틱스, 코엔자임Q10 등 기준치가 없는 기능성 성분
        else:
            # 산화마그네슘처럼 영양소의 화합물은 실제 영양소 함량을 알 수 없어 기준 이상으로 보지 않음
            u = {"μg": 1e-3, "mg": 1, "g": 1e3}.get(_unit(unit))
            if key in MIN_DAILY_MG and amt and u:
                ok = amt * u >= MIN_DAILY_MG[key]
            else:
                ok = bool(amt) and not any(r in key for r in compounds)
        names += [a for a, b in ING_ALIAS.items() if b == key or "비타민" + b == key]
        have.add(key)
        out.append({"n": "|".join(dict.fromkeys(names)), "t": text + (f" · 기준치 {pct}%" if pct is not None and pct <= 100000 else ""), "pct": pct, "ok": ok})

    for i in d.get("ingredient_main") or []:
        add([i.get(k) for k in ("display_name", "mfds_name", "nutrient_name", "nutrient_detail_main_name", "nutrient_detail_main_name_eng",
                                "nutrient_detail_sub_name")], num_or_none(i.get("amount")), i.get("nutrient_detail_unit"),
            num_or_none(i.get("ingredient_pct")), ingredient_line(i), True)
    for i in d.get("extra_info") or []:
        add([i.get("label")], num_or_none(i.get("amount")), i.get("unit"), num_or_none(i.get("pct")), ingredient_line(i))
    for i in d.get("ingredient_hidden") or []:
        add([i.get("ingredient_name"), i.get("sub_name")], num_or_none(i.get("amount")), i.get("unit"), None, ingredient_line(i))
    for it in private or []:
        if _vkey(it) in have:
            continue                             # 사이트에 같은 성분이 있으면 사이트 함량으로 판단
        m = re.search(r"([\d,]*\d(?:\.\d+)?)\s*(mg|mcg|μg|ug|g|iu|억|cfu|%)", it, re.I)
        nm = it[:m.start()].strip(" :") if m and m.start() else it
        add([nm, it, _vkey(nm)], num_or_none(m.group(1)) if m else None, m.group(2) if m else None, None, it)
    return out


# 화면에서 제품마다 직접 적은 세부정보 {제품 ID: 글}. 엑셀을 다시 불러오거나 지워도 남도록 따로 저장
DETAILS_PATH = os.path.join(DATA_DIR, "my_details.json")
DETAILS_LOCK = threading.Lock()


def read_details():
    try:
        with open(DETAILS_PATH, encoding="utf-8") as f:
            return {str(k): str(v) for k, v in json.load(f).items()}
    except (OSError, ValueError, AttributeError):
        return {}


def detail_info(pid):
    """직접 추가 창에 보여줄 내용: 이미 있는 성분과 사용자가 적은 글"""
    e = store.items.get(int(pid))
    if not e:
        raise ApiError("제품을 찾지 못했어요.")
    ir = build_rows(e, True, priv.by_pid(manual=False).get(int(pid)))[1]
    line = lambda x: f"{x['성분명']} {x['함량'] if x['함량'] is not None else ''}{x['단위'] or ''}".strip()
    return {"id": int(pid), "name": e["list"].get("name") or "", "mine": read_details().get(str(int(pid)), ""),
            "hidden": [line(x) for x in ir if x["구분"] == "세부정보"], "shown": [line(x) for x in ir if x["구분"] != "세부정보"]}


def write_detail(pid, text):
    text = str(text or "").strip()
    if len(text) > 4000:
        raise ApiError("내용이 너무 길어요. 4,000자 안으로 적어주세요.")
    info = detail_info(pid)
    have = {_ing_key(x): x for x in info["hidden"] + info["shown"]}
    seen = set()
    for it in split_private(text):
        k = _ing_key(it)
        if k in have:
            raise ApiError(f"이미 있는 성분이에요: {have[k]}")
        if k in seen:
            raise ApiError(f"같은 성분을 두 번 적었어요: {it}")
        seen.add(k)
    with DETAILS_LOCK:
        d = read_details()
        if seen:
            d[str(int(pid))] = text
        else:
            d.pop(str(int(pid)), None)
        os.makedirs(DATA_DIR, exist_ok=True)
        tmp = DETAILS_PATH + ".tmp"
        with open(tmp, "w", encoding="utf-8") as f:
            json.dump(d, f, ensure_ascii=False)
        os.replace(tmp, DETAILS_PATH)
    return detail_info(pid)


class PrivateStore:
    def __init__(self):
        self.lock = threading.Lock()
        self.data = {"source": None, "imported": None, "rows": []}
        if os.path.exists(PRIV_PATH):
            try:
                with open(PRIV_PATH, encoding="utf-8") as f:
                    self.data = json.load(f)
            except Exception as e:
                log("세부정보 파일 읽기 실패", e)

    def save(self):
        os.makedirs(DATA_DIR, exist_ok=True)
        tmp = PRIV_PATH + ".tmp"
        with open(tmp, "w", encoding="utf-8") as f:
            json.dump(self.data, f, ensure_ascii=False)
        os.replace(tmp, PRIV_PATH)

    def by_pid(self, manual=True):
        m = {}
        for r in self.data.get("rows") or []:
            if r.get("pid"):
                for it in split_private(r.get("text")):
                    m.setdefault(int(r["pid"]), [])
                    if it not in m[int(r["pid"])]:
                        m[int(r["pid"])].append(it)
        if manual:
            for pid, text in read_details().items():
                cur = m.setdefault(int(pid), [])
                cur.extend(x for x in split_private(text) if x not in cur)
        return m

    @staticmethod
    def _candidates(brand, name, pkg, prods):
        import difflib
        nb, nn, npk = _norm(brand), _norm(name), _norm(pkg)
        nn_core = _norm(re.sub(r"\(.*?\)|x\s*\d+\s*ea", "", str(name or ""), flags=re.I))
        out = []
        for pid, pn, pb, pp in prods:
            np_, npb = _norm(pn), _norm(pb)
            if np_ in (nn, nb + nn) or (npb and np_.replace(npb, "") == nn.replace(nb, "")):
                s = 2.0
            else:
                R = lambda a, b: difflib.SequenceMatcher(None, a, b).ratio()
                s = max(R(nn, np_), R(nb + nn, np_), R(nn_core, _norm(re.sub(r"\(.*?\)", "", pn or ""))),
                        R(nn.replace(nb, ""), np_.replace(npb, "")) if nb and npb else 0)
            if npk and _norm(pp) == npk:
                s += 0.2
            if nb and npb and (nb in npb or npb in nb):
                s += 0.1
            out.append((round(s, 3), pid, pn))
        out.sort(reverse=True)
        return out[:6]

    def import_xlsx(self, filename, raw):
        import io
        from openpyxl import load_workbook
        wb = load_workbook(io.BytesIO(raw), read_only=True, data_only=True)
        rows = []
        for ws in wb.worksheets:
            it = ws.iter_rows(values_only=True)
            head = None
            for vals in it:
                cells = [str(v).strip() if v is not None else "" for v in vals]
                if head is None:
                    if any(c in ("제품명", "상품명") for c in cells) and any("성분" in c for c in cells):
                        head = cells
                    continue
                def col(*names):
                    for n in names:
                        for i, h in enumerate(head):
                            if h == n or (n == "성분" and "성분" in h):
                                return cells[i] if i < len(cells) else ""
                    return ""
                name, text = col("제품명", "상품명"), col("성분")
                if name and text:
                    rows.append({"row": len(rows) + 1, "sheet": ws.title, "brand": col("브랜드"),
                                 "name": name, "pkg": col("용량", "구성"), "text": text, "form": col("형태"),
                                 "usage": col("용법"), "months": col("개월수"), "doc_price": num_or_none(
                                     next((cells[i] for i, h in enumerate(head) if "의사전용몰" in h and i < len(cells)), ""))})
        if not rows:
            raise ApiError("엑셀에서 '제품명'과 '성분' 열을 찾지 못했어요.")
        with store.lock:
            prods = [(pid, v["list"].get("name") or "", v["list"].get("brand_name") or "",
                      v["list"].get("product_package") or "") for pid, v in store.items.items()]
        # 예전에 직접 골라 둔 연결은 다시 불러와도 유지
        kept = {(_norm(r.get("brand")), _norm(r["name"]), _norm(r.get("pkg"))): r.get("pid")
                for r in self.data.get("rows") or [] if r.get("checked") and not r.get("auto")}
        for r in rows:
            c = self._candidates(r["brand"], r["name"], r["pkg"], prods)
            r["cands"] = [{"id": pid, "name": pn, "score": s} for s, pid, pn in c]
            top, second = (c[0][0] if c else 0), (c[1][0] if len(c) > 1 else 0)
            sure = top >= 2.0 and second < 2.0 or (top >= 0.92 and top - second >= 0.06)
            r["pid"] = c[0][1] if c and sure else None
            r["auto"] = bool(r["pid"])
            r["checked"] = bool(r["pid"])
            k = (_norm(r["brand"]), _norm(r["name"]), _norm(r["pkg"]))
            if k in kept:
                r["pid"], r["auto"], r["checked"] = kept[k], False, True
        with self.lock:
            self.data = {"source": filename, "imported": datetime.now().strftime("%Y-%m-%d %H:%M"), "rows": rows}
            self.save()
        log(f"세부정보 엑셀 불러옴: {len(rows)}줄, 자동 연결 {sum(1 for r in rows if r['pid'])}개")

    def link(self, links):
        with self.lock:
            for r in self.data.get("rows") or []:
                k = str(r["row"])
                if k in links:
                    v = links[k]
                    r["pid"] = int(v) if v else None
                    r["checked"] = True
            self.save()

    def clear(self):
        with self.lock:
            self.data = {"source": None, "imported": None, "rows": []}
            self.save()

    def state(self):
        rows = self.data.get("rows") or []
        return {"source": self.data.get("source"), "imported": self.data.get("imported"),
                "total": len(rows), "linked": sum(1 for r in rows if r.get("pid")),
                "pending": [{k: r.get(k) for k in ("row", "brand", "name", "pkg", "text", "cands", "pid", "checked")}
                            for r in rows if not r.get("auto")]}


priv = PrivateStore()

# 사용자가 정한 검색 기준: pct = 기준치 %, add = {검색어: [직접 추가한 제품 ID]}
RULES_PATH = os.path.join(DATA_DIR, "search_rules.json")
RULES_LOCK = threading.Lock()


def read_rules():
    try:
        with open(RULES_PATH, encoding="utf-8") as f:
            j = json.load(f)
        return {"pct": j.get("pct") or STD_PCT, "add": j.get("add") or {}, "default": STD_PCT}
    except (OSError, ValueError, AttributeError):
        return {"pct": STD_PCT, "add": {}, "default": STD_PCT}


def write_rules(body):
    with RULES_LOCK:
        r = read_rules()
        if "pct" in body:
            v = num_or_none(body["pct"])
            if v is None or not 1 <= v <= 1000:
                raise ApiError("기준치는 1에서 1000 사이 숫자로 입력해주세요.")
            r["pct"] = v
        if body.get("term"):
            ids = sorted({int(x) for x in body.get("ids") or []})
            if ids:
                r["add"][str(body["term"])] = ids
            else:
                r["add"].pop(str(body["term"]), None)
        os.makedirs(DATA_DIR, exist_ok=True)
        tmp = RULES_PATH + ".tmp"
        with open(tmp, "w", encoding="utf-8") as f:
            json.dump({"pct": r["pct"], "add": r["add"]}, f, ensure_ascii=False)
        os.replace(tmp, RULES_PATH)
        return r



# ---------------------------------------------------------------- 내보내기
def safe_name(s, maxlen=60):
    s = re.sub(r'[\\/:*?"<>|\r\n\t]+', " ", str(s or "")).strip()
    s = re.sub(r"\s+", " ", s)
    return s[:maxlen].rstrip(" .") or "제품"


def download(url, timeout=30):
    req = urllib.request.Request(url, headers={"User-Agent": UA})
    with urllib.request.urlopen(req, timeout=timeout) as r:
        return r.read()


def ext_of(url, default=".jpg"):
    e = os.path.splitext(urlparse(url).path)[1].lower()
    return e if e in (".jpg", ".jpeg", ".png", ".gif", ".webp") else default


def build_rows(entry, show_hidden=False, private=None):
    """show_hidden=False: 표기용 성분만 (숨김 성분·세부정보 제외)"""
    li, d = entry["list"], entry.get("detail") or {}
    pd = section(d)
    main = d.get("ingredient_main") or []
    vis_main = [i for i in main if str(i.get("is_ingredient_visible", 1)) != "0"]
    hidden_api = (d.get("ingredient_hidden") or []) + [i for i in main if i not in vis_main]
    base = vis_main or ([] if d.get("ingredient_hidden") else d.get("extra_info") or [])
    # 세부정보를 켜면 문서에서 잘리지 않도록 맨 앞에 둠
    ings = hidden_api + base if show_hidden else base
    brand = d.get("brand") or {}
    wh = d.get("warehouse") or {}

    funcs, cautions = [], []
    if pd.get("caution_info"):
        cautions.append(pd.get("caution_info"))
    for ing in ings:
        nm = ing.get("display_name") or ing.get("nutrient_name") or ""
        f = [x.get("description") for x in sorted(ing.get("functions") or [], key=lambda x: x.get("sort_order") or 0) if x.get("description")]
        if f:
            funcs.append(f"[{nm}] " + " / ".join(f))
        for c in sorted(ing.get("cautions") or [], key=lambda x: x.get("sort_order") or 0):
            t = c.get("description")
            if t and t not in cautions:
                cautions.append(t)

    take = []
    if d.get("guide_per_day"):
        take.append(f"1일 {d.get('guide_per_day')}회")
    if d.get("guide_per_once"):
        take.append(f"1회 {d.get('guide_per_once')}{d.get('guide_unit') or ''}")
    if pd.get("take_timing"):
        t = TIMING_KO.get(pd.get("take_timing"), pd.get("take_timing"))
        if pd.get("take_timing_min"):
            t += f" {pd.get('take_timing_min')}분"
        take.append(t)
    when = [w for w, k in (("아침", "take_morning"), ("점심", "take_afternoon"), ("저녁", "take_evening")) if pd.get(k)]
    if when:
        take.append("(" + ", ".join(when) + ")")
    if d.get("guide"):
        take.append(str(d.get("guide")))

    nutri = []
    for label, k, u in (("열량", "kcal", "kcal"), ("탄수화물", "carbohydrate", "g"), ("당류", "sugar", "g"),
                        ("단백질", "protein", "g"), ("지방", "fat", "g"), ("포화지방", "saturated_fat", "g"),
                        ("트랜스지방", "trans_fat", "g"), ("콜레스테롤", "cholesterol", "mg"), ("나트륨", "sodium", "mg")):
        v = num(pd.get(k))
        if v is not None:
            nutri.append(f"{label} {v}{u}")

    imgs = image_urls(d, li)
    extra_imgs = [u for u in (d.get("detail_img_url"), pd.get("nutrition_function_image"), d.get("pill_image_url")) if u]
    seg = li.get("segment")
    total_w = num(pd.get("total_weight"))
    total_unit = pd.get("total_weight_unit") or ""
    if total_w is None and pd.get("total_servings_unit"):     # 일반식품은 총 내용량이 total_servings(+unit)
        total_w, total_unit = num(pd.get("total_servings")), pd.get("total_servings_unit")
    servings = None if pd.get("total_servings_unit") else pd.get("total_servings")
    main_lines = [ingredient_line(i) for i in base]
    hidden_lines, priv_add = [], []
    if show_hidden:
        hidden_lines = [ingredient_line(i) for i in hidden_api]
        have = {_ing_key(x) for x in main_lines + hidden_lines}
        for it in private or []:
            k = _ing_key(it)
            if k and k not in have:
                have.add(k)
                priv_add.append(it)
    row = {
        "제품ID": li.get("product_id"),
        "제품명": li.get("name"),
        "영문 제품명": li.get("name_eng"),
        "브랜드": brand.get("brand_name") or li.get("brand_name"),
        "브랜드(영문)": brand.get("brand_name_eng") or li.get("brand_name_eng"),
        "상품구분": SEGMENT_KO.get(seg, seg or "미지정"),
        "판매상태": "판매중" if li.get("is_display") else "판매중지",
        "저장상태": STATUS_KO.get(li.get("status"), li.get("status")),
        "카테고리": li.get("categories"),
        "구성": li.get("product_package"),
        "구성(영문)": li.get("product_package_eng"),
        "판매가": li.get("base_price"),
        "적립금(%)": li.get("point"),
        "수수료(%)": li.get("commission"),
        "재고": li.get("stock_qty"),
        "바코드": d.get("barcode"),
        "주요 성분": "\n".join(hidden_lines + priv_add + main_lines),
        "기타 함유 성분": "\n".join(hidden_lines),
        "세부정보(엑셀)": "\n".join(private or []) if show_hidden else "",
        "기능성": "\n".join(funcs),
        "주의사항": "\n".join(cautions),
        "섭취방법": ", ".join(take).replace(", (", " ("),
        "식품유형": pd.get("food_type"),
        "원재료": pd.get("other_ingredients") or pd.get("ingredients"),
        "영양정보(1회분)": ", ".join(nutri),
        "총 내용량": f"{total_w}{total_unit}" if total_w is not None else None,
        "총 회분": servings,
        "보관방법": pd.get("storage_method"),
        "알레르기": pd.get("allergy_info"),
        "제조시설 안내": pd.get("facility_info"),
        "제조사": pd.get("manufacturer"),
        "제조사 주소": pd.get("manufacturer_addr"),
        "유통사": pd.get("distributor"),
        "유통사 주소": pd.get("distributor_addr"),
        "고객센터": pd.get("customer_service"),
        "이력추적번호": pd.get("food_trace_number"),
        "포장재질": pd.get("packaging_material"),
        "창고": wh.get("warehouse_name"),
        "해외 판매가($)": num(d.get("overseas_price")),
        "구매대행 안내": pd.get("overseas_purchase_guide"),
        "상품 설명": d.get("description"),
        "대표이미지 URL": imgs[0] if imgs else None,
        "추가이미지 URL": "\n".join(imgs[1:]),
        "상세이미지 URL": "\n".join(extra_imgs),
    }
    ing_rows = []
    for i in ings:
        ing_rows.append({
            "제품ID": li.get("product_id"),
            "제품명": li.get("name"),
            "성분명": i.get("display_name") or i.get("mfds_name") or i.get("nutrient_name") or i.get("ingredient_name") or i.get("label"),
            "식약처 성분명": i.get("mfds_name"),
            "영문명": i.get("nutrient_detail_main_name_eng"),
            "함량": num(i.get("amount")),
            "단위": i.get("nutrient_detail_unit") or i.get("unit"),
            "기준치 대비(%)": num(i.get("ingredient_pct") if "ingredient_pct" in i else i.get("pct")),
            "기능성": " / ".join(x.get("description") for x in (i.get("functions") or []) if x.get("description")),
        })
    if show_hidden:
        for n, x in enumerate(ing_rows):
            x["구분"] = "세부정보" if n < len(hidden_api) else "기본"
        ing_rows[len(hidden_api):len(hidden_api)] = [
            {"제품ID": li.get("product_id"), "제품명": li.get("name"), "성분명": it, "식약처 성분명": None, "영문명": None,
             "함량": None, "단위": None, "기준치 대비(%)": None, "기능성": None, "구분": "세부정보"} for it in priv_add]
    return row, ing_rows, imgs, extra_imgs


# ---------------------------------------------------------------- 엑셀 (회사 '전체 통합본' 양식)
def _days(package, d):
    """용량과 용법으로 며칠분인지 계산"""
    try:
        per = float(d.get("guide_per_day")) * float(d.get("guide_per_once"))
    except (TypeError, ValueError):
        return None
    n = re.findall(r"(\d[\d,]*)\s*(?:캡슐|정|포|츄어블|개|스틱|병|앰플|구미|젤리)", package or "")
    return float(n[-1].replace(",", "")) / per if n and per > 0 else None


def _months(package, d):
    """용량과 용법으로 개월수 계산 (예: 120캡슐, 하루 2캡슐 → 2개월)"""
    m = re.search(r"\((\d+개월)\)", package or "")
    if m:
        return m.group(1)
    days = _days(package, d)
    if days is None:
        return None
    return f"{round(days / 30)}개월" if days >= 28 else (f"{round(days)}일" if days >= 1 else None)


def compare_info(e, f, ir):
    """비교표 한 제품분. f: form_rows 의 한 줄, ir: 성분 줄"""
    li, d = e["list"], e.get("detail") or {}
    ings, seen = [], set()
    for x in ir:
        name, amt, unit = str(x.get("성분명") or "").lstrip("└ ").strip(), x.get("함량"), x.get("단위") or ""
        if amt is None:                          # 엑셀·직접 추가 성분은 '베르베린 200mg'처럼 한 줄
            m = re.search(r"([\d,]*\d(?:\.\d+)?)\s*(mg|mcg|μg|ug|g|iu|억|cfu)", name, re.I)
            if m and m.start():
                amt, unit, name = num_or_none(m.group(1)), name[m.start(2):].strip(), name[:m.start()].strip(" :")
        k = _ing_key(name)
        if not name or k in seen:
            continue
        seen.add(k)
        u = {"μg": 1e-3, "mg": 1, "g": 1e3}.get(_unit(re.sub(r"\s*\(.*", "", unit)))
        base = None
        if isinstance(amt, (int, float)):
            base = amt * u if u else (amt if unit.upper() == "CFU" else None)
        shown = f"{amt:,}{unit}" if isinstance(amt, (int, float)) else (f"{amt}{unit}" if amt else "")
        if unit.upper() == "CFU" and isinstance(amt, (int, float)) and amt >= 1e8:
            shown = f"{amt / 1e8:g}억 CFU"
        ings.append({"key": k, "name": name, "amt": shown, "base": base, "pct": x.get("기준치 대비(%)")})
    # '비타민C'와 '비타민C (아스코르브산)'을 같은 줄로. K1·K2처럼 숫자로 종류가 갈리거나 한 제품에 여럿이면 따로 둠
    core = lambda g: g["key"] if re.search(r"\([^)]*\d[^)]*\)", g["name"]) else _ing_key(re.sub(r"\([^)]*\)", "", g["name"])) or g["key"]
    with_amt = [core(g) for g in ings if g["amt"]]
    ings = [g for g in ings if g["amt"] or core(g) not in with_amt]
    uniq = []
    for g in ings:                               # 사이트와 엑셀에 같은 성분·같은 함량이 있으면 하나만
        if not any(g["base"] and o["base"] == g["base"] and core(o) == core(g) for o in uniq):
            uniq.append(g)
    ings = uniq
    cores = [core(g) for g in ings]
    for g, k in zip(ings, cores):
        if cores.count(k) == 1:
            g["key"] = k
    cost = None
    price, days = li.get("base_price"), _days(li.get("product_package"), d)
    # 여러 개 묶음이거나 개월수가 계산과 다르면 하루 비용을 내지 않음
    if price and days and days >= 1 and f["개월수"] == _months(li.get("product_package"), d) \
            and not re.search(r"\d\s*(ea|세트|박스)|세트|\+", f"{li.get('name')} {li.get('product_package')}", re.I):
        cost = round(price / days / 10) * 10
    return {"name": f["제품명"], "brand": f["브랜드"], "price": price, "pkg": f["용량"], "use": f["용법"], "months": f["개월수"],
            "day_cost": cost, "ings": ings}


def form_rows(entries, show_hidden=False):
    """양식 한 줄씩. 사이트 정보를 우선 쓰고, 사이트에 없는 칸(형태·의사전용몰 가격 등)은 불러온 엑셀에서 채움"""
    linked = {}
    for x in priv.data.get("rows") or []:
        if x.get("pid"):
            linked.setdefault(int(x["pid"]), x)
    out, mine = [], read_details() if show_hidden else {}
    for e in entries:
        li, d = e["list"], e.get("detail") or {}
        pid = li.get("product_id")
        x = linked.get(pid) or {}
        r, ir, imgs, _ = build_rows(e, show_hidden, split_private(mine.get(str(pid))))
        names = [ln for ln in r["주요 성분"].split("\n") if ln]
        text = (", " if len(names) > 6 else "\n").join(names)
        if show_hidden and x.get("text"):
            # 엑셀에 적어 둔 문구를 그대로 쓰고, 거기에 없는 사이트 숨김 성분만 덧붙임
            text = x["text"]
            have, flat = {_ing_key(i) for i in split_private(text)}, _norm(text)
            for ln, row in zip(names, ir):
                if row.get("구분") == "세부정보" and _ing_key(ln) not in have and _norm(row["성분명"]) not in flat:
                    text += "\n" + ln
        pkg = li.get("product_package") or x.get("pkg") or ""
        day, once = d.get("guide_per_day"), d.get("guide_per_once")
        use = ", ".join(([f"1일 {day}회"] if day else []) + ([f"1회 {once}{d.get('guide_unit') or ''}"] if once else []))
        same = x and _norm(x.get("pkg")) == _norm(pkg) and _norm(x.get("usage")) == _norm(use)
        months = (x.get("months") if same else None) or _months(pkg, d) or x.get("months")
        form = x.get("form")
        if not form:
            m = re.search(r"\d\s*(캡슐|정|포|츄어블|스틱|병|앰플|구미|젤리)", pkg)
            form = m.group(1) if m else (d.get("guide_unit") if d.get("guide_unit") in ("캡슐", "정", "포") else None)
        out.append({"pid": pid, "img": imgs[0] if imgs else None, "브랜드": r["브랜드"] or x.get("brand") or "", "제품명": li.get("name") or "",
                    "형태": form or "-", "용량": pkg or "-", "용법": use or x.get("usage") or "-", "개월수": months or "-",
                    "성분": text, "의사전용몰 가격 (개당)": x.get("doc_price"), "판매가": li.get("base_price")})
    order = {}
    for o in out:                                # 같은 브랜드끼리 모으기 (처음 담은 순서 유지)
        order.setdefault(o["브랜드"], len(order))
    return sorted(out, key=lambda o: order[o["브랜드"]])


def write_form_xlsx(path, rows, thumbs, show_doc_price=False):
    from openpyxl import Workbook
    from openpyxl.drawing.image import Image as XLImage
    from openpyxl.drawing.spreadsheet_drawing import OneCellAnchor, AnchorMarker
    from openpyxl.drawing.xdr import XDRPositiveSize2D
    from openpyxl.styles import Alignment, Font, PatternFill, Border, Side
    from openpyxl.utils import get_column_letter
    from PIL import Image
    cols = [("제품사진", 25.625), ("브랜드", 15.125), ("제품명", 63.75), ("형태", 7.125), ("용량", 19.5), ("용법", 18.0),
            ("개월수", 7.5), ("성분", 112.25), ("의사전용몰 가격 (개당)", 22.0), ("판매가", 11.0)]
    if not show_doc_price:
        cols = [c for c in cols if not c[0].startswith("의사전용몰")]
    wb = Workbook()
    ws = wb.active
    ws.title = "Sheet1"
    ws.sheet_view.zoomScale = 70
    font = Font(name="맑은 고딕", size=11)
    center = Alignment(horizontal="center", vertical="center", wrap_text=True)
    thin, med = Side(style="thin"), Side(style="medium")
    last = len(cols)
    side = lambda c, top, bottom: Border(left=med if c == 1 else thin, right=med if c == last else thin, top=top, bottom=bottom)
    for c, (h, w) in enumerate(cols, 1):
        ws.column_dimensions[get_column_letter(c)].width = w
        cell = ws.cell(row=1, column=c, value=h)
        cell.font, cell.border = font, side(c, med, med)
        cell.alignment = Alignment(horizontal="center", vertical="center")
        cell.fill = PatternFill("solid", fgColor="FFF2CC")
    ws.row_dimensions[1].height = 17.25
    PX = 9525                                    # 1픽셀 = 9525 EMU
    for n, r in enumerate(rows):
        ri = n + 2
        end = n == len(rows) - 1 or rows[n + 1]["브랜드"] != r["브랜드"]      # 브랜드가 바뀌는 곳은 굵은 선
        for c, (h, _) in enumerate(cols, 1):
            cell = ws.cell(row=ri, column=c, value=None if c == 1 else r.get(h))
            if isinstance(cell.value, str) and cell.value.startswith("="):
                cell.data_type = "s"
            cell.font, cell.alignment = font, center
            cell.border = side(c, med if n == 0 else thin, med if end else thin)
            if h in ("의사전용몰 가격 (개당)", "판매가"):
                cell.number_format = "#,##0"
        lines = sum(max(1, -(-sum(2 if ord(ch) > 0x2E80 else 1 for ch in ln) // 108)) for ln in str(r["성분"] or "").split("\n"))
        height = min(400, max(129.75, lines * 17 + 12))
        ws.row_dimensions[ri].height = height
        raw = thumbs.get(r["pid"])
        if raw:
            try:
                im = Image.open(io.BytesIO(raw))
                if im.mode in ("RGBA", "LA", "P"):      # 투명 배경은 흰색으로
                    im = im.convert("RGBA")
                    bg = Image.new("RGB", im.size, "white")
                    bg.paste(im, mask=im.split()[3])
                    im = bg
                im = im.convert("RGB")
                im.thumbnail((360, 360))
                buf = io.BytesIO()
                im.save(buf, "JPEG", quality=88)
                buf.seek(0)
                xi = XLImage(buf)
                k = 157 / max(im.size)
                w, h_ = round(im.size[0] * k), round(im.size[1] * k)
                mark = AnchorMarker(col=0, row=ri - 1, colOff=max(0, (184 - w) // 2) * PX, rowOff=max(0, int(height * 96 / 72 - h_) // 2) * PX)
                xi.anchor = OneCellAnchor(_from=mark, ext=XDRPositiveSize2D(w * PX, h_ * PX))
                ws.add_image(xi)
            except Exception as ex:
                log("엑셀 이미지 실패", r["pid"], ex)
    ws.page_setup.orientation = "landscape"
    ws.page_setup.paperSize = ws.PAPERSIZE_A4
    ws.page_setup.fitToWidth, ws.page_setup.fitToHeight = 1, 0
    ws.sheet_properties.pageSetUpPr.fitToPage = True
    ws.print_title_rows = "1:1"
    wb.save(path)


FORMATS = ("excel", "leaflet", "brochure", "catalog", "compare")

# ---------------------------------------------------------------- 담당자 연락처·명함 (이 PC에만 저장)
CONTACT_PATH = os.path.join(DATA_DIR, "contact.json")
CARD_PATH = os.path.join(DATA_DIR, "contact_card.png")
CONTACT_KEYS = ("name", "title", "phone", "email", "company")


def read_json(path, default):
    try:
        with open(path, encoding="utf-8") as f:
            v = json.load(f)
        return v if isinstance(v, type(default)) else default
    except (OSError, ValueError):
        return default


def write_json(path, v):
    os.makedirs(os.path.dirname(path), exist_ok=True)
    tmp = path + ".tmp"
    with open(tmp, "w", encoding="utf-8") as f:
        json.dump(v, f, ensure_ascii=False)
    os.replace(tmp, path)


def read_contact():
    j = read_json(CONTACT_PATH, {})
    r = {k: str(j.get(k) or "") for k in CONTACT_KEYS}
    r["card"] = os.path.exists(CARD_PATH)
    return r


def write_contact(b):
    write_json(CONTACT_PATH, {k: str(b.get(k) or "").strip()[:60] for k in CONTACT_KEYS})
    return read_contact()


def save_card(raw):
    from PIL import Image, ImageOps
    try:
        im = ImageOps.exif_transpose(Image.open(io.BytesIO(raw)))
        im = im.convert("RGBA" if im.mode in ("RGBA", "LA", "P") else "RGB")
    except Exception:
        raise ApiError("이미지 파일을 읽지 못했어요. JPG나 PNG 파일을 넣어주세요.")
    im.thumbnail((1600, 1600))
    os.makedirs(DATA_DIR, exist_ok=True)
    im.save(CARD_PATH + ".tmp", "PNG")
    os.replace(CARD_PATH + ".tmp", CARD_PATH)
    return read_contact()


def doc_contact(b):
    """요청에서 문서에 넣을 연락처를 만듦. 꺼져 있으면 거래처 이름만"""
    customer = str(b.get("customer") or "").strip()[:40]
    c = read_contact() if b.get("contact") else {}
    c["customer"] = customer
    return c if any(c.values()) else None


def check_export(ids, formats, show_hidden, show_doc_price, use_contact):
    """내보내기 전 점검. level: stop(만들 수 없음) / warn(밖으로 나가면 곤란) / info"""
    with store.lock:
        entries = [store.items[i] for i in ids if i in store.items]
    if not entries:
        raise ApiError("선택한 제품이 없습니다.")
    out = []
    add = lambda level, text, names=(): out.append({"level": level, "text": text, "names": [str(n) for n in names]})
    nm = lambda e: e["list"].get("name") or ""
    if "compare" in formats and len(entries) < 2:
        add("stop", "제품 비교표는 제품을 2개 이상 담아야 만들 수 있어요.")
    if show_hidden:
        pm = priv.by_pid()
        hid = [nm(e) for e in entries if any(x["구분"] == "세부정보" for x in build_rows(e, True, pm.get(e["list"].get("product_id")))[1])]
        if hid:
            add("warn", f"평소에 표기하지 않는 세부정보가 {len(hid)}개 제품에 들어가요.", hid)
    if show_doc_price and "excel" in formats:
        n = [x["제품명"] for x in form_rows(entries) if x["의사전용몰 가격 (개당)"]]
        if n:
            add("warn", f"의사전용몰 가격이 {len(n)}개 제품에 들어가요.", n)
    off = [nm(e) for e in entries if not e["list"].get("is_display")]
    if off:
        add("warn", f"판매중지된 제품이 {len(off)}개 있어요.", off)
    rows = form_rows(entries, show_hidden)
    for label, test in (("성분 칸이 비어 있는", lambda x: not str(x["성분"] or "").strip()), ("판매가가 없는", lambda x: not x["판매가"]),
                        ("사진이 없는", lambda x: not x["img"])):
        n = [x["제품명"] for x in rows if test(x)]
        if n:
            add("info", f"{label} 제품이 {len(n)}개 있어요." + (" [세부정보도 넣기]가 꺼져 있으면 비어 보일 수 있어요." if label[0] == "성" and not show_hidden else ""), n)
    c = read_contact()
    if use_contact and any(f != "excel" for f in formats) and not any(c.values()):
        add("info", "담당자 연락처가 비어 있어요. 위쪽 [담당자 명함]에서 넣을 수 있어요.")
    age = data_age_hours()
    if age is not None and age >= 24:
        add("info", f"제품 정보를 {int(age // 24)}일 전에 불러왔어요. 가격이 바뀌었을 수 있어요.")
    return out


def data_age_hours():
    try:
        return (datetime.now() - datetime.strptime(store.updated, "%Y-%m-%d %H:%M")).total_seconds() / 3600
    except (TypeError, ValueError):
        return None


def export(ids, with_photos=True, formats=("excel",), title="제품 안내", show_price=True, show_hidden=False,
           show_doc_price=False, contact=None):
    import shutil
    import docs_export
    formats = [f for f in formats if f in FORMATS] or ["excel"]
    title = (title or "").strip() or "제품 안내"
    from PIL import Image

    with store.lock:
        entries = [store.items[i] for i in ids if i in store.items]
    if not entries:
        raise ApiError("선택한 제품이 없습니다.")
    if "compare" in formats and len(entries) < 2:
        raise ApiError("제품 비교표는 제품을 2개 이상 담아야 만들 수 있어요.")

    stamp = datetime.now().strftime("%Y%m%d_%H%M%S")
    out_dir = os.path.join(OUTPUT_DIR, f"제품정리_{stamp}")
    photo_dir = os.path.join(out_dir, "사진")
    os.makedirs(out_dir, exist_ok=True)

    pmap = priv.by_pid() if show_hidden else {}
    rows, ing_rows, img_jobs, per_ings = [], [], [], {}
    for e in entries:
        r, ir, imgs, extra_imgs = build_rows(e, show_hidden, pmap.get(e["list"].get("product_id")))
        if not show_hidden:
            r.pop("기타 함유 성분", None)
            r.pop("세부정보(엑셀)", None)
        rows.append(r)
        ing_rows.extend(ir)
        per_ings[r["제품ID"]] = ir
        if with_photos:
            folder = os.path.join(photo_dir, safe_name(f"{r['제품ID']}_{r['제품명']}"))
            for n, u in enumerate(imgs, 1):
                img_jobs.append((u, os.path.join(folder, f"{n:02d}_{'대표' if n == 1 else '추가'}{ext_of(u)}")))
            for n, u in enumerate(extra_imgs, 1):
                img_jobs.append((u, os.path.join(folder, f"상세{n:02d}{ext_of(u)}")))

    # 사진 내려받기 + 엑셀 썸네일용 데이터
    thumbs = {}
    lock = threading.Lock()

    def get_thumb(r):
        u = r["대표이미지 URL"]
        if not u:
            return
        try:
            raw = download(u)
            with lock:
                thumbs[r["제품ID"]] = raw
        except Exception as ex:
            log("썸네일 실패", u, ex)

    def save_img(job):
        u, path = job
        try:
            os.makedirs(os.path.dirname(path), exist_ok=True)
            with open(path, "wb") as f:
                f.write(download(u, timeout=60))
        except Exception as ex:
            log("사진 저장 실패", u, ex)

    with ThreadPoolExecutor(max_workers=8) as ex:
        list(ex.map(get_thumb, rows))
        if with_photos:
            list(ex.map(save_img, img_jobs))

    files = []
    base_name = stamp

    # 리플렛 / 브로셔 / 카탈로그 (PDF)
    doc_kinds = [k for k in FORMATS if k in formats and k != "excel"]
    if doc_kinds:
        img_dir = os.path.join(out_dir, "_doc_images")
        os.makedirs(img_dir, exist_ok=True)
        doc_products = []
        for r in rows:
            rel = None
            raw = thumbs.get(r["제품ID"])
            if raw:
                try:
                    im = Image.open(io.BytesIO(raw)).convert("RGB")
                    im.thumbnail((900, 900))
                    fn = f"{r['제품ID']}.jpg"
                    im.save(os.path.join(img_dir, fn), "JPEG", quality=88)
                    rel = "_doc_images/" + fn
                except Exception as ex:
                    log("문서 이미지 실패", r["제품ID"], ex)
            doc_products.append({"row": r, "img": rel, "ings": per_ings.get(r["제품ID"])})
        if "compare" in doc_kinds:
            forms = {x["pid"]: x for x in form_rows(entries, show_hidden)}
            for e, p in zip(entries, doc_products):
                p["cmp"] = compare_info(e, forms[e["list"].get("product_id")], p["ings"] or [])
        card_src = None
        if contact and contact.get("card"):
            shutil.copy(CARD_PATH, os.path.join(img_dir, "card.png"))
            card_src = "_doc_images/card.png"
        all_pdf = True
        for k in doc_kinds:
            path, is_pdf = docs_export.make_doc(k, doc_products, out_dir, base_name, title, show_price, contact, card_src)
            files.append(path)
            all_pdf = all_pdf and is_pdf
            if is_pdf:
                try:
                    os.remove(os.path.splitext(path)[0] + ".html")
                except OSError:
                    pass
        if all_pdf:
            shutil.rmtree(img_dir, ignore_errors=True)

    if "excel" not in formats:
        log(f"내보내기 완료: {len(rows)}개 → {out_dir}")
        return {"folder": out_dir, "files": files, "count": len(rows), "photos": len(img_jobs) if with_photos else 0}

    xlsx = os.path.join(out_dir, f"엑셀_{stamp}.xlsx")
    write_form_xlsx(xlsx, form_rows(entries, show_hidden), thumbs, show_doc_price)
    files.insert(0, xlsx)
    log(f"내보내기 완료: {len(rows)}개 → {out_dir}")
    return {"folder": out_dir, "files": files, "count": len(rows), "photos": len(img_jobs) if with_photos else 0}


# ---------------------------------------------------------------- 설정 (자동 갱신·공유 폴더)
SETTINGS_PATH = os.path.join(DATA_DIR, "app_settings.json")
TEAM_LAST_PATH = os.path.join(DATA_DIR, "team_last.json")
TEAM_FILE = "제품정리_팀설정.json"
AUTO_HOURS = 6
TEAM_LOCK = threading.Lock()
WIN = None                          # 프로그램 창 (폴더 고르기에 사용)
UPDATE = {"latest": None, "notes": ""}
TEAM_STATE = {"error": None, "rev": 0}


def read_settings():
    j = read_json(SETTINGS_PATH, {})
    return {"auto": j.get("auto", True) is not False, "team_dir": str(j.get("team_dir") or "")}


def settings_info():
    last = read_json(TEAM_LAST_PATH, {})
    return dict(read_settings(), version=VERSION, hours=AUTO_HOURS, latest=UPDATE["latest"], team_at=last.get("at"),
                team_by=last.get("by"), team_error=TEAM_STATE["error"], can_pick=WIN is not None)


def write_settings(b):
    j = read_settings()
    if "auto" in b:
        j["auto"] = bool(b["auto"])
    if "team_dir" in b:
        d = str(b["team_dir"] or "").strip().strip('"')
        if d and not os.path.isdir(d):
            raise ApiError("폴더를 찾을 수 없어요. 주소를 다시 확인해주세요.")
        j["team_dir"] = d
        TEAM_STATE["error"] = None
    write_json(SETTINGS_PATH, j)
    return settings_info()


# ---- 팀 설정: 검색 기준, 직접 추가한 제품, 세부정보(엑셀·직접 추가). 로그인 정보·서버 주소·연락처는 넣지 않음
def team_bundle():
    r = read_rules()
    return {"app": "caretoc-helper", "kind": "team", "at": datetime.now().strftime("%Y-%m-%d %H:%M:%S"), "by": read_contact()["name"],
            "rules": {"pct": r["pct"], "add": r["add"]}, "details": read_details(), "private": priv.data}


def clean_team(j):
    """받은 파일이 올바른지 확인하고 필요한 값만 남김"""
    bad = ApiError("팀 설정 파일이 아니거나 파일이 손상됐어요.")
    if not isinstance(j, dict) or j.get("app") != "caretoc-helper" or j.get("kind") != "team" or not j.get("at"):
        raise bad
    try:
        rules, pv = j.get("rules") or {}, j.get("private") or {}
        rows = []
        for r in pv.get("rows") or []:
            x = {k: (str(r[k]) if r.get(k) is not None else None) for k in ("sheet", "brand", "name", "pkg", "text", "form", "usage", "months")}
            x.update(row=int(r["row"]), pid=int(r["pid"]) if r.get("pid") else None, auto=bool(r.get("auto")),
                     checked=bool(r.get("checked")), doc_price=num_or_none(r.get("doc_price")),
                     cands=[{"id": int(q["id"]), "name": str(q["name"]), "score": float(q.get("score") or 0)} for q in r.get("cands") or []])
            rows.append(x)
        pct = num_or_none(rules.get("pct")) or STD_PCT
        return {"app": "caretoc-helper", "kind": "team", "at": str(j["at"])[:19], "by": str(j.get("by") or "")[:60],
                "rules": {"pct": pct if 1 <= pct <= 1000 else STD_PCT,
                          "add": {str(k): sorted({int(i) for i in v}) for k, v in (rules.get("add") or {}).items()}},
                "details": {str(int(k)): str(v)[:4000] for k, v in (j.get("details") or {}).items()},
                "private": {"source": pv.get("source") and str(pv["source"]), "imported": pv.get("imported") and str(pv["imported"]),
                            "rows": rows}}
    except (KeyError, TypeError, ValueError, AttributeError):
        raise bad


def apply_team(new):
    """팀 설정을 합침. 이 PC에서 직접 바꾼 내용은 덮어쓰지 않고, 팀에서 지운 내용은 여기서도 지움"""
    with TEAM_LOCK:
        new = clean_team(new)
        prev = read_json(TEAM_LAST_PATH, {})
        pd, pr = prev.get("details") or {}, prev.get("rules") or {}
        with DETAILS_LOCK:
            cur = read_details()
            for k in set(pd) | set(new["details"]):
                if cur.get(k) == pd.get(k):              # 여기서 손대지 않은 항목만 팀 내용으로
                    if k in new["details"]:
                        cur[k] = new["details"][k]
                    else:
                        cur.pop(k, None)
            write_json(DETAILS_PATH, cur)
        with RULES_LOCK:
            r = read_rules()
            if r["pct"] in (STD_PCT, pr.get("pct")):
                r["pct"] = new["rules"]["pct"]
            padd, nadd, add = pr.get("add") or {}, new["rules"]["add"], {}
            for t in set(r["add"]) | set(nadd):
                mine, was, team = (set(x.get(t, [])) for x in (r["add"], padd, nadd))
                ids = (mine - (was - team)) | (team - (was - mine))
                if ids:
                    add[t] = sorted(ids)
            write_json(RULES_PATH, {"pct": r["pct"], "add": add})
        with priv.lock:
            mine, theirs, before = priv.data, new["private"], prev.get("private") or {}
            newer = (mine.get("rows") and mine.get("imported") != before.get("imported")
                     and str(mine.get("imported") or "") > str(theirs.get("imported") or ""))
            if theirs["rows"] and not newer:
                if mine.get("imported") == theirs["imported"]:      # 같은 엑셀이면 여기서 직접 이어둔 제품은 유지
                    was = {r["row"]: (r.get("pid"), r.get("checked")) for r in before.get("rows") or []}
                    own = {r["row"]: r for r in mine.get("rows") or []}
                    for r in theirs["rows"]:
                        m = own.get(r["row"])
                        if m and m.get("checked") and was.get(r["row"], (None, False)) != (m.get("pid"), m.get("checked")):
                            r.update(pid=m.get("pid"), auto=m.get("auto"), checked=True)
                priv.data = theirs
                priv.save()
        write_json(TEAM_LAST_PATH, new)
        TEAM_STATE["rev"] += 1
        log(f"팀 설정 적용: {new['at']}")


def team_path():
    d = read_settings()["team_dir"]
    return os.path.join(d, TEAM_FILE) if d else None


def team_pull():
    """공유 폴더에 새 설정이 있으면 받음. 받았으면 True"""
    p = team_path()
    if not p:
        return False
    try:
        if not os.path.isdir(os.path.dirname(p)):
            raise ApiError("공유 폴더에 연결할 수 없어요.")
        if not os.path.exists(p):
            TEAM_STATE["error"] = None
            return False
        with open(p, encoding="utf-8") as f:
            j = json.load(f)
        if isinstance(j, dict) and j.get("at") == read_json(TEAM_LAST_PATH, {}).get("at"):
            TEAM_STATE["error"] = None
            return False
        apply_team(j)
        TEAM_STATE["error"] = None
        return True
    except ApiError as e:
        TEAM_STATE["error"] = str(e)
    except (OSError, ValueError) as e:
        TEAM_STATE["error"] = "공유 폴더의 팀 설정 파일을 읽지 못했어요."
        log("팀 설정 읽기 실패", e)
    return False


def team_push():
    p = team_path()
    if not p:
        raise ApiError("먼저 공유 폴더를 골라주세요.")
    team_pull()                                  # 다른 사람이 올린 내용을 먼저 합친 뒤 올림
    if TEAM_STATE["error"]:
        raise ApiError(TEAM_STATE["error"])
    b = clean_team(team_bundle())
    try:
        write_json(p, b)
    except OSError:
        raise ApiError("공유 폴더에 저장하지 못했어요. 쓰기 권한이 있는지 확인해주세요.")
    write_json(TEAM_LAST_PATH, b)
    log(f"팀 설정 올림: {b['at']}")
    return settings_info()


def check_update():
    try:
        req = urllib.request.Request(VERSION_URL, headers={"User-Agent": "ProductHelper"})
        with urllib.request.urlopen(req, timeout=15) as r:
            j = json.loads(r.read(20000).decode("utf-8"))
        v = str(j.get("version") or "")
        ver = lambda t: tuple(int(x) for x in t.split("."))
        if re.fullmatch(r"\d+(\.\d+){1,3}", v) and ver(v) > ver(VERSION):
            UPDATE.update(latest=v, notes=str(j.get("notes") or "")[:300])
        else:
            UPDATE.update(latest=None, notes="")
        return True
    except Exception as e:
        log("새 버전 확인 실패", e)
        return False


def background():
    """10분마다: 팀 설정 받기, 오래된 제품 정보 갱신. 6시간마다: 새 버전 확인"""
    next_try, next_update = 0, 0
    time.sleep(2)
    while True:
        try:
            team_pull()
            now = time.time()
            if now >= next_update:
                next_update = now + (6 * 3600 if check_update() else 1800)
            uid, pw, _, _ = read_config()
            age = data_age_hours()
            login_bad = str(store.error or "").startswith("로그인 실패")       # 틀린 비밀번호로 계속 시도하지 않음
            if ((read_settings()["auto"] or not store.items) and uid and pw and read_api_url() and not store.loading
                    and not login_bad and now >= next_try and (age is None or age >= AUTO_HOURS)):
                next_try = now + 3600
                log("자동 갱신 시작")
                store.refresh_async()
        except Exception:
            log("백그라운드 오류", traceback.format_exc())
        time.sleep(600)


UI_STATE = {"preview": False}      # 미리보기 창이 열려 있는지
PREVIEWS = {}


def make_preview(ids, kind, title, show_price, show_hidden=False, show_doc_price=False, contact=None):
    import docs_export
    title = (title or "").strip() or "제품 안내"
    with store.lock:
        entries = [store.items[i] for i in ids if i in store.items]
    if not entries:
        raise ApiError("선택한 제품이 없습니다.")
    pmap = priv.by_pid() if show_hidden else {}
    rows, prods = [], []
    for e in entries:
        r, ir, imgs, _ = build_rows(e, show_hidden, pmap.get(e["list"].get("product_id")))
        rows.append(r)
        prods.append({"row": r, "img": imgs[0] if imgs else None, "ings": ir})
    if kind == "excel":
        html_ = docs_export.excel_preview_html(form_rows(entries, show_hidden), show_doc_price)
    elif kind in docs_export.DOC_KINDS:
        if kind == "compare":
            if len(entries) < 2:
                raise ApiError("제품 비교표는 제품을 2개 이상 담아야 만들 수 있어요.")
            forms = {x["pid"]: x for x in form_rows(entries, show_hidden)}
            for e, p in zip(entries, prods):
                p["cmp"] = compare_info(e, forms[e["list"].get("product_id")], p["ings"])
        card = f"/card.png?v={int(os.path.getmtime(CARD_PATH))}" if contact and contact.get("card") else None
        html_ = docs_export.preview_html(kind, prods, title, show_price, contact, card)
    else:
        raise ApiError("알 수 없는 형식입니다.")
    PREVIEWS.clear()
    key = str(int(time.time() * 1000))
    PREVIEWS[key] = html_
    return key


# ---------------------------------------------------------------- 웹 서버
class Handler(BaseHTTPRequestHandler):
    def log_message(self, *a):
        pass

    def _send(self, code, body, ctype="application/json; charset=utf-8"):
        if isinstance(body, (dict, list)):
            body = json.dumps(body, ensure_ascii=False).encode("utf-8")
        elif isinstance(body, str):
            body = body.encode("utf-8")
        self.send_response(code)
        self.send_header("Content-Type", ctype)
        self.send_header("Content-Length", str(len(body)))
        self.send_header("Cache-Control", "no-store")
        self.end_headers()
        self.wfile.write(body)

    def _body(self):
        n = int(self.headers.get("Content-Length") or 0)
        return json.loads(self.rfile.read(n).decode("utf-8") or "{}") if n else {}

    def do_GET(self):
        p = urlparse(self.path).path
        if p in ("/", "/index.html"):
            with open(UI_PATH, encoding="utf-8") as f:
                return self._send(200, f.read(), "text/html; charset=utf-8")
        if p == "/icon.png":
            if os.path.exists(ICON_PNG):
                with open(ICON_PNG, "rb") as f:
                    return self._send(200, f.read(), "image/png")
            return self._send(404, {})
        if p == "/api/status":
            uid, pw, _, _ = read_config()
            ch = read_json(CHANGES_PATH, {})
            return self._send(200, {
                "loading": store.loading, "progress": store.progress, "error": store.error,
                "updated": store.updated, "count": len(store.items),
                "configured": bool(uid and pw and read_api_url()),
                "changes": {"at": ch.get("at"), "count": len(ch.get("items") or [])},
                "update": UPDATE["latest"] and dict(UPDATE), "team_rev": TEAM_STATE["rev"],
            })
        if p == "/preview":
            key = (parse_qs(urlparse(self.path).query).get("k") or [""])[0]
            if key in PREVIEWS:
                return self._send(200, PREVIEWS[key], "text/html; charset=utf-8")
            return self._send(404, "미리보기가 만료됐어요. 다시 눌러주세요.", "text/plain; charset=utf-8")
        if p == "/api/account":
            uid, pw, _, _ = read_config()
            return self._send(200, {"id": uid, "has_password": bool(pw), "api_url": read_api_url()})   # 비밀번호는 화면에 보내지 않음
        if p == "/api/products":
            return self._send(200, store.summaries())
        if p == "/api/rules":
            UI_STATE["preview"] = False            # 화면이 새로 열리면 초기화
            return self._send(200, read_rules())
        if p == "/api/detail":
            try:
                return self._send(200, detail_info(int((parse_qs(urlparse(self.path).query).get("id") or ["0"])[0])))
            except (ApiError, ValueError) as ex:
                return self._send(400, {"error": str(ex)})
        if p == "/api/changes":
            return self._send(200, read_json(CHANGES_PATH, {}))
        if p == "/api/contact":
            return self._send(200, read_contact())
        if p == "/api/settings":
            return self._send(200, settings_info())
        if p == "/card.png":
            if os.path.exists(CARD_PATH):
                with open(CARD_PATH, "rb") as f:
                    return self._send(200, f.read(), "image/png")
            return self._send(404, {})
        if p == "/api/private":
            return self._send(200, priv.state())
        if p == "/api/ping":
            return self._send(200, {"app": "caretoc-helper", "version": VERSION})
        return self._send(404, {"error": "not found"})

    def do_POST(self):
        p = urlparse(self.path).path
        try:
            if p == "/api/refresh":
                started = store.refresh_async()
                return self._send(200, {"started": started})
            if p == "/api/export":
                b = self._body()
                ids = [int(x) for x in b.get("ids") or []]
                res = export(ids, bool(b.get("photos", True)), b.get("formats") or ["excel"],
                             b.get("title") or "", bool(b.get("price", True)), bool(b.get("hidden", False)),
                                   bool(b.get("doc_price", False)), doc_contact(b))
                return self._send(200, res)
            if p == "/api/private/import":
                n = int(self.headers.get("Content-Length") or 0)
                if not n or n > 60 * 1024 * 1024:
                    return self._send(400, {"error": "파일이 비어 있거나 너무 커요."})
                raw = self.rfile.read(n)
                fname = (parse_qs(urlparse(self.path).query).get("name") or ["엑셀"])[0]
                priv.import_xlsx(os.path.basename(fname), raw)
                return self._send(200, priv.state())
            if p in ("/api/contact/card", "/api/team/import"):
                n = int(self.headers.get("Content-Length") or 0)
                if not n or n > 30 * 1024 * 1024:
                    return self._send(400, {"error": "파일이 비어 있거나 너무 커요."})
                raw = self.rfile.read(n)
                if p == "/api/contact/card":
                    return self._send(200, save_card(raw))
                try:
                    j = json.loads(raw.decode("utf-8-sig"))
                except ValueError:
                    raise ApiError("팀 설정 파일이 아니거나 파일이 손상됐어요.")
                apply_team(j)
                return self._send(200, settings_info())
            if p == "/api/contact/nocard":
                if os.path.exists(CARD_PATH):
                    os.remove(CARD_PATH)
                return self._send(200, read_contact())
            if p == "/api/contact":
                return self._send(200, write_contact(self._body()))
            if p == "/api/check":
                b = self._body()
                return self._send(200, check_export([int(x) for x in b.get("ids") or []], b.get("formats") or [], bool(b.get("hidden")),
                                                    bool(b.get("doc_price")), bool(b.get("contact"))))
            if p == "/api/settings":
                return self._send(200, write_settings(self._body()))
            if p == "/api/team/pick":
                if WIN is None:
                    raise ApiError("폴더 주소를 직접 적어주세요.")
                import webview
                got = WIN.create_file_dialog(webview.FOLDER_DIALOG)
                return self._send(200, write_settings({"team_dir": got if isinstance(got, str) else got[0]}) if got else settings_info())
            if p == "/api/team/push":
                return self._send(200, team_push())
            if p == "/api/team/pull":
                got = team_pull()
                if TEAM_STATE["error"]:
                    raise ApiError(TEAM_STATE["error"])
                return self._send(200, dict(settings_info(), got=got))
            if p == "/api/team/file":
                path = os.path.join(OUTPUT_DIR, "팀설정", TEAM_FILE)
                write_json(path, clean_team(team_bundle()))
                os.startfile(os.path.dirname(path))
                return self._send(200, {"ok": True})
            if p == "/api/update/check":
                if not check_update():
                    raise ApiError("새 버전을 확인하지 못했어요. 잠시 후 다시 해주세요.")
                return self._send(200, settings_info())
            if p == "/api/update/open":
                webbrowser.open(DOWNLOAD_URL)
                return self._send(200, {"ok": True})
            if p == "/api/private/link":
                priv.link({str(k): v for k, v in (self._body().get("links") or {}).items()})
                return self._send(200, priv.state())
            if p == "/api/rules":
                return self._send(200, write_rules(self._body()))
            if p == "/api/page":             # 화면이 열리고 닫힌 것을 알려줌 (브라우저로 열렸을 때 종료용)
                b = self._body()
                page_event(str(b.get("id") or ""), bool(b.get("open")))
                return self._send(200, {"ok": True})
            if p == "/api/show":             # 이미 켜져 있는데 또 실행했을 때
                show_again()
                return self._send(200, {"ok": True})
            if p == "/api/ui":
                UI_STATE["preview"] = bool(self._body().get("preview"))
                return self._send(200, {"ok": True})
            if p == "/api/detail":
                b = self._body()
                return self._send(200, write_detail(int(b.get("id") or 0), b.get("text")))
            if p == "/api/private/clear":
                priv.clear()
                return self._send(200, priv.state())
            if p == "/api/open":
                b = self._body()
                target = BASE_DIR if b.get("path") == "." else b.get("path") or OUTPUT_DIR
                target = os.path.abspath(target)
                if not target.startswith(os.path.abspath(BASE_DIR)):
                    return self._send(400, {"error": "허용되지 않은 경로"})
                os.makedirs(OUTPUT_DIR, exist_ok=True)
                os.startfile(target)
                return self._send(200, {"ok": True})
            if p == "/api/preview":
                b = self._body()
                key = make_preview([int(x) for x in b.get("ids") or []], b.get("kind") or "",
                                   b.get("title") or "", bool(b.get("price", True)), bool(b.get("hidden", False)),
                                   bool(b.get("doc_price", False)), doc_contact(b))
                return self._send(200, {"url": f"/preview?k={key}"})
            if p == "/api/account":
                b = self._body()
                uid = (b.get("id") or "").strip()
                pw = b.get("password") or ""
                if not pw:                       # 비밀번호를 비워두면 기존 비밀번호 유지
                    _, pw, _, _ = read_config()
                if not uid or not pw:
                    return self._send(400, {"error": "아이디와 비밀번호를 입력해주세요."})
                api_url = (b.get("api_url") or "").strip().rstrip("/") or read_api_url()
                if not api_url:
                    return self._send(400, {"error": "서버 주소를 입력해주세요."})
                if not re.match(r"^https?://[^\s]+$", api_url):
                    return self._send(400, {"error": "서버 주소는 https:// 로 시작해야 해요."})
                if "\n" in uid or "\n" in pw:
                    return self._send(400, {"error": "줄바꿈은 입력할 수 없어요."})
                with client.lock:
                    client.base = api_url
                    try:
                        client.login(uid, pw)    # 실패하면 ApiError → 저장하지 않음
                    finally:
                        client.base = None
                write_login(uid, pw, api_url)
                started = store.refresh_async() if b.get("refresh") else False
                return self._send(200, {"ok": True, "refreshing": started})
            if p == "/api/config":
                os.startfile(CONFIG_PATH)
                return self._send(200, {"ok": True})
            if p == "/api/quit":
                self._send(200, {"ok": True})
                threading.Thread(target=lambda: (time.sleep(0.3), os._exit(0)), daemon=True).start()
                return
        except ApiError as e:
            return self._send(400, {"error": str(e)})
        except Exception as e:
            log("오류", traceback.format_exc())
            return self._send(500, {"error": f"오류가 발생했습니다: {e}"})
        return self._send(404, {"error": "not found"})


def already_running(port):
    try:
        with urllib.request.urlopen(f"http://127.0.0.1:{port}/api/ping", timeout=1.5) as r:
            return json.loads(r.read()).get("app") == "caretoc-helper"
    except Exception:
        return False


def msgbox(text, ask=False):
    """안내 창. ask=True 면 예/아니요를 묻고 '예'일 때 True"""
    try:
        import ctypes
        return ctypes.windll.user32.MessageBoxW(None, text, APP_TITLE, 0x10000 | (0x24 if ask else 0x40)) == 6
    except Exception:
        log(text)
        return False


# ---- 프로그램 창을 못 띄우는 PC: Edge 를 프로그램처럼 생긴 창으로 열고, 그 창을 닫으면 종료
PAGES = {"on": False, "open": set(), "empty": 0.0}
PAGES_LOCK = threading.Lock()


def page_event(pid, opened):
    with PAGES_LOCK:
        (PAGES["open"].add if opened else PAGES["open"].discard)(pid)
        PAGES["empty"] = 0.0 if PAGES["open"] else time.time()


def pages_closed(wait=6):
    """열려 있던 화면이 모두 닫힌 지 wait 초가 지났는지 (새로고침은 바로 다시 열리므로 제외됨)"""
    with PAGES_LOCK:
        return bool(not PAGES["open"] and PAGES["empty"] and time.time() - PAGES["empty"] > wait)


def open_page():
    import subprocess
    import docs_export
    url = f"http://127.0.0.1:{read_config()[2]}/"
    try:
        subprocess.Popen([docs_export.find_edge(), f"--app={url}", "--window-size=1320,900"])
    except Exception:
        webbrowser.open(url)


def browser_mode():
    PAGES["on"] = True
    open_page()
    while not pages_closed():
        time.sleep(1)
    log("화면이 닫혀서 종료합니다")


def show_again():
    if PAGES["on"] or WIN is None:
        return open_page()
    WIN.restore()
    WIN.show()
    WIN.on_top = True                    # 다른 창 뒤에 있으면 앞으로 가져옴
    WIN.on_top = False


def post_local(port, path):
    req = urllib.request.Request(f"http://127.0.0.1:{port}{path}", data=b"{}", headers={"Content-Type": "application/json"})
    with urllib.request.urlopen(req, timeout=5) as r:
        return r.status == 200


def hand_over(port):
    """이미 켜져 있으면 그 화면을 보여줌. 새로 시작해도 되면 True"""
    try:
        if post_local(port, "/api/show"):
            return False
    except Exception:
        pass                             # 1.1.0 이하는 이 기능이 없음
    if not msgbox("제품 정리 도우미가 이미 켜져 있는데 화면을 불러올 수 없어요.\n켜져 있는 것을 끄고 새로 열까요?", ask=True):
        return False
    try:
        post_local(port, "/api/quit")
    except Exception:
        pass
    for _ in range(20):
        if not already_running(port):
            return True
        time.sleep(0.3)
    msgbox("켜져 있는 프로그램을 끄지 못했어요. 컴퓨터를 다시 시작한 뒤 열어주세요.")
    return False


SHORTCUT_PATH = os.path.join(DATA_DIR, "shortcut.json")


def make_shortcut(exe, desktop=None):
    """바탕화면 바로가기를 만듦. 이 위치에서 한 번 만들었으면 다시 만들지 않음 (지운 바로가기가 되살아나지 않게)"""
    import subprocess
    import tempfile
    if read_json(SHORTCUT_PATH, {}).get("exe") == exe:
        return False
    temps = [tempfile.gettempdir(), os.path.expandvars(r"%LOCALAPPDATA%\Temp"), os.path.expandvars(r"%TEMP%")]
    if any(os.path.normcase(os.path.realpath(exe)).startswith(os.path.normcase(os.path.realpath(t)) + os.sep) for t in temps):
        return False                     # 압축을 풀지 않고 임시 폴더에서 연 경우
    ps = ("$ErrorActionPreference='Stop'; $d=$env:PH_DESKTOP; if(-not $d){$d=[Environment]::GetFolderPath('Desktop')}; "
          "$s=(New-Object -ComObject WScript.Shell).CreateShortcut((Join-Path $d ($env:PH_NAME+'.lnk'))); "
          "$s.TargetPath=$env:PH_EXE; $s.WorkingDirectory=(Split-Path -Parent $env:PH_EXE); $s.IconLocation=$env:PH_EXE+',0'; $s.Save()")
    try:
        r = subprocess.run(["powershell.exe", "-NoProfile", "-NonInteractive", "-Command", ps], timeout=60,
                           env=dict(os.environ, PH_EXE=exe, PH_NAME=APP_TITLE, PH_DESKTOP=desktop or ""),
                           stdin=subprocess.DEVNULL, stdout=subprocess.DEVNULL, stderr=subprocess.DEVNULL,
                           creationflags=getattr(subprocess, "CREATE_NO_WINDOW", 0))
        if r.returncode:
            raise OSError(f"코드 {r.returncode}")
        write_json(SHORTCUT_PATH, {"exe": exe})
        log("바탕화면 바로가기를 만들었습니다")
        return True
    except Exception as e:
        log("바로가기 만들기 실패", e)
        return False


def main():
    global WIN
    _, _, port, _ = read_config()
    url = f"http://127.0.0.1:{port}/"
    if already_running(port) and not hand_over(port):
        return
    try:
        server = ThreadingHTTPServer(("127.0.0.1", port), Handler)
    except OSError:
        msgbox(f"{port} 포트를 사용할 수 없어요.\nconfig.ini 에서 port 값을 다른 숫자로 바꿔주세요.")
        return
    log("시작:", url)
    if FROZEN:
        threading.Thread(target=make_shortcut, args=(sys.executable,), daemon=True).start()
    threading.Thread(target=background, daemon=True).start()      # 자동 갱신·팀 설정·새 버전 확인

    if "--server" in sys.argv:          # 창 없이 서버만 (테스트용)
        server.serve_forever()
        return

    threading.Thread(target=server.serve_forever, daemon=True).start()
    try:
        import webview
    except ImportError:
        return browser_mode()           # 창 라이브러리가 없으면 브라우저로
    try:
        win = webview.create_window(APP_TITLE, url, width=1320, height=900, min_size=(900, 620))

        def on_closing():
            # 미리보기가 열려 있으면 프로그램 대신 미리보기만 닫음 (한 번 더 누르면 종료)
            if UI_STATE["preview"]:
                UI_STATE["preview"] = False
                threading.Thread(target=lambda: win.evaluate_js("closePv()"), daemon=True).start()
                return False

        win.events.closing += on_closing
        WIN = win
        webview.start(private_mode=False, storage_path=os.path.join(DATA_DIR, "webview"),
                      icon=ICON_ICO if os.path.exists(ICON_ICO) else None)
    except Exception:
        log("창 열기 실패, 브라우저로 엽니다", traceback.format_exc())
        WIN = None
        browser_mode()
    os._exit(0)                          # 창을 닫으면 프로그램 종료


if __name__ == "__main__":
    try:
        main()
    except Exception:
        log("치명적 오류", traceback.format_exc())
        msgbox("프로그램 실행 중 오류가 발생했어요.\n" + LOG_PATH + " 파일을 확인해주세요.")
