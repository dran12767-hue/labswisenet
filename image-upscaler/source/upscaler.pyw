"""이미지 업스케일러: 이미지를 끌어다 놓고, 크기를 고르고, 비교한 뒤 저장합니다."""
import ctypes
import os
import subprocess
import sys
import tempfile
import threading

from PIL import Image
from PySide6.QtCore import QPointF, QRectF, QSize, Qt, QThread, Signal
from PySide6.QtGui import (QColor, QFont, QFontDatabase, QIcon, QImage, QImageReader,
                           QIntValidator, QPainter, QPainterPath, QPen, QPixmap)
from PySide6.QtWidgets import (QApplication, QButtonGroup, QFileDialog, QFrame, QHBoxLayout,
                               QLabel, QLineEdit, QListWidget, QListWidgetItem, QMessageBox,
                               QProgressBar, QPushButton, QStackedWidget, QVBoxLayout, QWidget)

import engine
import make_shortcut

BLUE, INK, SUB, LINE, BG = "#3182F6", "#191F28", "#6B7684", "#E5E8EB", "#F2F4F6"

STYLE = f"""
QWidget {{ color: {INK}; font-size: 14px; }}
#root {{ background: {BG}; }}
#card {{ background: white; border-radius: 20px; }}
#title {{ font-size: 24px; font-weight: 700; }}
#section {{ font-size: 15px; font-weight: 700; }}
#sub {{ color: {SUB}; font-size: 13px; }}
#error {{ color: #F04452; font-size: 13px; }}
#size {{ font-size: 18px; font-weight: 700; }}
#notice {{ background: #FFF3E0; color: #8A4B00; border-radius: 12px; padding: 10px 14px; font-size: 13px; }}
QPushButton {{ border: none; border-radius: 12px; padding: 11px 14px; font-weight: 600;
  background: {BG}; color: #4E5968; }}
QPushButton:hover {{ background: {LINE}; }}
QPushButton:checked {{ background: #E8F3FF; color: {BLUE}; }}
QPushButton:focus {{ border: 2px solid #90C2FF; padding: 9px 12px; }}
QPushButton:disabled {{ color: #B0B8C1; }}
#primary {{ background: {BLUE}; color: white; font-size: 16px; font-weight: 700;
  border-radius: 16px; padding: 16px; }}
#primary:hover {{ background: #1B64DA; }}
#primary:focus {{ border: 2px solid #90C2FF; padding: 14px; }}
#primary:disabled {{ background: #D1D6DB; color: white; }}
QLineEdit {{ background: {BG}; border: 2px solid transparent; border-radius: 12px; padding: 9px 12px;
  font-weight: 600; }}
QLineEdit:focus {{ border-color: {BLUE}; background: white; }}
QProgressBar {{ background: {LINE}; border: none; border-radius: 4px; max-height: 8px; min-height: 8px; }}
QProgressBar::chunk {{ background: {BLUE}; border-radius: 4px; }}
QListWidget {{ background: transparent; border: none; outline: none; }}
QListWidget::item {{ border-radius: 12px; padding: 6px; color: {INK}; }}
QListWidget::item:selected {{ background: #E8F3FF; color: {INK}; }}
QMessageBox {{ background: white; }}
"""


def to_qimage(img):
    rgba = img.convert("RGBA")
    data = rgba.tobytes()
    return QImage(data, rgba.width, rgba.height, rgba.width * 4, QImage.Format_RGBA8888).copy()


def label(text, name):
    w = QLabel(text)
    w.setObjectName(name)
    w.setWordWrap(True)
    return w


def card():
    f = QFrame()
    f.setObjectName("card")
    return f


class Preview(QWidget):
    """손잡이를 끌면 전후 비교, 휠은 확대, 그 외 드래그는 이동."""

    def __init__(self):
        super().__init__()
        self.setMinimumSize(320, 260)
        self.setMouseTracking(True)
        self.before = self.after = None
        self.reset()

    def reset(self):
        self.zoom, self.pan, self.split = 1.0, QPointF(0, 0), 0.5
        self.drag = self.last = None

    def show_images(self, before, after):
        self.before = QPixmap.fromImage(before)
        self.after = QPixmap.fromImage(after) if after is not None else None
        self.reset()
        self.update()

    def rect_image(self):
        ref = self.after or self.before
        s = min(self.width() / ref.width(), self.height() / ref.height(), 1.0) * self.zoom
        w, h = ref.width() * s, ref.height() * s
        # 이미지가 화면 밖으로 사라지지 않게 이동 범위를 제한
        mx, my = max(0, (w - self.width()) / 2), max(0, (h - self.height()) / 2)
        self.pan = QPointF(max(-mx, min(mx, self.pan.x())), max(-my, min(my, self.pan.y())))
        return QRectF((self.width() - w) / 2 + self.pan.x(), (self.height() - h) / 2 + self.pan.y(), w, h)

    def visible_x(self):
        r = self.rect_image()
        return max(0.0, r.left()), min(float(self.width()), r.right())

    def split_x(self):
        a, b = self.visible_x()
        return a + (b - a) * self.split

    def paintEvent(self, _):
        p = QPainter(self)
        p.setRenderHints(QPainter.Antialiasing | QPainter.SmoothPixmapTransform)
        clip = QPainterPath()
        clip.addRoundedRect(QRectF(self.rect()), 14, 14)
        p.setClipPath(clip)
        p.fillRect(self.rect(), QColor(BG))
        if self.before is None:
            return
        r = self.rect_image()
        p.drawPixmap(r, self.before, QRectF(self.before.rect()))
        if self.after is None:
            return
        x = self.split_x()
        p.save()
        p.setClipRect(QRectF(x, 0, self.width() - x, self.height()), Qt.IntersectClip)
        p.fillRect(r, QColor(BG))
        p.drawPixmap(r, self.after, QRectF(self.after.rect()))
        p.restore()

        p.setPen(QPen(QColor("white"), 3))
        p.drawLine(QPointF(x, 0), QPointF(x, self.height()))
        c = QPointF(x, self.height() / 2)
        p.setPen(QPen(QColor(LINE), 1))
        p.setBrush(QColor("white"))
        p.drawEllipse(c, 20, 20)
        p.setPen(QPen(QColor(BLUE), 2.5, Qt.SolidLine, Qt.RoundCap, Qt.RoundJoin))
        for d in (-1, 1):
            p.drawPolyline([c + QPointF(d * 5, -5), c + QPointF(d * 10, 0), c + QPointF(d * 5, 5)])
        for text, left in (("원본", True), ("결과", False)):
            box = QRectF(12 if left else self.width() - 64, 12, 52, 28)
            p.setPen(Qt.NoPen)
            p.setBrush(QColor(25, 31, 40, 190))
            p.drawRoundedRect(box, 14, 14)
            p.setPen(QColor("white"))
            p.drawText(box, Qt.AlignCenter, text)

    def mousePressEvent(self, e):
        if self.before is None or e.button() != Qt.LeftButton:
            return
        near = self.after is not None and abs(e.position().x() - self.split_x()) < 24
        self.drag, self.last = ("split" if near else "pan"), e.position()

    def mouseMoveEvent(self, e):
        if self.before is None:
            return
        if self.drag == "split":
            a, b = self.visible_x()
            self.split = max(0.0, min(1.0, (e.position().x() - a) / max(1.0, b - a)))
        elif self.drag == "pan":
            self.pan += e.position() - self.last
            self.last = e.position()
        else:
            near = self.after is not None and abs(e.position().x() - self.split_x()) < 24
            self.setCursor(Qt.SplitHCursor if near else Qt.OpenHandCursor)
        self.update()

    def mouseReleaseEvent(self, _):
        self.drag = None

    def wheelEvent(self, e):
        if self.before is None:
            return
        old = self.zoom
        self.zoom = max(1.0, min(16.0, old * (1.25 if e.angleDelta().y() > 0 else 0.8)))
        # 커서 아래 지점을 고정한 채 확대
        off = e.position() - QPointF(self.width() / 2, self.height() / 2)
        self.pan = off - (off - self.pan) * (self.zoom / old)
        self.update()
        e.accept()

    def mouseDoubleClickEvent(self, _):
        self.reset()
        self.update()


class DropZone(QPushButton):
    def __init__(self):
        super().__init__("이미지를 여기에 끌어다 놓으세요\n\n또는 눌러서 파일 선택")
        self.setCursor(Qt.PointingHandCursor)
        self.set_hover(False)

    def set_hover(self, on):
        self.setStyleSheet(
            f"QPushButton {{ background: {'#E8F3FF' if on else '#F9FAFB'}; color: {BLUE if on else SUB};"
            f"border: 2px dashed {BLUE if on else '#D1D6DB'}; border-radius: 16px; font-size: 17px; }}")


class Item:
    def __init__(self, path, size, row):
        self.path, self.size, self.row = path, size, row
        self.result = self.result_size = self.key = None
        self.saved = False


class Worker(QThread):
    progress = Signal(object, float)
    done = Signal(object, str, object, object)
    failed = Signal(object, str)

    def __init__(self, jobs, kind, tmp):
        super().__init__()
        self.jobs, self.kind, self.tmp = jobs, kind, tmp
        self.cancel = threading.Event()

    def run(self):
        for item, target, key in self.jobs:
            if self.cancel.is_set():
                return
            try:
                self.progress.emit(item, 0.0)
                img = engine.upscale(engine.load_image(item.path), target, self.kind,
                                     lambda v, it=item: self.progress.emit(it, v), self.cancel)
                fd, out = tempfile.mkstemp(suffix=".png", dir=self.tmp)
                os.close(fd)
                img.save(out, compress_level=1)
                self.done.emit(item, out, target, key)
            except engine.Cancelled:
                return
            except Exception as e:
                self.failed.emit(item, str(e) or type(e).__name__)


class Window(QWidget):
    def __init__(self):
        super().__init__()
        self.setObjectName("root")
        self.setAttribute(Qt.WA_StyledBackground)
        self.setWindowTitle("이미지 업스케일러")
        self.resize(1080, 760)
        self.setMinimumSize(860, 680)
        self.setAcceptDrops(True)
        self.tmp = tempfile.TemporaryDirectory(prefix="upscaler_results_", ignore_cleanup_errors=True)
        self.items, self.worker, self.last_saved = [], None, None
        self.build()
        self.refresh()

    # ---------- 화면 ----------
    def build(self):
        root = QHBoxLayout(self)
        root.setContentsMargins(24, 24, 24, 24)
        root.setSpacing(16)

        left = card()
        lv = QVBoxLayout(left)
        lv.setContentsMargins(24, 24, 24, 20)
        lv.setSpacing(12)
        head = QHBoxLayout()
        head.addWidget(label("이미지 업스케일러", "title"), 1)
        self.add_btn = QPushButton("이미지 추가")
        self.add_btn.clicked.connect(self.pick)
        self.clear_btn = QPushButton("모두 비우기")
        self.clear_btn.clicked.connect(self.clear)
        head.addWidget(self.clear_btn)
        head.addWidget(self.add_btn)
        lv.addLayout(head)
        self.drop, self.preview = DropZone(), Preview()
        self.drop.clicked.connect(self.pick)
        self.stack = QStackedWidget()
        self.stack.addWidget(self.drop)
        self.stack.addWidget(self.preview)
        lv.addWidget(self.stack, 1)
        self.hint = label("", "sub")
        lv.addWidget(self.hint)
        self.list = QListWidget()
        self.list.setIconSize(QSize(44, 44))
        self.list.setFixedHeight(132)
        self.list.currentRowChanged.connect(self.select)
        lv.addWidget(self.list)
        root.addWidget(left, 1)

        right = card()
        right.setFixedWidth(340)
        rv = QVBoxLayout(right)
        rv.setContentsMargins(24, 24, 24, 24)
        rv.setSpacing(10)

        rv.addWidget(label("이미지 종류", "section"))
        self.kind = self.choices(rv, [("사진", "photo"), ("일러스트", "anime")])
        rv.addSpacing(10)
        rv.addWidget(label("크기", "section"))
        self.scale = self.choices(rv, [("2배", 2), ("3배", 3), ("4배", 4), ("직접", 0)])
        self.custom = QWidget()
        ch = QHBoxLayout(self.custom)
        ch.setContentsMargins(0, 0, 0, 0)
        self.w_edit, self.h_edit = QLineEdit(), QLineEdit()
        for edit, text in ((self.w_edit, "가로 px"), (self.h_edit, "세로 px")):
            edit.setPlaceholderText(text)
            edit.setAccessibleName(text)
            edit.setValidator(QIntValidator(1, 99999, self))
        self.axis = "w"  # 마지막으로 입력한 쪽을 기준으로 비율 유지
        self.w_edit.textEdited.connect(lambda: self.edited("w"))
        self.h_edit.textEdited.connect(lambda: self.edited("h"))
        ch.addWidget(self.w_edit)
        ch.addWidget(QLabel("×"))
        ch.addWidget(self.h_edit)
        rv.addWidget(self.custom)
        self.size_lbl = label("", "size")
        self.size_note = label("", "sub")
        rv.addWidget(self.size_lbl)
        rv.addWidget(self.size_note)
        rv.addSpacing(10)
        rv.addWidget(label("저장 형식", "section"))
        self.fmt = self.choices(rv, [("PNG", "png"), ("JPG", "jpg"), ("WEBP", "webp")])
        rv.addStretch(1)

        self.notice = label("AI 엔진이 없어 일반 확대로 처리해요. 선명도 향상은 제한적이에요.", "notice")
        self.notice.setVisible(not engine.available())
        rv.addWidget(self.notice)
        self.status = label("", "sub")
        rv.addWidget(self.status)
        self.bar = QProgressBar()
        self.bar.setTextVisible(False)
        self.bar.setRange(0, 1000)
        rv.addWidget(self.bar)
        self.go = QPushButton()
        self.go.setObjectName("primary")
        self.go.clicked.connect(self.start_or_cancel)
        rv.addWidget(self.go)
        sh = QHBoxLayout()
        self.save_btn, self.all_btn = QPushButton("저장하기"), QPushButton("모두 저장")
        self.save_btn.clicked.connect(self.save_one)
        self.all_btn.clicked.connect(self.save_all)
        sh.addWidget(self.save_btn)
        sh.addWidget(self.all_btn)
        rv.addLayout(sh)
        self.folder_btn = QPushButton("저장한 폴더 열기")
        self.folder_btn.clicked.connect(
            lambda: subprocess.Popen(f'explorer /select,"{os.path.normpath(self.last_saved)}"'))
        rv.addWidget(self.folder_btn)
        root.addWidget(right)

    def choices(self, parent, options):
        row, group = QHBoxLayout(), QButtonGroup(self)
        row.setSpacing(6)
        for i, (text, value) in enumerate(options):
            b = QPushButton(text)
            b.setCheckable(True)
            b.setChecked(i == 0)
            b.value = value
            b.setCursor(Qt.PointingHandCursor)
            group.addButton(b)
            row.addWidget(b, 1)
        parent.addLayout(row)
        group.buttonClicked.connect(lambda _: self.refresh())
        return group

    # ---------- 상태 ----------
    def current(self):
        i = self.list.currentRow()
        return self.items[i] if 0 <= i < len(self.items) else None

    def target(self, item):
        w, h = item.size
        s = self.scale.checkedButton().value
        if s:
            return w * s, h * s
        edit = self.w_edit if self.axis == "w" else self.h_edit
        n = int(edit.text() or 0)
        if not n:
            return None
        return (n, max(1, round(h * n / w))) if self.axis == "w" else (max(1, round(w * n / h)), n)

    def key(self, item):
        return self.target(item), self.kind.checkedButton().value

    def pending(self):
        return [(it, self.target(it), self.key(it)) for it in self.items
                if self.target(it) and not engine.check_size(it.size, self.target(it))
                and it.key != self.key(it)]

    def edited(self, axis):
        self.axis = axis
        self.refresh()

    def refresh(self):
        item, busy = self.current(), self.worker is not None
        self.stack.setCurrentWidget(self.preview if item else self.drop)
        self.list.setVisible(bool(self.items))
        self.custom.setVisible(self.scale.checkedButton().value == 0)
        problem = False
        if item:
            t = self.target(item)
            other = self.h_edit if self.axis == "w" else self.w_edit
            if self.scale.checkedButton().value == 0:
                other.setText(str(t[1] if self.axis == "w" else t[0]) if t else "")
            msg = engine.check_size(item.size, t) if t else None
            problem = bool(msg)
            self.size_lbl.setText(f"{t[0]:,} × {t[1]:,} px" if t else "크기를 입력해 주세요")
            self.size_note.setText(msg or f"원본 {item.size[0]:,} × {item.size[1]:,} px")
            self.hint.setText("가운데 손잡이를 끌어 비교하세요. 휠로 확대, 드래그로 이동, 더블클릭하면 처음 크기로 돌아가요."
                              if item.result else "업스케일하면 여기서 원본과 결과를 비교할 수 있어요.")
        else:
            self.size_lbl.setText("")
            self.size_note.setText("이미지를 넣으면 결과 크기를 알려드려요")
            self.hint.setText("PNG, JPG, WEBP, BMP, TIFF · 여러 장을 한 번에 넣어도 돼요")
        self.size_note.setObjectName("error" if problem else "sub")
        self.size_note.style().polish(self.size_note)

        n = len(self.pending())
        self.go.setText("취소" if busy else f"{n}장 업스케일하기" if n > 1 else "업스케일하기")
        self.go.setEnabled(busy or n > 0)
        self.bar.setVisible(busy)
        self.status.setVisible(bool(self.status.text()))
        results = [i for i in self.items if i.result]
        self.save_btn.setEnabled(not busy and bool(item and item.result))
        self.all_btn.setVisible(len(self.items) > 1)
        self.all_btn.setEnabled(not busy and bool(results))
        self.folder_btn.setVisible(bool(self.last_saved))
        self.clear_btn.setVisible(bool(self.items))
        for w in (self.add_btn, self.clear_btn, self.w_edit, self.h_edit,
                  *self.kind.buttons(), *self.scale.buttons()):
            w.setEnabled(not busy)

    def say(self, text):
        self.status.setText(text)
        self.refresh()

    def mark(self, item, text):
        item.row.setText(f"{os.path.basename(item.path)}\n{text}")

    def select(self, _=None):
        item = self.current()
        if item:
            try:
                before = to_qimage(engine.load_image(item.path))
                after = QImage(item.result) if item.result else None
                self.preview.show_images(before, after)
            except Exception as e:
                self.status.setText(f"미리보기를 열지 못했어요: {e}")
        self.refresh()

    # ---------- 입력 ----------
    def dragEnterEvent(self, e):
        if e.mimeData().hasUrls() and not self.worker:
            e.acceptProposedAction()
            self.drop.set_hover(True)

    def dragLeaveEvent(self, _):
        self.drop.set_hover(False)

    def dropEvent(self, e):
        self.drop.set_hover(False)
        e.acceptProposedAction()
        self.add([u.toLocalFile() for u in e.mimeData().urls() if u.isLocalFile()])

    def pick(self):
        files, _ = QFileDialog.getOpenFileNames(
            self, "이미지 선택", "", "이미지 (" + " ".join("*" + x for x in engine.SUPPORTED) + ")")
        self.add(files)

    def add(self, paths):
        files = []
        for p in paths:
            files += [os.path.join(p, n) for n in sorted(os.listdir(p))] if os.path.isdir(p) else [p]
        known, first, bad = {i.path for i in self.items}, None, 0
        for p in files:
            p = os.path.normpath(p)
            if p in known:
                continue
            if not p.lower().endswith(engine.SUPPORTED):
                bad += 1
                continue
            try:
                img = engine.load_image(p)
            except Exception:
                bad += 1
                continue
            size = img.size
            img.thumbnail((88, 88))
            row = QListWidgetItem(QIcon(QPixmap.fromImage(to_qimage(img))), "")
            item = Item(p, size, row)
            self.mark(item, f"{size[0]:,} × {size[1]:,} px")
            self.items.append(item)
            self.list.addItem(row)
            known.add(p)
            if first is None:
                first = len(self.items) - 1
        self.status.setText(f"열 수 없는 파일 {bad}개는 제외했어요" if bad else "")
        if first is not None:
            self.list.setCurrentRow(first)
        self.refresh()

    def unsaved_ok(self):
        if not any(i.result and not i.saved for i in self.items):
            return True
        return QMessageBox.question(self, "저장하지 않은 결과", "저장하지 않은 결과가 있어요. 그래도 지울까요?") \
            == QMessageBox.Yes

    def clear(self):
        if self.unsaved_ok():
            for i in self.items:
                if i.result:
                    os.remove(i.result)
            self.items = []
            self.list.clear()
            self.say("")

    # ---------- 처리 ----------
    def start_or_cancel(self):
        if self.worker:
            self.worker.cancel.set()
            self.say("취소하는 중이에요")
            return
        jobs = self.pending()
        self.total, self.finished, self.failures = len(jobs), 0, 0
        self.worker = Worker(jobs, self.kind.checkedButton().value, self.tmp.name)
        self.worker.progress.connect(self.on_progress)
        self.worker.done.connect(self.on_done)
        self.worker.failed.connect(self.on_failed)
        self.worker.finished.connect(self.on_finished)
        self.bar.setValue(0)
        self.say("업스케일하는 중이에요")
        self.worker.start()

    def on_progress(self, item, v):
        self.bar.setValue(int((self.finished + v) / self.total * 1000))
        self.mark(item, f"처리 중 {v:.0%}")

    def on_done(self, item, path, size, key):
        if item.result:
            os.remove(item.result)
        item.result, item.result_size, item.key, item.saved = path, size, key, False
        self.finished += 1
        self.mark(item, f"완료 · {size[0]:,} × {size[1]:,} px")
        if item is self.current():
            self.select()

    def on_failed(self, item, message):
        self.finished += 1
        self.failures += 1
        self.mark(item, "실패")
        item.row.setToolTip(message)
        self.error = message

    def on_finished(self):
        cancelled = self.worker.cancel.is_set()
        self.worker.deleteLater()
        self.worker = None
        for i in self.items:
            if "처리 중" in i.row.text():
                self.mark(i, f"{i.size[0]:,} × {i.size[1]:,} px")
        self.say("취소했어요" if cancelled else
                 f"{self.failures}장을 처리하지 못했어요\n{self.error}" if self.failures else
                 "다 됐어요. 비교해 보고 저장하세요.")

    # ---------- 저장 ----------
    def name(self, item):
        stem = os.path.splitext(os.path.basename(item.path))[0]
        w, h = item.result_size
        return f"{stem}_{w}x{h}.{self.fmt.checkedButton().value}"

    def write(self, item, path):
        with Image.open(item.result) as img:
            img.load()
        engine.save_image(img, path)
        item.saved, self.last_saved = True, path

    def save_one(self):
        item = self.current()
        ext = self.fmt.checkedButton().value
        path, _ = QFileDialog.getSaveFileName(
            self, "저장", os.path.join(os.path.dirname(item.path), self.name(item)), f"{ext.upper()} (*.{ext})")
        if path:
            try:
                self.write(item, path)
                self.say("저장했어요")
            except Exception as e:
                self.say(f"저장하지 못했어요: {e}")

    def save_all(self):
        folder = QFileDialog.getExistingDirectory(self, "저장할 폴더 선택")
        if not folder:
            return
        count, errors = 0, []
        for item in (i for i in self.items if i.result):
            stem, ext = os.path.splitext(os.path.join(folder, self.name(item)))
            path, n = stem + ext, 2
            while os.path.exists(path):
                path, n = f"{stem}_{n}{ext}", n + 1
            try:
                self.write(item, path)
                count += 1
            except Exception as e:
                errors.append(str(e))
        self.say(f"{count}장을 저장했어요" + (f"\n{len(errors)}장 실패: {errors[0]}" if errors else ""))

    def closeEvent(self, e):
        if not self.unsaved_ok():
            e.ignore()
            return
        if self.worker:
            self.worker.cancel.set()
            self.worker.wait()
        self.tmp.cleanup()
        e.accept()


def main():
    if os.name == "nt":  # 작업 표시줄에 파이썬 대신 이 프로그램의 아이콘을 표시
        ctypes.windll.shell32.SetCurrentProcessExplicitAppUserModelID("ImageUpscaler.App")
    app = QApplication(sys.argv)
    app.setWindowIcon(QIcon(os.path.join(engine.APP_DIR, "icon.ico")))
    QImageReader.setAllocationLimit(0)
    families = set(QFontDatabase.families())
    app.setFont(QFont(next((f for f in ("Pretendard", "Malgun Gothic") if f in families), app.font().family())))
    app.setStyleSheet(STYLE)
    win = Window()
    win.show()
    return app, win


def check(src, dst):
    """확인용: 화면 없이 한 장을 2배로 키웁니다. 성공하면 0, AI 엔진이 없으면 2."""
    img = engine.load_image(src)
    out = engine.upscale(img, (img.width * 2, img.height * 2), "photo", lambda _: None, threading.Event())
    engine.save_image(out, dst)
    return 0 if engine.available() else 2


if __name__ == "__main__":
    if sys.argv[1:2] == ["--check"]:
        sys.exit(check(*sys.argv[2:4]))
    if "--no-install" not in sys.argv:
        threading.Thread(target=make_shortcut.first_run, daemon=True).start()
    app, win = main()
    sys.exit(app.exec())
