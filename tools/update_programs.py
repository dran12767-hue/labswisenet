"""Releases에 올린 파일을 보고 programs.json의 버전·주소·크기·해시를 채워요.

새 버전을 올린 뒤:  python tools/update_programs.py <id> <버전> [태그]
  예) python tools/update_programs.py qr-card 1.3.0
태그를 생략하면 <id>-v<버전>을 써요. 인자 없이 실행하면 모든 프로그램을 다시 확인해요.
"""
import json
import os
import sys
import urllib.error
import urllib.request

REPO = "dran12767-hue/labswisenet"
PATH = os.path.join(os.path.dirname(os.path.dirname(os.path.abspath(__file__))), "programs.json")


def fill(entry):
    url = f"https://api.github.com/repos/{REPO}/releases/tags/{entry['tag']}"
    req = urllib.request.Request(url, headers={"User-Agent": "update-programs"})
    with urllib.request.urlopen(req, timeout=30) as r:
        assets = json.load(r)["assets"]
    asset = next((a for a in assets if a["name"] == entry["file"]), None)
    if not asset or not (asset.get("digest") or "").startswith("sha256:"):
        raise SystemExit(f"{entry['tag']} 릴리스에서 {entry['file']} 정보를 찾지 못했어요")
    entry.update(url=asset["browser_download_url"], size=asset["size"], sha256=asset["digest"][7:])


def main():
    with open(PATH, encoding="utf-8") as f:
        data = json.load(f)
    entries = {p["id"]: p for p in data["programs"]}
    entries["launcher"] = data["launcher"]
    if len(sys.argv) > 2:
        name, version = sys.argv[1:3]
        entries[name].update(version=version, tag=sys.argv[3] if len(sys.argv) > 3 else f"{name}-v{version}")
        entries = {name: entries[name]}
    for name, entry in entries.items():
        try:
            fill(entry)
            print("확인:", name, entry["version"])
        except urllib.error.HTTPError as e:
            print(f"건너뜀: {name} ({entry['tag']} 릴리스 없음, {e.code})")
    with open(PATH, "w", encoding="utf-8", newline="\n") as f:
        json.dump(data, f, ensure_ascii=False, indent=2)
        f.write("\n")


if __name__ == "__main__":
    main()
