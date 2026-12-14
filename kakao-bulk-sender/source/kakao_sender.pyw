# -*- coding: utf-8 -*-
"""카톡 단체발송 - 수신 동의한 친구에게 문구와 사진을 보내요."""
import csv
import ctypes
import datetime
import json
import os
import queue
import random
import sys
import threading
import time
import tkinter as tk
import tkinter.font as tkfont
from tkinter import filedialog, messagebox, simpledialog, ttk

from openpyxl import load_workbook
from PIL import Image, ImageTk

try:  # 드래그 앤 드롭 (없어도 프로그램은 동작)
    from tkinterdnd2 import DND_FILES, TkinterDnD
except Exception:
    TkinterDnD = None
    DND_FILES = None

IMAGE_EXTS = (".jpg", ".jpeg", ".png", ".bmp", ".gif", ".webp")
LIST_EXTS = (".csv", ".xlsx", ".xlsm")

FROZEN = getattr(sys, "frozen", False)  # exe로 실행 중인지
if FROZEN:
    APP_DIR = os.path.dirname(sys.executable)          # 설정·기록은 exe 옆에
    RES_DIR = getattr(sys, "_MEIPASS", APP_DIR)        # 아이콘 등 묶인 파일
else:
    APP_DIR = RES_DIR = os.path.dirname(os.path.abspath(__file__))
sys.path.insert(0, APP_DIR)
from kakao_engine import Kakao, KakaoError, KakaoNotFound, image_to_dib, keep_pc_awake  # noqa: E402

SETTINGS_PATH = os.path.join(APP_DIR, "settings.json")
LOG_PATH = os.path.join(APP_DIR, "발송기록.csv")
ICON_PATH = os.path.join(RES_DIR, "icon.ico")

try:
    ctypes.windll.shcore.SetProcessDpiAwareness(1)
except Exception:
    pass

# ------------------------------------------------------------------ 디자인
BG = "#F2F4F6"
CARD = "#FFFFFF"
BLUE = "#3182F6"
BLUE_HOVER = "#1B64DA"
BLUE_LIGHT = "#E8F3FF"
BLUE_LIGHT_HOVER = "#D6E8FF"
TEXT = "#191F28"
SUB = "#4E5968"
GRAY = "#8B95A1"
FIELD = "#F2F4F6"
LINE = "#E5E8EB"
RED = "#F04452"
GREEN = "#03B26C"
ORANGE = "#FE9800"


def pick_font():
    fams = set(tkfont.families())
    for f in ("Pretendard", "Pretendard Variable", "SUIT", "Malgun Gothic", "맑은 고딕"):
        if f in fams:
            return f
    return "TkDefaultFont"


def round_rect(c, x1, y1, x2, y2, r, **kw):
    r = min(r, (x2 - x1) / 2, (y2 - y1) / 2)
    pts = [x1 + r, y1, x2 - r, y1, x2, y1, x2, y1 + r, x2, y2 - r, x2, y2,
           x2 - r, y2, x1 + r, y2, x1, y2, x1, y2 - r, x1, y1 + r, x1, y1]
    return c.create_polygon(pts, smooth=True, splinesteps=24, **kw)


class Card(tk.Canvas):
    """둥근 흰색 카드."""

    def __init__(self, parent, pad=24, radius=20, bg=BG):
        super().__init__(parent, bg=bg, highlightthickness=0, bd=0, height=10)
        self.pad = pad
        self.radius = radius
        self.inner = tk.Frame(self, bg=CARD)
        self._win = self.create_window(pad, pad, window=self.inner, anchor="nw")
        self.inner.bind("<Configure>", self._redraw)
        self.bind("<Configure>", self._redraw)

    def _redraw(self, _=None):
        w = self.winfo_width()
        h = self.inner.winfo_reqheight() + self.pad * 2
        if int(float(self.cget("height"))) != h:
            self.config(height=h)
        self.itemconfig(self._win, width=max(w - self.pad * 2, 1))
        self.delete("bg")
        round_rect(self, 0, 0, w, h, self.radius, fill=CARD, outline=CARD, tags="bg")
        self.tag_lower("bg")


class RButton(tk.Canvas):
    """둥근 버튼. kind = primary | secondary | ghost | danger"""
    STYLES = {
        "primary": (BLUE, BLUE_HOVER, "#FFFFFF"),
        "secondary": (BLUE_LIGHT, BLUE_LIGHT_HOVER, BLUE),
        "ghost": (FIELD, LINE, SUB),
        "danger": ("#FFEEEE", "#FFDCDC", RED),
    }

    def __init__(self, parent, text, command, kind="primary", height=56, width=None,
                 font=None, bg=CARD, radius=16):
        super().__init__(parent, bg=bg, highlightthickness=0, bd=0, height=height,
                         cursor="hand2")
        if width:
            self.config(width=width)
        self.text, self.command, self.kind = text, command, kind
        self.font, self.radius = font, radius
        self.enabled = True
        self.hover = False
        self.bind("<Configure>", lambda e: self.draw())
        self.bind("<Enter>", lambda e: self._set_hover(True))
        self.bind("<Leave>", lambda e: self._set_hover(False))
        self.bind("<ButtonRelease-1>", self._click)

    def _set_hover(self, v):
        self.hover = v
        self.draw()

    def _click(self, _):
        if self.enabled and self.command:
            self.command()

    def configure_button(self, text=None, kind=None, enabled=None):
        if text is not None:
            self.text = text
        if kind is not None:
            self.kind = kind
        if enabled is not None:
            self.enabled = enabled
            self.config(cursor="hand2" if enabled else "arrow")
        self.draw()

    def draw(self):
        self.delete("all")
        w, h = self.winfo_width(), self.winfo_height()
        base, hover, fg = self.STYLES[self.kind]
        fill = hover if (self.hover and self.enabled) else base
        if not self.enabled:
            fill, fg = LINE, "#B0B8C1"
        round_rect(self, 0, 0, w, h, self.radius, fill=fill, outline=fill)
        self.create_text(w / 2, h / 2, text=self.text, fill=fg, font=self.font)


class ProgressBar(tk.Canvas):
    def __init__(self, parent, height=10):
        super().__init__(parent, bg=CARD, highlightthickness=0, bd=0, height=height)
        self.value = 0.0
        self.bind("<Configure>", lambda e: self.draw())

    def set(self, v):
        self.value = max(0.0, min(1.0, v))
        self.draw()

    def draw(self):
        self.delete("all")
        w, h = self.winfo_width(), self.winfo_height()
        round_rect(self, 0, 0, w, h, h / 2, fill=FIELD, outline=FIELD)
        if self.value > 0:
            fw = max(h, w * self.value)
            round_rect(self, 0, 0, fw, h, h / 2, fill=BLUE, outline=BLUE)


# ------------------------------------------------------------------ 받는 사람 선택 창
def make_checkbox(on, size=22):
    from PIL import ImageDraw
    k = 4
    S = size * k
    img = Image.new("RGBA", (S, S), (0, 0, 0, 0))
    d = ImageDraw.Draw(img)
    m = 2 * k
    if on:
        d.rounded_rectangle([m, m, S - m, S - m], radius=6 * k, fill=BLUE)
        d.line([(S * 0.28, S * 0.52), (S * 0.44, S * 0.67), (S * 0.73, S * 0.36)],
               fill="#FFFFFF", width=int(2.6 * k), joint="curve")
    else:
        d.rounded_rectangle([m, m, S - m, S - m], radius=6 * k, fill="#FFFFFF",
                            outline="#C9CFD6", width=int(1.6 * k))
    return ImageTk.PhotoImage(img.resize((size, size), Image.LANCZOS))


class RecipientPicker:
    FILTERS = (("전체", None), ("미발송", "미발송"), ("못 찾음", "못 찾음"), ("실패", "실패"), ("보냄", "성공"))
    ON, OFF = "☑", "☐"

    def __init__(self, app):
        self.app = app
        f = app.f
        self.names = app.names
        self.checked = set(app.selected)
        smap = app._status_map()
        self.status = {n: smap.get(n) or "미발송" for n in self.names}
        self.filter = None
        self.visible = []
        self.resend = app.resend

        w = self.win = tk.Toplevel(app.root)
        w.title("받는 사람 선택")
        w.configure(bg=BG)
        w.geometry("880x780")
        w.minsize(720, 600)
        self.img_on, self.img_off = make_checkbox(True), make_checkbox(False)
        w.transient(app.root)
        if os.path.exists(ICON_PATH):
            try:
                w.iconbitmap(ICON_PATH)
            except Exception:
                pass

        wrap = tk.Frame(w, bg=BG)
        wrap.pack(fill="both", expand=True, padx=28, pady=22)
        tk.Label(wrap, text="받는 사람 선택", bg=BG, fg=TEXT, font=f(20, True)).pack(anchor="w")
        self.lbl_sub = tk.Label(wrap, text="", bg=BG, fg=GRAY, font=f(10))
        self.lbl_sub.pack(anchor="w", pady=(4, 14))

        # 하단
        bottom = tk.Frame(wrap, bg=BG)
        bottom.pack(side="bottom", fill="x", pady=(16, 0))
        bottom.columnconfigure(0, weight=1, uniform="p")
        bottom.columnconfigure(1, weight=2, uniform="p")
        RButton(bottom, "취소", w.destroy, "ghost", height=52, font=f(13, True), bg=BG).grid(
            row=0, column=0, sticky="ew", padx=(0, 8))
        self.btn_ok = RButton(bottom, "선택 완료", self.done, "primary", height=52, font=f(13, True), bg=BG)
        self.btn_ok.grid(row=0, column=1, sticky="ew")

        card = tk.Frame(wrap, bg=CARD)
        card.pack(fill="both", expand=True)
        inner = tk.Frame(card, bg=CARD)
        inner.pack(fill="both", expand=True, padx=20, pady=18)

        # 검색
        sbox = tk.Frame(inner, bg=FIELD)
        sbox.pack(fill="x")
        tk.Label(sbox, text="🔍", bg=FIELD, fg=GRAY, font=f(11)).pack(side="left", padx=(12, 0))
        self.var_q = tk.StringVar()
        ent = tk.Entry(sbox, textvariable=self.var_q, relief="flat", bd=0, bg=FIELD, fg=TEXT,
                       font=f(12), insertbackground=BLUE)
        ent.pack(side="left", fill="x", expand=True, padx=10, pady=10)
        self.var_q.trace_add("write", lambda *a: self.refresh())
        ent.focus_set()

        # 상태 필터
        chips = tk.Frame(inner, bg=CARD)
        chips.pack(fill="x", pady=(12, 0))
        self.chip_btns = {}
        for label, key in self.FILTERS:
            cnt = len(self.names) if key is None else sum(1 for n in self.names if self.status[n] == key)
            b = RButton(chips, f"{label} {cnt:,}", lambda k=key: self.set_filter(k),
                        "secondary" if key is None else "ghost", height=34,
                        width=max(84, 22 + 11 * len(f"{label} {cnt:,}")), font=f(10, True), radius=17)
            b.pack(side="left", padx=(0, 6))
            self.chip_btns[key] = b

        # 일괄 선택
        bar = tk.Frame(inner, bg=CARD)
        bar.pack(fill="x", pady=(12, 8))
        RButton(bar, "전체 선택", self.check_visible, "secondary", height=36, width=104,
                font=f(10, True), radius=12).pack(side="left")
        RButton(bar, "전체 해제", self.uncheck_visible, "ghost", height=36, width=104,
                font=f(10, True), radius=12).pack(side="left", padx=(6, 0))
        self.lbl_sel = tk.Label(bar, text="", bg=CARD, fg=BLUE, font=f(12, True))
        self.lbl_sel.pack(side="right")
        rs = tk.Frame(inner, bg=FIELD, cursor="hand2")
        rs.pack(fill="x", pady=(0, 10))
        self.rs_icon = tk.Label(rs, bg=FIELD, cursor="hand2")
        self.rs_icon.pack(side="left", padx=(12, 8), pady=10)
        rs_txt = tk.Frame(rs, bg=FIELD, cursor="hand2")
        rs_txt.pack(side="left", fill="x", expand=True, pady=8)
        l1 = tk.Label(rs_txt, text="이미 보낸 사람에게도 다시 보내기", bg=FIELD, fg=TEXT,
                      font=f(11, True), cursor="hand2", anchor="w")
        l1.pack(anchor="w")
        l2 = tk.Label(rs_txt, text="체크한 사람은 '보냄' 상태여도 다시 보내요 · 다른 사람의 기록은 그대로 둬요 · "
                                   "켠 뒤 중간에 멈춰도 이어서 보낼 때 두 번 가지 않아요",
                      bg=FIELD, fg=GRAY, font=f(9), cursor="hand2", anchor="w")
        l2.pack(anchor="w")
        for wdg in (rs, self.rs_icon, rs_txt, l1, l2):
            wdg.bind("<Button-1>", lambda e: self.toggle_resend())
        tk.Label(inner, text="줄을 누르면 체크/해제돼요 · Shift나 Ctrl로 여러 줄을 고른 뒤 스페이스바를 누르면 한 번에 바뀌어요",
                 bg=CARD, fg=GRAY, font=f(9)).pack(anchor="w", pady=(0, 6))

        # 목록
        st = ttk.Style(w)
        try:
            st.theme_use("clam")
        except Exception:
            pass
        st.configure("Pick.Treeview", background=CARD, fieldbackground=CARD, foreground=TEXT,
                     rowheight=34, borderwidth=0, font=f(11))
        st.configure("Pick.Treeview.Heading", background=FIELD, foreground=SUB, font=f(10, True),
                     borderwidth=0, relief="flat", padding=(6, 6))
        st.map("Pick.Treeview", background=[("selected", BLUE_LIGHT)], foreground=[("selected", TEXT)])
        st.map("Pick.Treeview.Heading", background=[("active", LINE)])
        st.layout("Pick.Treeview", [("Treeview.treearea", {"sticky": "nswe"})])
        st.configure("Pick.Vertical.TScrollbar", background=LINE, troughcolor=CARD, borderwidth=0,
                     arrowsize=0, relief="flat")

        lf = tk.Frame(inner, bg=CARD)
        lf.pack(fill="both", expand=True)
        cols = ("no", "name", "target", "st")
        self.tree = ttk.Treeview(lf, columns=cols, show="tree headings", style="Pick.Treeview",
                                 selectmode="extended", height=8)
        self.tree.column("#0", width=52, minwidth=52, stretch=False, anchor="center")
        self.tree.heading("#0", image=self.img_on, anchor="center")
        for c, t, wdt, anc in (("no", "번호", 60, "center"),
                               ("name", "거래처명", 150, "w"), ("target", "카톡 이름(대화방 제목)", 330, "w"),
                               ("st", "상태", 90, "center")):
            self.tree.heading(c, text=t, anchor=anc)
            self.tree.column(c, width=wdt, anchor=anc, stretch=(c == "target"))
        self.tree.tag_configure("off", foreground=GRAY)
        self.tree.tag_configure("성공", foreground=GREEN)
        self.tree.tag_configure("실패", foreground=RED)
        self.tree.tag_configure("못 찾음", foreground=ORANGE)
        sb = ttk.Scrollbar(lf, orient="vertical", command=self.tree.yview, style="Pick.Vertical.TScrollbar")
        self.tree.configure(yscrollcommand=sb.set)
        self.tree.pack(side="left", fill="both", expand=True)
        sb.pack(side="right", fill="y")
        self.tree.bind("<ButtonRelease-1>", self._on_click)
        self.tree.bind("<space>", self._on_space)

        self._draw_resend()
        self.refresh()
        w.grab_set()

    # 목록 그리기 -----------------------------------------------------------
    def refresh(self):
        q = self.var_q.get().strip().lower()
        self.tree.delete(*self.tree.get_children())
        self.visible = []
        for i, n in enumerate(self.names):
            stt = self.status[n]
            if self.filter is not None and stt != self.filter:
                continue
            disp = self.app.display.get(n, n)
            if q and q not in n.lower() and q not in disp.lower():
                continue
            on = n in self.checked
            label = "보냄" if stt == "성공" else stt
            tags = (stt,) if stt != "미발송" else ()
            if not on:
                tags += ("off",)
            self.tree.insert("", "end", iid=str(i), text="", image=self.img_on if on else self.img_off,
                             values=(i + 1, disp, n, label), tags=tags)
            self.visible.append(n)
        self._update_count()

    def _update_count(self):
        n = len(self.checked)
        self.lbl_sel.config(text=f"{n:,}명 선택  /  전체 {len(self.names):,}명")
        if self.resend:
            send_n = n
        else:
            send_n = sum(1 for x in self.checked if self.status.get(x) != "성공")
        self.btn_ok.configure_button(text=f"선택 완료 · {send_n:,}명에게 보내요")
        vis_on = sum(1 for x in self.visible if x in self.checked)
        self.tree.heading("#0", image=self.img_on if self.visible and vis_on == len(self.visible) else self.img_off)

    def _set_row(self, iid, on):
        n = self.names[int(iid)]
        if on:
            self.checked.add(n)
        else:
            self.checked.discard(n)
        tags = tuple(t for t in self.tree.item(iid, "tags") if t != "off")
        if not on:
            tags += ("off",)
        self.tree.item(iid, image=self.img_on if on else self.img_off, tags=tags)

    # 동작 -----------------------------------------------------------------
    def toggle_resend(self):
        self.resend = not self.resend
        self._draw_resend()

    def _draw_resend(self):
        self.rs_icon.config(image=self.img_on if self.resend else self.img_off)
        self.lbl_sub.config(text="체크한 사람에게만 보내요 · " + (
            "이미 보낸 사람에게도 다시 보내요" if self.resend else "이미 보낸 사람은 체크해도 건너뛰어요"))
        self._update_count()

    def set_filter(self, key):
        self.filter = key
        for k, b in self.chip_btns.items():
            b.configure_button(kind="secondary" if k == key else "ghost")
        self.refresh()

    def check_visible(self):
        for iid in self.tree.get_children():
            self._set_row(iid, True)
        self._update_count()

    def uncheck_visible(self):
        for iid in self.tree.get_children():
            self._set_row(iid, False)
        self._update_count()

    def _on_click(self, e):
        region = self.tree.identify_region(e.x, e.y)
        if region == "heading":
            if self.tree.identify_column(e.x) == "#0":
                vis_on = sum(1 for x in self.visible if x in self.checked)
                (self.uncheck_visible if self.visible and vis_on == len(self.visible) else self.check_visible)()
            return
        if region not in ("cell", "tree") or e.state & 0x0005:  # Shift/Ctrl 누른 채 클릭은 여러 줄 고르기
            return
        iid = self.tree.identify_row(e.y)
        if iid:
            self._set_row(iid, self.names[int(iid)] not in self.checked)
            self._update_count()

    def _on_space(self, _):
        sel = self.tree.selection()
        if not sel:
            return "break"
        turn_on = any(self.names[int(i)] not in self.checked for i in sel)
        for iid in sel:
            self._set_row(iid, turn_on)
        self._update_count()
        return "break"

    def done(self):
        if not self.checked:
            messagebox.showwarning("확인해 주세요", "한 명 이상 선택해 주세요.", parent=self.win)
            return
        self.app.selected = set(self.checked)
        if self.resend and not self.app.resend:  # 켠 시점부터 새로 세요
            self.app.resend_since = datetime.datetime.now().strftime("%Y-%m-%d %H:%M:%S")
        if not self.resend:
            self.app.resend_since = None
        self.app.resend = self.resend
        self.app._refresh_counts()
        self.app._save_settings()
        n = len(self.checked)
        self.app._status(f"받는 사람 {n:,}명을 선택했어요")
        self.win.destroy()


# ------------------------------------------------------------------ 앱
class App:
    def __init__(self, root):
        self.root = root
        self.F = pick_font()
        self.q = queue.Queue()
        self.worker = None
        self.stop_evt = threading.Event()
        self.pause_evt = threading.Event()
        self.names = []
        self.display = {}
        self.selected = set()
        self.resend = False
        self.resend_since = None
        self.ok_n = self.fail_n = self.skip_n = 0
        self._wait_idle_on = True
        self.image_path = ""
        self.excel_path = ""
        self.thumb = None

        root.title("카톡 단체발송")
        root.configure(bg=BG)
        root.geometry("1000x790")
        root.minsize(940, 760)
        if os.path.exists(ICON_PATH):
            try:
                root.iconbitmap(ICON_PATH)
            except Exception:
                pass

        self._build()
        self._load_settings()
        self._setup_dnd()
        root.protocol("WM_DELETE_WINDOW", self._on_close)
        root.after(100, self._poll)

    # 글꼴
    def f(self, size, bold=False):
        return (self.F, size, "bold" if bold else "normal")

    # ---------------------------------------------------------- 화면 구성
    def _build(self):
        wrap = tk.Frame(self.root, bg=BG)
        wrap.pack(fill="both", expand=True, padx=28, pady=20)

        head = tk.Frame(wrap, bg=BG)
        head.pack(fill="x", pady=(0, 18))
        tk.Label(head, text="카톡 단체발송", bg=BG, fg=TEXT, font=self.f(22, True)).pack(anchor="w")
        tk.Label(head, text="수신에 동의한 친구들에게 문구와 사진을 한 명씩 보내요",
                 bg=BG, fg=GRAY, font=self.f(11)).pack(anchor="w", pady=(4, 0))

        cols = tk.Frame(wrap, bg=BG)
        cols.pack(fill="both", expand=True)
        cols.columnconfigure(0, weight=1, uniform="c")
        cols.columnconfigure(1, weight=1, uniform="c")
        left = tk.Frame(cols, bg=BG)
        right = tk.Frame(cols, bg=BG)
        left.grid(row=0, column=0, sticky="nsew", padx=(0, 10))
        right.grid(row=0, column=1, sticky="nsew", padx=(10, 0))

        # 1) 받는 사람
        c1 = Card(left)
        c1.pack(fill="x")
        b = c1.inner
        row = tk.Frame(b, bg=CARD)
        row.pack(fill="x")
        txt = tk.Frame(row, bg=CARD)
        txt.pack(side="left", fill="x", expand=True)
        tk.Label(txt, text="받는 사람", bg=CARD, fg=GRAY, font=self.f(11)).pack(anchor="w")
        self.lbl_count = tk.Label(txt, text="명단을 불러와 주세요", bg=CARD, fg=TEXT,
                                  font=self.f(18, True))
        self.lbl_count.pack(anchor="w", pady=(4, 0))
        self.lbl_excel = tk.Label(txt, text="엑셀/CSV · '대화방 제목'(또는 '이름') 열로 카톡에서 찾아요",
                                  bg=CARD, fg=GRAY, font=self.f(10), anchor="w", justify="left")
        self.lbl_excel.pack(anchor="w", pady=(4, 0))
        self.lbl_resend = tk.Label(txt, text="↻ 다시 보내기 켜짐 · 이미 보낸 사람에게도 보내요",
                                   bg=CARD, fg=ORANGE, font=self.f(10, True), anchor="w")
        side = tk.Frame(row, bg=CARD)
        side.pack(side="right", anchor="n")
        self.btn_excel = RButton(side, "명단 불러오기", self.choose_excel, "secondary",
                                 height=44, width=130, font=self.f(11, True), radius=12)
        self.btn_excel.pack()
        self.btn_pick = RButton(side, "받는 사람 선택", self.open_picker, "secondary",
                                height=40, width=130, font=self.f(10, True), radius=12)
        self.btn_pick.pack(pady=(6, 0))
        self.btn_export = RButton(side, "바탕화면에 저장", self.export_list, "ghost",
                                  height=36, width=130, font=self.f(10), radius=12)
        self.btn_export.pack(pady=(6, 0))

        # 2) 보낼 내용
        c2 = Card(left)
        c2.pack(fill="both", expand=True, pady=(16, 0))
        b = c2.inner
        tk.Label(b, text="보낼 내용", bg=CARD, fg=GRAY, font=self.f(11)).pack(anchor="w")
        tbox = tk.Frame(b, bg=FIELD)
        tbox.pack(fill="x", pady=(10, 0))
        self.txt_msg = tk.Text(tbox, height=5, wrap="word", bg=FIELD, fg=TEXT, relief="flat",
                               bd=0, font=self.f(12), insertbackground=BLUE,
                               padx=14, pady=12, undo=True)
        self.txt_msg.pack(fill="x")
        tk.Label(b, text="{이름} 이라고 쓰면 거래처명(받는 사람 이름)으로 바뀌어요",
                 bg=CARD, fg=GRAY, font=self.f(10)).pack(anchor="w", pady=(8, 0))

        prow = tk.Frame(b, bg=CARD)
        prow.pack(fill="x", pady=(16, 0))
        self.lbl_thumb = tk.Label(prow, bg=FIELD, width=8, height=4)
        self.lbl_thumb.pack(side="left")
        pt = tk.Frame(prow, bg=CARD)
        pt.pack(side="left", fill="x", expand=True, padx=(14, 0))
        tk.Label(pt, text="사진", bg=CARD, fg=TEXT, font=self.f(12, True)).pack(anchor="w")
        self.lbl_img = tk.Label(pt, text="선택 안 함 · 사진을 끌어다 놓아도 돼요", bg=CARD, fg=GRAY, font=self.f(10),
                                anchor="w")
        self.lbl_img.pack(anchor="w", pady=(2, 6))
        self.var_img_first = tk.BooleanVar(value=True)
        tk.Checkbutton(pt, text="사진을 문구보다 먼저 보내기", variable=self.var_img_first,
                       bg=CARD, fg=SUB, activebackground=CARD, selectcolor=CARD,
                       font=self.f(10), bd=0, highlightthickness=0).pack(anchor="w")
        pb = tk.Frame(prow, bg=CARD)
        pb.pack(side="right", anchor="n")
        RButton(pb, "사진 선택", self.choose_image, "secondary", height=40, width=96,
                font=self.f(10, True), radius=12).pack()
        RButton(pb, "빼기", self.clear_image, "ghost", height=34, width=96,
                font=self.f(10), radius=12).pack(pady=(6, 0))

        # 3) 발송 속도
        c3 = Card(right)
        c3.pack(fill="x")
        b = c3.inner
        tk.Label(b, text="발송 속도", bg=CARD, fg=GRAY, font=self.f(11)).pack(anchor="w")
        tk.Label(b, text="천천히 보낼수록 정지 위험이 줄어요", bg=CARD, fg=SUB,
                 font=self.f(10)).pack(anchor="w", pady=(2, 10))
        self.var_min = tk.StringVar(value="8")
        self.var_max = tk.StringVar(value="15")
        self.var_every = tk.StringVar(value="50")
        self.var_rest_min = tk.StringVar(value="3")
        self.var_rest_max = tk.StringVar(value="5")
        self.var_limit = tk.StringVar(value="500")
        self._speed_row(b, "한 명 보낼 때마다", [(self.var_min, ""), (self.var_max, "초 쉬기")], "~")
        self._speed_row(b, "", [(self.var_every, "명 보낼 때마다")], "")
        self._speed_row(b, "", [(self.var_rest_min, ""), (self.var_rest_max, "분 쉬기")], "~")
        self._speed_row(b, "한 번 실행에 최대", [(self.var_limit, "명까지 (0 = 제한 없음)")], "")
        self.var_wait_idle = tk.BooleanVar(value=True)
        tk.Checkbutton(b, text="PC 사용 중이면 잠깐 기다리기 (최대 8초, 넘으면 그냥 보내요)",
                       variable=self.var_wait_idle, bg=CARD, fg=SUB, activebackground=CARD,
                       selectcolor=CARD, font=self.f(10), bd=0, highlightthickness=0).pack(anchor="w", pady=(8, 0))

        # 4) 진행 상황
        c4 = Card(right)
        c4.pack(fill="both", expand=True, pady=(16, 0))
        b = c4.inner
        top = tk.Frame(b, bg=CARD)
        top.pack(fill="x")
        tk.Label(top, text="진행 상황", bg=CARD, fg=GRAY, font=self.f(11)).pack(side="left")
        lnk = tk.Label(top, text="기록 초기화", bg=CARD, fg=GRAY, font=self.f(10, False),
                       cursor="hand2")
        lnk.pack(side="right")
        lnk.bind("<Button-1>", lambda e: self.reset_log())
        self.lbl_prog = tk.Label(b, text="0 / 0명", bg=CARD, fg=TEXT, font=self.f(22, True))
        self.lbl_prog.pack(anchor="w", pady=(6, 10))
        self.bar = ProgressBar(b)
        self.bar.pack(fill="x")
        self.lbl_status = tk.Label(b, text="대기 중", bg=CARD, fg=SUB, font=self.f(11),
                                   anchor="w", justify="left")
        self.lbl_status.pack(anchor="w", fill="x", pady=(10, 0))
        stat = tk.Frame(b, bg=CARD)
        stat.pack(fill="x", pady=(6, 8))
        self.lbl_ok = tk.Label(stat, text="성공 0", bg=CARD, fg=GREEN, font=self.f(10, True))
        self.lbl_ok.pack(side="left")
        self.lbl_fail = tk.Label(stat, text="실패 0", bg=CARD, fg=RED, font=self.f(10, True))
        self.lbl_fail.pack(side="left", padx=(12, 0))
        self.lbl_skip = tk.Label(stat, text="못 찾음 0", bg=CARD, fg=ORANGE, font=self.f(10, True))
        self.lbl_skip.pack(side="left", padx=(12, 0))
        self.lbl_eta = tk.Label(stat, text="", bg=CARD, fg=GRAY, font=self.f(10))
        self.lbl_eta.pack(side="right")
        lb = tk.Frame(b, bg=FIELD)
        lb.pack(fill="both", expand=True)
        self.log = tk.Text(lb, height=5, bg=FIELD, fg=SUB, relief="flat", bd=0,
                           font=self.f(9), padx=12, pady=8, state="disabled", wrap="none")
        self.log.pack(fill="both", expand=True)
        self.log.tag_config("fail", foreground=RED)
        self.log.tag_config("ok", foreground=SUB)
        self.log.tag_config("skip", foreground=ORANGE)

        # 하단 버튼
        btns = tk.Frame(wrap, bg=BG)
        btns.pack(fill="x", pady=(18, 0))
        btns.columnconfigure(0, weight=1, uniform="b")
        btns.columnconfigure(1, weight=1, uniform="b")
        btns.columnconfigure(2, weight=2, uniform="b")
        self.btn_test = RButton(btns, "테스트 발송", self.test_send, "secondary",
                                font=self.f(13, True), bg=BG)
        self.btn_test.grid(row=0, column=0, sticky="ew", padx=(0, 8))
        self.btn_stop = RButton(btns, "중단", self.stop, "danger", font=self.f(13, True), bg=BG)
        self.btn_stop.grid(row=0, column=1, sticky="ew", padx=(0, 8))
        self.btn_stop.configure_button(enabled=False)
        self.btn_main = RButton(btns, "발송 시작", self.main_action, "primary",
                                font=self.f(14, True), bg=BG)
        self.btn_main.grid(row=0, column=2, sticky="ew")

    def _speed_row(self, parent, label, fields, sep):
        r = tk.Frame(parent, bg=CARD)
        r.pack(fill="x", pady=4)
        tk.Label(r, text=label, bg=CARD, fg=TEXT, font=self.f(11), width=14,
                 anchor="w").pack(side="left")
        for i, (var, suffix) in enumerate(fields):
            if i and sep:
                tk.Label(r, text=sep, bg=CARD, fg=GRAY, font=self.f(11)).pack(side="left", padx=4)
            box = tk.Frame(r, bg=FIELD)
            box.pack(side="left")
            tk.Entry(box, textvariable=var, width=5, justify="center", relief="flat", bd=0,
                     bg=FIELD, fg=TEXT, font=self.f(12, True),
                     insertbackground=BLUE).pack(padx=8, pady=6)
            if suffix:
                tk.Label(r, text=suffix, bg=CARD, fg=SUB, font=self.f(11)).pack(side="left", padx=(8, 0))

    # ---------------------------------------------------------- 설정 저장
    def _load_settings(self):
        try:
            with open(SETTINGS_PATH, encoding="utf-8") as fp:
                s = json.load(fp)
        except Exception:
            return
        self.txt_msg.insert("1.0", s.get("message", ""))
        for k, var in self._speed_vars().items():
            if k in s:
                var.set(str(s[k]))
        self.var_img_first.set(s.get("image_first", True))
        self.var_wait_idle.set(s.get("wait_idle", True))
        if s.get("image") and os.path.exists(s["image"]):
            self._set_image(s["image"])
        if s.get("excel") and os.path.exists(s["excel"]):
            try:
                self._load_excel(s["excel"])
                if s.get("selected") is not None:
                    self.selected = set(s["selected"]) & set(self.names)
                self.resend = bool(s.get("resend"))
                self.resend_since = s.get("resend_since")
                self._refresh_counts()
            except Exception:
                pass

    def _speed_vars(self):
        return {"min": self.var_min, "max": self.var_max, "every": self.var_every,
                "rest_min": self.var_rest_min, "rest_max": self.var_rest_max,
                "limit": self.var_limit}

    def _save_settings(self):
        s = {k: v.get() for k, v in self._speed_vars().items()}
        s.update(message=self.txt_msg.get("1.0", "end-1c"), image=self.image_path,
                 excel=self.excel_path, image_first=self.var_img_first.get(),
                 selected=None if len(self.selected) == len(self.names) else sorted(self.selected),
                 resend=self.resend, resend_since=self.resend_since,
                 wait_idle=self.var_wait_idle.get())
        try:
            with open(SETTINGS_PATH, "w", encoding="utf-8") as fp:
                json.dump(s, fp, ensure_ascii=False, indent=2)
        except Exception:
            pass

    # ---------------------------------------------------------- 명단/사진
    def choose_excel(self):
        p = filedialog.askopenfilename(title="명단 파일 선택 (엑셀/CSV)",
                                       filetypes=[("명단 파일", "*.xlsx *.xlsm *.csv"), ("모든 파일", "*.*")])
        if not p:
            return
        try:
            self._load_excel(p)
        except Exception as e:
            messagebox.showerror("명단 불러오기 실패", f"엑셀을 읽지 못했어요.\n\n{e}\n\n"
                                 ".xls(옛 형식)라면 엑셀에서 .xlsx로 다시 저장해 주세요.")

    TARGET_COLS = ("대화방 제목", "대화방제목", "식별값", "카톡이름", "카톡 이름", "친구이름", "이름", "친구", "name")
    NAME_COLS = ("거래처명", "이름", "고객명", "성함", "name")

    @staticmethod
    def _read_rows(path):
        if path.lower().endswith(".csv"):
            for enc in ("utf-8-sig", "cp949"):
                try:
                    with open(path, encoding=enc, newline="") as fp:
                        return [r for r in csv.reader(fp)]
                except UnicodeDecodeError:
                    continue
            raise ValueError("CSV 글자 인코딩을 읽지 못했어요.")
        wb = load_workbook(path, read_only=True, data_only=True)
        rows = [list(r) for r in wb.worksheets[0].iter_rows(values_only=True)]
        wb.close()
        return rows

    def _load_excel(self, path):
        rows = self._read_rows(path)
        tcol, ncol, start = 0, None, 0
        if rows:
            header = [str(v).strip() if v is not None else "" for v in rows[0]]
            for key in self.TARGET_COLS:
                if key in header:
                    tcol, start = header.index(key), 1
                    break
            for key in self.NAME_COLS:
                if key in header and header.index(key) != tcol:
                    ncol = header.index(key)
                    break
        names, display, seen, dup = [], {}, set(), 0
        for r in rows[start:]:
            if not r or tcol >= len(r) or r[tcol] is None:
                continue
            t = str(r[tcol]).strip()
            if not t:
                continue
            if t in seen:
                dup += 1
                continue
            seen.add(t)
            names.append(t)
            d = str(r[ncol]).strip() if ncol is not None and ncol < len(r) and r[ncol] is not None else ""
            display[t] = d or t
        if not names:
            raise ValueError("명단에서 이름을 하나도 찾지 못했어요.")
        self.names, self.display = names, display
        self.raw = (rows, start, tcol)
        if path != getattr(self, "_sel_path", None):
            self.selected = set(names)  # 새 명단은 전체 선택
            self._sel_path = path
        else:
            self.selected &= set(names)
        self.excel_path = path
        done = self._done_names()
        self._refresh_counts(done)
        hdr = [str(v).strip() if v is not None else "" for v in rows[0]] if start else []
        info = os.path.basename(path)
        if hdr:
            info += f"\n카톡 검색: '{hdr[tcol]}'" + (f" · {{이름}}: '{hdr[ncol]}'" if ncol is not None else "")
        if dup:
            info += f" · 중복 {dup}개 제외"
        already = len(set(names) & done)
        if already:
            info += f"\n이미 보낸 {already:,}명은 건너뛰어요"
        self.lbl_excel.config(text=info)

    def _refresh_counts(self, done=None):
        if done is None:
            done = self._done_names()
        total, sel = len(self.names), len(self.selected)
        self.lbl_count.config(text=f"{total:,}명" if sel == total else f"{sel:,}명 선택  ·  전체 {total:,}명")
        self._update_progress(len(self.selected & done), sel)
        if self.resend:
            self.lbl_resend.pack(anchor="w", pady=(4, 0))
        else:
            self.lbl_resend.pack_forget()

    def choose_image(self):
        p = filedialog.askopenfilename(title="보낼 사진 선택",
                                       filetypes=[("사진", "*.jpg *.jpeg *.png *.bmp *.gif *.webp"),
                                                  ("모든 파일", "*.*")])
        if p:
            self._set_image(p)

    def _set_image(self, p):
        try:
            img = Image.open(p)
            img.thumbnail((72, 72))
            self.thumb = ImageTk.PhotoImage(img)
            self.lbl_thumb.config(image=self.thumb, width=72, height=72)
            self.image_path = p
            self.lbl_img.config(text=os.path.basename(p), fg=SUB)
        except Exception as e:
            messagebox.showerror("사진 오류", f"사진을 열 수 없어요.\n{e}")

    # ---------------------------------------------------------- 드래그 앤 드롭
    def _setup_dnd(self):
        if DND_FILES is None or not hasattr(self.root, "drop_target_register"):
            return

        def register(w):
            try:
                w.drop_target_register(DND_FILES)
                w.dnd_bind("<<DropEnter>>", self._on_drag_enter)
                w.dnd_bind("<<DropLeave>>", self._on_drag_leave)
                w.dnd_bind("<<Drop>>", self._on_drop)
            except Exception:
                pass
            for c in w.winfo_children():
                register(c)

        register(self.root)

    def _on_drag_enter(self, e):
        if not getattr(self, "_drag_on", False):
            self._drag_on = True
            self._status_before_drag = self.lbl_status.cget("text")
            self.lbl_thumb.config(bg=BLUE_LIGHT)
            self._status("여기에 놓으면 사진(또는 명단 파일)이 들어가요")
        return e.action

    def _on_drag_leave(self, e):
        self._end_drag()
        return e.action

    def _end_drag(self):
        if getattr(self, "_drag_on", False):
            self._drag_on = False
            self.lbl_thumb.config(bg=FIELD)
            self._status(self._status_before_drag)

    def _on_drop(self, e):
        self._end_drag()
        busy = bool(self.worker and self.worker.is_alive())
        for f in self.root.tk.splitlist(e.data):
            ext = os.path.splitext(f)[1].lower()
            if ext in IMAGE_EXTS:
                self._set_image(f)
                self._status("사진을 넣었어요")
                break
            if ext in LIST_EXTS:
                if busy:
                    messagebox.showinfo("발송 중", "발송 중에는 명단을 바꿀 수 없어요.")
                    break
                try:
                    self._load_excel(f)
                    self._status("명단을 불러왔어요")
                except Exception as ex:
                    messagebox.showerror("명단 불러오기 실패", f"명단을 읽지 못했어요.\n\n{ex}")
                break
        else:
            messagebox.showinfo("끌어다 놓기", "사진(jpg, png 등)이나 명단(csv, xlsx) 파일만 넣을 수 있어요.")
        return e.action

    def clear_image(self):
        self.image_path = ""
        self.thumb = None
        self.lbl_thumb.config(image="", width=8, height=4)
        self.lbl_img.config(text="선택 안 함 · 사진을 끌어다 놓아도 돼요", fg=GRAY)

    def open_picker(self):
        if self.worker and self.worker.is_alive():
            return
        if not self.names:
            messagebox.showwarning("확인해 주세요", "먼저 명단 파일을 불러와 주세요.")
            return
        RecipientPicker(self)

    def _status_map(self):
        return {n: r.get("결과", "") for n, r in self._last_results().items()}

    # ---------------------------------------------------------- 명단 내보내기
    def _last_results(self):
        res = {}
        if os.path.exists(LOG_PATH):
            with open(LOG_PATH, encoding="utf-8-sig", newline="") as fp:
                for row in csv.DictReader(fp):
                    n = row.get("이름", "")
                    if res.get(n, {}).get("결과") == "성공":
                        continue  # 한 번이라도 성공했으면 성공으로 둬요
                    res[n] = row
        return res

    def export_list(self):
        if not self.names or not getattr(self, "raw", None):
            messagebox.showwarning("확인해 주세요", "먼저 명단 파일을 불러와 주세요.")
            return
        from openpyxl import Workbook
        from openpyxl.styles import Alignment, Font, PatternFill

        rows, start, tcol = self.raw
        header = [str(v).strip() if v is not None else "" for v in rows[0]] if start else \
            [f"열{i + 1}" for i in range(max(len(r) for r in rows if r))]
        results = self._last_results()

        wb = Workbook()
        ws = wb.active
        ws.title = "발송결과"
        ws.append(header + ["발송결과", "사유", "발송시간"])
        fills = {"성공": PatternFill("solid", fgColor="E6F8F0"),
                 "실패": PatternFill("solid", fgColor="FFEEEE"),
                 "못 찾음": PatternFill("solid", fgColor="FFF4E0")}
        colors = {"성공": GREEN[1:], "실패": RED[1:], "못 찾음": ORANGE[1:], "미발송": GRAY[1:]}
        counts = {"성공": 0, "실패": 0, "못 찾음": 0, "미발송": 0}
        for r in rows[start:]:
            if not r or tcol >= len(r) or r[tcol] is None or not str(r[tcol]).strip():
                continue
            t = str(r[tcol]).strip()
            log = results.get(t)
            status = log.get("결과", "미발송") if log else "미발송"
            counts[status] = counts.get(status, 0) + 1
            vals = ["" if v is None else (int(v) if isinstance(v, str) and v.strip().isdigit()
                                           and len(v.strip()) < 10 and not v.strip().startswith("0") else v)
                    for v in r] + [""] * (len(header) - len(r))
            ws.append(vals[:len(header)] + [status, log.get("사유", "") if log else "",
                                            log.get("시간", "") if log else ""])
            c = ws.cell(row=ws.max_row, column=len(header) + 1)
            c.font = Font(bold=True, color=colors.get(status, "000000"))
            if status in fills:
                c.fill = fills[status]
        for cell in ws[1]:
            cell.font = Font(bold=True, color="FFFFFF")
            cell.fill = PatternFill("solid", fgColor=BLUE[1:])
            cell.alignment = Alignment(horizontal="center")
        for col in ws.columns:
            width = max(len(str(c.value or "")) for c in col[:300])
            ws.column_dimensions[col[0].column_letter].width = min(max(10, width * 1.6 + 2), 50)
        ws.freeze_panes = "A2"
        ws.auto_filter.ref = ws.dimensions

        desktop = os.path.join(os.path.expanduser("~"), "Desktop")
        try:
            buf = ctypes.create_unicode_buffer(260)
            if ctypes.windll.shell32.SHGetFolderPathW(None, 0x0010, None, 0, buf) == 0:
                desktop = buf.value  # OneDrive 바탕화면도 정확히 찾아요
        except Exception:
            pass
        base = os.path.splitext(os.path.basename(self.excel_path))[0]
        stamp = datetime.datetime.now().strftime("%Y%m%d_%H%M")
        out = os.path.join(desktop, f"{base}_발송결과_{stamp}.xlsx")
        try:
            wb.save(out)
        except PermissionError:
            messagebox.showerror("저장 실패", "같은 이름의 파일이 엑셀에서 열려 있어요. 닫고 다시 시도해 주세요.")
            return
        self._status(f"바탕화면에 저장했어요 · {os.path.basename(out)}")
        if messagebox.askyesno(
                "바탕화면에 저장했어요",
                f"{os.path.basename(out)}\n\n성공 {counts['성공']:,} · 실패 {counts['실패']:,} · 못 찾음 {counts['못 찾음']:,} · "
                f"미발송 {counts['미발송']:,}\n\n지금 열어볼까요?"):
            os.startfile(out)

    # ---------------------------------------------------------- 발송 기록
    def _done_names(self):
        """이미 보낸 사람. 다시 보내기가 켜져 있으면 '켠 시점 이후'에 보낸 사람만 세요
        (그래야 중간에 멈춰도 이어서 보낼 때 같은 사람에게 두 번 가지 않아요)."""
        since = self.resend_since if self.resend else None
        done = set()
        if os.path.exists(LOG_PATH):
            with open(LOG_PATH, encoding="utf-8-sig", newline="") as fp:
                for row in csv.DictReader(fp):
                    if row.get("결과") == "성공" and (since is None or row.get("시간", "") >= since):
                        done.add(row.get("이름", ""))
        return done

    def _write_log(self, name, status, reason=""):
        new = not os.path.exists(LOG_PATH)
        with open(LOG_PATH, "a", encoding="utf-8-sig", newline="") as fp:
            w = csv.writer(fp)
            if new:
                w.writerow(["시간", "이름", "결과", "사유"])
            w.writerow([datetime.datetime.now().strftime("%Y-%m-%d %H:%M:%S"), name,
                        status, reason])

    def reset_log(self):
        if self.worker and self.worker.is_alive():
            return
        if not os.path.exists(LOG_PATH):
            messagebox.showinfo("기록 초기화", "지울 발송 기록이 없어요.")
            return
        if messagebox.askyesno("기록 초기화",
                               "발송 기록을 지우면 이미 보낸 사람에게도 다시 보내게 돼요.\n"
                               "기록 파일은 백업해 두고 새로 시작할까요?"):
            stamp = datetime.datetime.now().strftime("%Y%m%d_%H%M%S")
            os.replace(LOG_PATH, os.path.join(APP_DIR, f"발송기록_백업_{stamp}.csv"))
            if self.excel_path:
                self._load_excel(self.excel_path)

    # ---------------------------------------------------------- 입력 확인
    def _read_speed(self):
        try:
            v = {k: float(var.get()) for k, var in self._speed_vars().items()}
        except ValueError:
            raise ValueError("발송 속도에는 숫자만 넣어 주세요.")
        if min(v["min"], v["max"], v["rest_min"], v["rest_max"], v["every"], v["limit"]) < 0:
            raise ValueError("발송 속도에는 0 이상의 숫자를 넣어 주세요.")
        if v["max"] < v["min"]:
            v["max"] = v["min"]
        if v["rest_max"] < v["rest_min"]:
            v["rest_max"] = v["rest_min"]
        v["every"] = int(v["every"])
        v["limit"] = int(v["limit"])
        return v

    def _content(self):
        msg = self.txt_msg.get("1.0", "end-1c")
        if not msg.strip() and not self.image_path:
            raise ValueError("보낼 문구나 사진을 넣어 주세요.")
        dib = image_to_dib(self.image_path) if self.image_path else None
        return msg, dib

    # ---------------------------------------------------------- 실행
    def test_send(self):
        if self.worker and self.worker.is_alive():
            return
        try:
            msg, dib = self._content()
        except (ValueError, KakaoError) as e:
            messagebox.showwarning("확인해 주세요", str(e))
            return
        name = simpledialog.askstring(
            "테스트 발송", "테스트로 받을 친구/대화방 이름을 카톡에 보이는 그대로 입력해 주세요.\n"
                       "(내 이름을 넣으면 '나와의 채팅'으로 가요)", parent=self.root)
        if not name or not name.strip():
            return
        self._save_settings()
        self._start([name.strip()], msg, dib, test=True)

    def main_action(self):
        if self.worker and self.worker.is_alive():
            if self.pause_evt.is_set():
                self.pause_evt.clear()
                self.btn_main.configure_button(text="일시정지", kind="secondary")
                self._status("다시 보내는 중")
            else:
                self.pause_evt.set()
                self.btn_main.configure_button(text="이어서 보내기", kind="primary")
                self._status("일시정지했어요 (지금 보내는 한 명까지 마치고 멈춰요)")
            return
        if not self.names:
            messagebox.showwarning("확인해 주세요", "먼저 명단 파일을 불러와 주세요.")
            return
        try:
            msg, dib = self._content()
            sp = self._read_speed()
        except (ValueError, KakaoError) as e:
            messagebox.showwarning("확인해 주세요", str(e))
            return
        if not self.selected:
            messagebox.showwarning("확인해 주세요", "받는 사람을 한 명 이상 선택해 주세요.")
            return
        done = self._done_names()
        targets = [n for n in self.names if n in self.selected and n not in done]
        if not targets:
            messagebox.showinfo("발송 완료", "선택한 사람에게 모두 보냈어요.")
            return
        cnt = min(len(targets), sp["limit"]) if sp["limit"] > 0 else len(targets)
        avg = (sp["min"] + sp["max"]) / 2 + (12 if dib else 7)
        est = cnt * avg + (cnt // max(sp["every"], 1)) * (sp["rest_min"] + sp["rest_max"]) / 2 * 60
        sel_note = "" if len(self.selected) == len(self.names) else f" · 선택 {len(self.selected):,}명 중"
        if not messagebox.askyesno(
                "발송 시작",
                f"{cnt:,}명에게 보낼게요. (남은 인원 {len(targets):,}명{sel_note})\n"
                f"예상 시간: 약 {self._fmt_dur(est)}\n\n"
                + ("• 다시 보내기 켜짐: 이미 보낸 사람에게도 보내요\n" if self.resend else "")
                + "• 카톡에서 못 찾은 사람은 건너뛰고 다음 사람에게 보내요\n"
                "• 카톡 창을 닫거나 최소화하지 마세요(다른 창 뒤에 있어도 괜찮아요)\n"
                "• 한 명당 4~5초 정도 카톡 창이 앞에 나왔다가 원래 창으로 돌아가요\n"
                "  (키보드·마우스를 쓰는 중이면 손을 뗄 때까지 기다렸다가 진행해요)\n"
                "\n시작할까요?"):
            return
        self._save_settings()
        self._start(targets, msg, dib, test=False, speed=sp, total=len(self.selected),
                    already=len(self.selected & done))

    def _start(self, targets, msg, dib, test, speed=None, total=None, already=0):
        self.stop_evt.clear()
        self.pause_evt.clear()
        self.ok_n = self.fail_n = self.skip_n = 0
        self.lbl_ok.config(text="성공 0")
        self.lbl_fail.config(text="실패 0")
        self.lbl_skip.config(text="못 찾음 0")
        self.btn_main.configure_button(text="일시정지", kind="secondary",
                                       enabled=not test)
        self.btn_stop.configure_button(enabled=True)
        self.btn_test.configure_button(enabled=False)
        self.btn_excel.configure_button(enabled=False)
        self.btn_pick.configure_button(enabled=False)
        self._wait_idle_on = self.var_wait_idle.get()
        self.worker = threading.Thread(
            target=self._run, daemon=True,
            args=(targets, msg, dib, self.var_img_first.get(), test, speed,
                  total or len(targets), already))
        self.worker.start()

    def stop(self):
        if self.worker and self.worker.is_alive():
            self.stop_evt.set()
            self.pause_evt.clear()
            self._status("멈추는 중이에요…")

    def _sleep(self, sec, label=None):
        end = time.time() + sec
        while time.time() < end:
            if self.stop_evt.is_set():
                return
            if label:
                self.q.put(("status", f"{label} {self._fmt_dur(end - time.time())} 남음"))
            time.sleep(0.5)

    def _run(self, targets, msg, dib, image_first, test, sp, total, already):
        keep_pc_awake(True)
        put = self.q.put
        fails_in_row = 0
        sent_ok = 0
        limit = sp["limit"] if sp and sp["limit"] > 0 else None
        t0 = time.time()
        try:
            kakao = Kakao()
            kakao.idle_need = 1.0 if self._wait_idle_on else 0
            kakao.connect()
            for i, name in enumerate(targets):
                while self.pause_evt.is_set() and not self.stop_evt.is_set():
                    time.sleep(0.3)
                if self.stop_evt.is_set():
                    break
                if limit and sent_ok >= limit:
                    put(("status", f"이번 실행 최대 {limit:,}명을 보냈어요"))
                    break
                put(("status", f"{name}님에게 보내는 중"))
                try:
                    disp = self.display.get(name, name)
                    text = msg.replace("{이름}", disp).replace("{거래처명}", disp)
                    kakao.send_one(name, text, dib, image_first, self.stop_evt.is_set)
                    status, reason = "성공", ""
                except KakaoNotFound as e:
                    status, reason = "못 찾음", str(e)
                except KakaoError as e:
                    status, reason = "실패", str(e)
                except Exception as e:
                    status, reason = "실패", f"알 수 없는 오류: {e}"
                if self.stop_evt.is_set() and reason == "중단됨":
                    break
                if not test:
                    self._write_log(name, status, reason)
                put(("result", name, status, reason))
                if status == "성공":
                    sent_ok += 1
                    fails_in_row = 0
                elif status == "실패":
                    fails_in_row += 1
                if not test:
                    put(("progress", already + i + 1, total))
                    if i + 1 < len(targets):
                        left = len(targets) - i - 1
                        if limit:
                            left = min(left, limit - sent_ok)
                        put(("eta", (time.time() - t0) / (i + 1) * left))

                if fails_in_row >= 5 and not test:
                    self.pause_evt.set()
                    put(("autopause",))
                    fails_in_row = 0
                    continue
                if test or i + 1 >= len(targets):
                    continue
                if status == "못 찾음":
                    self._sleep(1)  # 보낸 게 없으니 바로 다음 사람으로
                elif status == "성공" and sp["every"] > 0 and sent_ok % sp["every"] == 0:
                    rest = random.uniform(sp["rest_min"], sp["rest_max"]) * 60
                    self._sleep(rest, f"{sp['every']}명마다 쉬는 중 ·")
                else:
                    self._sleep(random.uniform(sp["min"], sp["max"]))
        except KakaoError as e:
            put(("error", str(e)))
        except Exception as e:
            put(("error", f"알 수 없는 오류로 멈췄어요: {e}"))
        finally:
            keep_pc_awake(False)
            put(("finished", test, self.stop_evt.is_set()))

    # ---------------------------------------------------------- UI 갱신
    def _poll(self):
        try:
            while True:
                m = self.q.get_nowait()
                kind = m[0]
                if kind == "status":
                    self._status(m[1])
                elif kind == "result":
                    _, name, status, reason = m
                    if status == "성공":
                        self.ok_n += 1
                    elif status == "못 찾음":
                        self.skip_n += 1
                    else:
                        self.fail_n += 1
                    self.lbl_ok.config(text=f"성공 {self.ok_n:,}")
                    self.lbl_fail.config(text=f"실패 {self.fail_n:,}")
                    self.lbl_skip.config(text=f"못 찾음 {self.skip_n:,}")
                    t = datetime.datetime.now().strftime("%H:%M:%S")
                    line = {"성공": "보냄", "못 찾음": f"못 찾아서 건너뜀"}.get(status, f"실패 · {reason}")
                    self._log(f"{t}  {name}  {line}",
                              {"성공": "ok", "못 찾음": "skip"}.get(status, "fail"))
                elif kind == "progress":
                    self._update_progress(m[1], m[2])
                elif kind == "eta":
                    self.lbl_eta.config(text=f"남은 시간 약 {self._fmt_dur(m[1])}")
                elif kind == "autopause":
                    self.btn_main.configure_button(text="이어서 보내기", kind="primary")
                    self._status("5번 연속 실패해서 잠시 멈췄어요. 카톡 상태를 확인해 주세요.")
                    messagebox.showwarning("자동 일시정지",
                                           "5명 연속으로 보내지 못해서 멈췄어요.\n\n"
                                           "• 카톡이 로그아웃/잠금 상태인지\n"
                                           "• 카톡 창이 '친구' 탭인지\n"
                                           "• 엑셀 이름이 카톡 이름과 같은지\n\n"
                                           "확인 후 '이어서 보내기'를 눌러 주세요.")
                elif kind == "error":
                    messagebox.showerror("발송 중단", m[1])
                elif kind == "finished":
                    _, test, stopped = m
                    self.btn_main.configure_button(text="발송 시작", kind="primary", enabled=True)
                    self.btn_stop.configure_button(enabled=False)
                    self.btn_test.configure_button(enabled=True)
                    self.btn_excel.configure_button(enabled=True)
                    self.btn_pick.configure_button(enabled=True)
                    self.lbl_eta.config(text="")
                    if test:
                        self._status("테스트 발송을 마쳤어요. 카톡에서 확인해 보세요.")
                    elif stopped:
                        self._status("중단했어요. 다시 시작하면 안 보낸 사람부터 이어서 보내요.")
                    else:
                        self._status(f"발송을 마쳤어요 · 성공 {self.ok_n:,} · 실패 {self.fail_n:,} · 못 찾음 {self.skip_n:,}")
                    if self.excel_path and not test:
                        try:
                            self._load_excel(self.excel_path)
                        except Exception:
                            pass
        except queue.Empty:
            pass
        self.root.after(150, self._poll)

    def _status(self, s):
        self.lbl_status.config(text=s)

    def _log(self, s, tag):
        self.log.config(state="normal")
        self.log.insert("end", s + "\n", tag)
        lines = int(self.log.index("end-1c").split(".")[0])
        if lines > 300:
            self.log.delete("1.0", f"{lines - 300}.0")
        self.log.see("end")
        self.log.config(state="disabled")

    def _update_progress(self, done, total):
        self.lbl_prog.config(text=f"{done:,} / {total:,}명")
        self.bar.set(done / total if total else 0)

    @staticmethod
    def _fmt_dur(sec):
        sec = int(max(sec, 0))
        h, rem = divmod(sec, 3600)
        m, s = divmod(rem, 60)
        if h:
            return f"{h}시간 {m}분"
        if m:
            return f"{m}분"
        return f"{s}초"

    def _on_close(self):
        if self.worker and self.worker.is_alive():
            if not messagebox.askyesno("종료", "발송 중이에요. 멈추고 종료할까요?\n"
                                             "(다음에 열면 안 보낸 사람부터 이어서 보낼 수 있어요)"):
                return
            self.stop_evt.set()
        self._save_settings()
        self.root.destroy()


def make_shortcuts():
    """exe로 처음 실행하면 바탕화면과 시작 메뉴에 바로가기를 만들어요."""
    marker = os.path.join(APP_DIR, ".shortcuts")
    if not FROZEN or os.path.exists(marker):
        return
    try:
        import win32com.client
        sh = win32com.client.Dispatch("WScript.Shell")
        for folder in (sh.SpecialFolders("Desktop"), sh.SpecialFolders("Programs")):
            lnk = sh.CreateShortcut(os.path.join(folder, "카톡 단체발송.lnk"))
            lnk.TargetPath = sys.executable
            lnk.WorkingDirectory = APP_DIR
            lnk.IconLocation = sys.executable + ",0"
            lnk.Description = "카톡 단체발송"
            lnk.Save()
        open(marker, "w").close()
    except Exception:
        pass


def self_check():
    """--check : 카톡 연결만 확인하고 결과를 check.txt에 써요(메시지는 보내지 않아요)."""
    out = {}

    def run():
        try:
            k = Kakao()
            k.connect()
            out["r"] = "OK 카카오톡 연결됨"
        except Exception as e:
            out["r"] = f"FAIL {e}"

    t = threading.Thread(target=run)
    t.start()
    t.join(60)
    with open(os.path.join(APP_DIR, "check.txt"), "w", encoding="utf-8") as fp:
        fp.write(out.get("r", "FAIL 시간 초과"))


def main():
    if "--check" in sys.argv:
        self_check()
        return
    try:
        ctypes.windll.shell32.SetCurrentProcessExplicitAppUserModelID("kakao.bulk.sender")
    except Exception:
        pass
    make_shortcuts()
    root = TkinterDnD.Tk() if TkinterDnD is not None else tk.Tk()
    App(root)
    root.mainloop()


if __name__ == "__main__":
    main()
