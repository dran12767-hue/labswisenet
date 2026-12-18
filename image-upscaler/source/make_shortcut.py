"""바로가기를 만듭니다. 폴더를 옮겼다면 다시 실행하세요."""
import os
import subprocess
import sys

NAME = "이미지 업스케일러"
SCRIPT = r"""
$ErrorActionPreference = 'Stop'
foreach ($f in $env:UPS_FOLDERS.Split(',')) {
  $s = (New-Object -ComObject WScript.Shell).CreateShortcut((Join-Path ([Environment]::GetFolderPath($f)) "$env:UPS_NAME.lnk"))
  $s.TargetPath = $env:UPS_TARGET
  $s.Arguments = $env:UPS_ARGS
  $s.WorkingDirectory = $env:UPS_DIR
  $s.IconLocation = "$env:UPS_ICON,0"
  $s.Save()
}
"""


def make(folders):
    if getattr(sys, "frozen", False):
        target, args, icon = sys.executable, "", sys.executable
        here = os.path.dirname(target)
    else:
        here = os.path.dirname(os.path.abspath(__file__))
        target = os.path.join(os.path.dirname(sys.executable), "pythonw.exe")
        args, icon = f'"{os.path.join(here, "upscaler.pyw")}"', os.path.join(here, "icon.ico")
    env = dict(os.environ, UPS_FOLDERS=",".join(folders), UPS_NAME=NAME, UPS_TARGET=target,
               UPS_ARGS=args, UPS_DIR=here, UPS_ICON=icon)
    subprocess.run(["powershell", "-NoProfile", "-Command", SCRIPT], env=env, check=True, timeout=30,
                   stdin=subprocess.DEVNULL, capture_output=True, creationflags=subprocess.CREATE_NO_WINDOW)


def first_run():
    """exe를 처음 실행했거나 위치가 바뀌었을 때만 바탕화면과 시작 메뉴에 만듭니다."""
    if not getattr(sys, "frozen", False):
        return
    try:
        folder = os.path.join(os.environ["LOCALAPPDATA"], "ImageUpscaler")
        marker = os.path.join(folder, "shortcut.txt")
        if os.path.isfile(marker):
            with open(marker, encoding="utf-8") as f:
                if f.read() == sys.executable:
                    return
        make(["Desktop", "Programs"])
        os.makedirs(folder, exist_ok=True)
        with open(marker, "w", encoding="utf-8") as f:
            f.write(sys.executable)
    except (OSError, KeyError, subprocess.SubprocessError):
        pass  # 바로가기를 못 만들어도 프로그램은 그대로 쓸 수 있음


if __name__ == "__main__":
    make(["Desktop"])
    print("바탕화면에 바로가기를 만들었어요.")
