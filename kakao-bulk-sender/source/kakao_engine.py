# -*- coding: utf-8 -*-
"""
카카오톡 PC 새 버전(KakaoTalkUI, 2025~) 제어 엔진 - 윈도우 접근성(UI Automation) 사용.

한 명당 흐름
  1) 친구 탭(없으면 채팅 탭) 검색창에 이름 입력 ............ 백그라운드
  2) 검색 결과 선택 + Enter → 대화방 열림 ................. 카톡 창이 앞으로 나옴
  3) 사진: 클립보드 붙여넣기(Ctrl+V) → '전송' ............... 약 1~2초 카톡 창 사용
     → 원래 쓰던 창으로 바로 돌아감
  4) 문구: 입력칸에 넣고 '전송' 버튼 ........................ 백그라운드
  5) 대화방 닫기 ............................................ 백그라운드

※ 반드시 이 모듈은 작업 스레드 안에서 Kakao() 를 만들어 써야 해요(COM 초기화).
"""
import ctypes
import io
import sys
import time

import win32api
import win32clipboard
import win32con
import win32gui
import win32process
from PIL import Image

user32 = ctypes.windll.user32
kernel32 = ctypes.windll.kernel32

MAIN_TITLE = "카카오톡"
IMAGE_DIALOG_TITLE = "클립보드 이미지 전송"


class KakaoError(Exception):
    pass


class KakaoNotFound(KakaoError):
    """명단에는 있지만 카톡에서 찾지 못함 → 건너뛰고 다음 사람으로."""


# ------------------------------------------------------------------ 공통 유틸
class _LASTINPUTINFO(ctypes.Structure):
    _fields_ = [("cbSize", ctypes.c_uint), ("dwTime", ctypes.c_uint)]


def user_idle_seconds():
    lii = _LASTINPUTINFO()
    lii.cbSize = ctypes.sizeof(lii)
    user32.GetLastInputInfo(ctypes.byref(lii))
    return ((kernel32.GetTickCount() - lii.dwTime) & 0xFFFFFFFF) / 1000.0


def keep_pc_awake(on=True):
    ES_CONTINUOUS, ES_SYSTEM_REQUIRED = 0x80000000, 0x00000001
    kernel32.SetThreadExecutionState(ES_CONTINUOUS | ES_SYSTEM_REQUIRED if on else ES_CONTINUOUS)


def _post(hwnd, msg, wp=0, lp=0):
    """창이 그 사이 닫혔어도 오류 없이 넘어가요."""
    try:
        if hwnd and win32gui.IsWindow(hwnd):
            win32api.PostMessage(hwnd, msg, wp, lp)
    except Exception:
        pass


def _key(vk, up=False):
    win32api.keybd_event(vk, 0, win32con.KEYEVENTF_KEYUP if up else 0, 0)


def _pid(hwnd):
    try:
        return win32process.GetWindowThreadProcessId(hwnd)[1]
    except Exception:
        return 0


def _bring_to_front(hwnd):
    if not hwnd or not win32gui.IsWindow(hwnd):
        return False
    if win32gui.IsIconic(hwnd):
        win32gui.ShowWindow(hwnd, win32con.SW_RESTORE)
    fg = user32.GetForegroundWindow()
    cur_tid = kernel32.GetCurrentThreadId()
    fg_tid = user32.GetWindowThreadProcessId(fg, None)
    attached = False
    try:
        if fg_tid and fg_tid != cur_tid:
            attached = bool(user32.AttachThreadInput(cur_tid, fg_tid, True))
        user32.BringWindowToTop(hwnd)
        user32.SetForegroundWindow(hwnd)
    finally:
        if attached:
            user32.AttachThreadInput(cur_tid, fg_tid, False)
    time.sleep(0.2)
    return user32.GetForegroundWindow() == hwnd


def image_to_dib(path):
    """사진을 클립보드용 DIB로 변환(투명 배경은 흰색으로)."""
    img = Image.open(path)
    if img.mode in ("RGBA", "LA", "P"):
        img = img.convert("RGBA")
        bg = Image.new("RGB", img.size, (255, 255, 255))
        bg.paste(img, mask=img.split()[-1])
        img = bg
    else:
        img = img.convert("RGB")
    buf = io.BytesIO()
    img.save(buf, "BMP")
    return buf.getvalue()[14:]


def _open_clipboard():
    for _ in range(20):
        try:
            win32clipboard.OpenClipboard()
            return
        except Exception:
            time.sleep(0.05)
    raise KakaoError("클립보드를 열 수 없어요")


def _get_clipboard_text():
    try:
        _open_clipboard()
        try:
            if win32clipboard.IsClipboardFormatAvailable(win32con.CF_UNICODETEXT):
                return win32clipboard.GetClipboardData(win32con.CF_UNICODETEXT)
        finally:
            win32clipboard.CloseClipboard()
    except Exception:
        pass
    return None


def _set_clipboard(fmt, data):
    _open_clipboard()
    try:
        win32clipboard.EmptyClipboard()
        win32clipboard.SetClipboardData(fmt, data)
    finally:
        win32clipboard.CloseClipboard()


# ------------------------------------------------------------------ 카카오톡
class Kakao:
    def __init__(self):
        # 작업 스레드에서 COM(접근성) 초기화
        import pythoncom
        pythoncom.CoInitializeEx(pythoncom.COINIT_APARTMENTTHREADED)
        sys.coinit_flags = 2
        from pywinauto.controls.uiawrapper import UIAWrapper
        from pywinauto.uia_element_info import UIAElementInfo
        self._wrap = lambda h: UIAWrapper(UIAElementInfo(h))
        self.main = 0
        self.pid = 0
        self.ui = None
        # PC 사용 중일 때: 손을 idle_need초 뗄 때까지 최대 idle_max초 기다려요 (0이면 안 기다림)
        self.idle_need = 1.0
        self.idle_max = 8.0

    # 연결 --------------------------------------------------------------
    def connect(self):
        found = []

        def cb(h, _):
            if (win32gui.GetWindowText(h) == MAIN_TITLE
                    and win32gui.GetClassName(h).startswith("Qt")):
                found.append(h)
            return True

        win32gui.EnumWindows(cb, None)
        if not found:
            raise KakaoError("카카오톡 PC버전이 켜져 있지 않아요. 로그인 후 다시 시도해 주세요.")
        main = found[0]
        if not win32gui.IsWindowVisible(main):
            raise KakaoError("카카오톡 창이 트레이로 숨겨져 있어요.\n카톡 창을 열어 두세요(다른 창 뒤에 있어도 괜찮아요).")
        if win32gui.IsIconic(main):
            win32gui.ShowWindow(main, win32con.SW_SHOWNOACTIVATE)
        self.main, self.pid = main, _pid(main)
        self.ui = self._wrap(main)
        if not self._find(self.ui, "TabItem", lambda n: n == "친구"):
            raise KakaoError("카카오톡 화면을 인식하지 못했어요. 카톡이 잠금 상태인지 확인해 주세요.")
        return True

    # UI 탐색 도우미 ------------------------------------------------------
    @staticmethod
    def _find(root, ctype, cond):
        for c in root.descendants(control_type=ctype):
            try:
                if cond(c.element_info.name or ""):
                    return c
            except Exception:
                continue
        return None

    def _kakao_windows(self):
        r = {}

        def cb(h, _):
            if win32gui.IsWindowVisible(h) and _pid(h) == self.pid:
                r[h] = win32gui.GetWindowText(h)
            return True

        win32gui.EnumWindows(cb, None)
        return r

    def _chat_input(self, chat_ui):
        for c in chat_ui.descendants(control_type="Edit"):
            if c.element_info.class_name.startswith("TextObjectTextArea"):
                return c
        return None

    def _search_box(self, tab):
        tabitem = self._find(self.ui, "TabItem", lambda n: n == tab)
        if tabitem is None:
            raise KakaoError(f"카톡 '{tab}' 탭을 찾지 못했어요")
        try:
            tabitem.select()
        except Exception:
            tabitem.invoke()
        time.sleep(0.6)
        box = self._find(self.ui, "Edit", lambda n: "검색" in n)
        if box is None:
            btn = self._find(self.ui, "Button", lambda n: n.startswith("통합검색"))
            if btn is None:
                return None
            btn.invoke()
            time.sleep(0.8)
            box = self._find(self.ui, "Edit", lambda n: "검색" in n)
        return box

    @staticmethod
    def _match(item_name, q):
        return (item_name == q or item_name.startswith(q + ",")
                or item_name.startswith("나와의 채팅, " + q + ","))

    def _search(self, tab, q):
        box = self._search_box(tab)
        if box is None:
            return None, None
        box.iface_value.SetValue(q)
        deadline = time.time() + 3.0
        loose = None
        while time.time() < deadline:
            time.sleep(0.4)
            items = self.ui.descendants(control_type="ListItem")
            for it in items:
                n = it.element_info.name or ""
                if self._match(n, q):
                    return box, it
                if loose is None and n.startswith(q):
                    loose = it
        return box, loose

    # 대화방 열기 ---------------------------------------------------------
    def open_chat(self, q, should_stop):
        """대화방을 열고 (창 핸들, 열기 전 사용자가 쓰던 창)을 돌려줘요."""
        if not win32gui.IsWindow(self.main):
            self.connect()
        # 카톡을 건드리기 전에, 사용자가 손을 멈출 때까지 기다리고 쓰던 창을 기억해요
        self._wait_idle(should_stop)
        prev = user32.GetForegroundWindow()
        for h, t in self._kakao_windows().items():
            if t == q and self._chat_input(self._wrap(h)):
                return h, prev

        box = None
        try:
            for tab in ("친구", "채팅"):
                box, item = self._search(tab, q)
                if item is None:
                    if box is not None:
                        box.iface_value.SetValue("")
                    continue
                before = self._kakao_windows()
                chat, wrong = None, []
                for attempt in range(3):  # 사용자가 다른 곳을 눌러 열기가 끊기면 다시 시도
                    if attempt:
                        self._wait_idle(should_stop)
                        _bring_to_front(self.main)
                    try:
                        item.select()
                    except Exception:
                        pass
                    time.sleep(0.25)
                    _post(self.main, win32con.WM_KEYDOWN, win32con.VK_RETURN, 0x001C0001)
                    _post(self.main, win32con.WM_KEYUP, win32con.VK_RETURN, 0xC01C0001)
                    deadline = time.time() + 4
                    while time.time() < deadline and not chat:
                        time.sleep(0.25)
                        for h, t in self._kakao_windows().items():
                            if h in before or h in wrong:
                                continue
                            try:
                                is_chat = self._chat_input(self._wrap(h)) is not None
                            except Exception:
                                is_chat = False
                            if not is_chat:
                                continue  # 아직 로딩 중이거나 알림 창 → 다음 확인 때 다시 봐요
                            if t == q:
                                chat = h
                                break
                            wrong.append(h)
                    if chat or wrong:
                        break
                for h in wrong:  # 다른 사람 대화방/프로필 창이 열리면 보내지 않고 닫아요
                    if h != chat:
                        _post(h, win32con.WM_CLOSE, 0, 0)
                if chat:
                    return chat, prev
                self._restore(prev)
                if wrong:
                    raise KakaoNotFound("이름이 정확히 같은 대화방이 없어 건너뛰었어요")
                raise KakaoError("검색은 됐지만 대화방이 열리지 않았어요(다음 실행 때 다시 보내요)")
            self._restore(prev)
            raise KakaoNotFound("카톡에서 찾지 못해 건너뛰었어요")
        finally:
            try:
                if box is not None:
                    box.iface_value.SetValue("")
            except Exception:
                pass

    def _wait_idle(self, should_stop):
        """사용자가 키보드/마우스에서 잠깐 손을 뗄 때까지 기다려요(최대 idle_max초, 넘으면 그냥 진행)."""
        if self.idle_need <= 0:
            return
        t0 = time.time()
        while user_idle_seconds() < self.idle_need and time.time() - t0 < self.idle_max:
            if should_stop():
                raise KakaoError("중단됨")
            time.sleep(0.15)

    def _restore(self, prev):
        """사용자가 쓰던 창으로 되돌려요."""
        if not prev or not win32gui.IsWindow(prev) or _pid(prev) == self.pid:
            return
        for _ in range(3):
            if _bring_to_front(prev):
                return
            # 포커스 잠금 우회: Alt 키를 눌렀다 떼며 전환
            _key(win32con.VK_MENU)
            try:
                user32.SetForegroundWindow(prev)
            finally:
                _key(win32con.VK_MENU, True)
            time.sleep(0.2)
            if user32.GetForegroundWindow() == prev:
                return

    # 보내기 ------------------------------------------------------------
    def send_image(self, chat, dib, should_stop):
        saved = _get_clipboard_text()
        before = self._kakao_windows()
        try:
            _set_clipboard(win32clipboard.CF_DIB, dib)
            dlg = None
            for attempt in range(3):  # 사용자가 다른 창을 눌러 붙여넣기가 끊기면 다시 시도
                if attempt:
                    self._wait_idle(should_stop)
                if user32.GetForegroundWindow() != chat:
                    _bring_to_front(chat)
                if user32.GetForegroundWindow() != chat:
                    continue  # 다른 프로그램에 붙여넣지 않도록 카톡이 앞에 있을 때만
                _key(win32con.VK_CONTROL)
                _key(ord("V"))
                _key(ord("V"), True)
                _key(win32con.VK_CONTROL, True)
                deadline = time.time() + 3
                while time.time() < deadline and not dlg:
                    time.sleep(0.2)
                    for h, t in self._kakao_windows().items():
                        if h not in before and t == IMAGE_DIALOG_TITLE:
                            dlg = h
                            break
                if dlg:
                    break
            if not dlg:
                raise KakaoError("사진을 붙여넣지 못했어요(다음 실행 때 다시 보내요)")
            time.sleep(0.3)
            dlg_ui = self._wrap(dlg)
            for e in dlg_ui.descendants(control_type="Edit"):  # 사진 설명 칸은 항상 비워서 보내요
                try:
                    e.iface_value.SetValue("")
                except Exception:
                    pass
            btn = self._find(dlg_ui, "Button", lambda n: n == "전송")
            if btn is None:
                raise KakaoError("사진 전송 버튼을 찾지 못했어요")
            btn.invoke()
            deadline = time.time() + 8
            while time.time() < deadline:
                time.sleep(0.2)
                if not (win32gui.IsWindow(dlg) and win32gui.IsWindowVisible(dlg)):
                    return
            _post(dlg, win32con.WM_CLOSE, 0, 0)
            raise KakaoError("사진 전송이 끝나지 않았어요")
        finally:
            if saved is not None:
                try:
                    _set_clipboard(win32con.CF_UNICODETEXT, saved)
                except Exception:
                    pass

    def send_text(self, chat, text):
        ui = self._wrap(chat)
        inp = self._chat_input(ui)
        if inp is None:
            raise KakaoError("대화방 입력칸을 찾지 못했어요")
        inp.iface_value.SetValue(text.replace("\r\n", "\n"))
        time.sleep(0.4)
        if not (inp.iface_value.CurrentValue or "").strip():
            raise KakaoError("문구를 입력칸에 넣지 못했어요")
        btn = self._find(ui, "Button", lambda n: n == "전송")
        if btn is None:
            raise KakaoError("전송 버튼을 찾지 못했어요")
        btn.invoke()
        deadline = time.time() + 4
        while time.time() < deadline:
            time.sleep(0.25)
            if not (inp.iface_value.CurrentValue or "").strip():
                return
        raise KakaoError("문구 전송을 확인하지 못했어요")

    def close_chat(self, chat):
        if chat and win32gui.IsWindow(chat):
            _post(chat, win32con.WM_CLOSE, 0, 0)

    def send_one(self, target, text, dib=None, image_first=True, should_stop=lambda: False):
        """사진 → 문구 → 창 닫기를 한 번에 처리하고, 끝나면 사용자가 쓰던 창으로 돌려놔요."""
        chat, prev = self.open_chat(target, should_stop)
        user_win = prev if prev and _pid(prev) != self.pid else None
        try:
            if dib is not None and image_first:
                self.send_image(chat, dib, should_stop)
                time.sleep(0.8)
            if text.strip():
                self.send_text(chat, text)
            if dib is not None and not image_first:
                time.sleep(0.8)
                self.send_image(chat, dib, should_stop)
            time.sleep(0.8)  # 업로드 여유
        finally:
            self.close_chat(chat)
            time.sleep(0.4)
            if user_win and user32.GetForegroundWindow() != user_win:
                self._restore(user_win)
